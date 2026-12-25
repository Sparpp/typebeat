// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>The files of a set's versions, from the local file store or downloaded. Only charts are kept, in memory.</summary>
    public class VersionFiles
    {
        private readonly IAPIProvider api;
        private readonly RealmAccess realm;
        private readonly Storage storage;
        private readonly long setId;

        private readonly ConcurrentDictionary<string, byte[]> charts = new ConcurrentDictionary<string, byte[]>();
        private readonly SemaphoreSlim chartLock = new SemaphoreSlim(1);

        public VersionFiles(IAPIProvider api, RealmAccess realm, Storage storage, long setId)
        {
            this.api = api;
            this.realm = realm;
            this.storage = storage.GetStorageForDirectory(@"files");
            this.setId = setId;
        }

        /// <summary>The set's versions, newest first. None when it is not online any more, or not the player's to see.</summary>
        public async Task<APIBeatmapSetVersion[]> ListAsync(CancellationToken cancellationToken)
        {
            var request = new GetBeatmapSetVersionsRequest(setId);
            var answered = new TaskCompletionSource<APIBeatmapSetVersion[]>(TaskCreationOptions.RunContinuationsAsynchronously);

            request.Success += response => answered.TrySetResult(response.Versions.OrderByDescending(v => v.VersionNo).ToArray());
            request.Failure += e =>
            {
                if (InlineChartsReviewCopyFetcher.StatusOf(e) == HttpStatusCode.NotFound)
                    answered.TrySetResult([]);
                else
                    answered.TrySetException(e);
            };

            // Cancel() needs the API, and can run before PerformAsync has attached it.
            request.AttachAPI(api);

            using (cancellationToken.Register(request.Cancel))
            {
                await api.PerformAsync(request).ConfigureAwait(false);
                return await answered.Task.ConfigureAwait(false);
            }
        }

        public async Task<byte[]> ReadAsync(int versionNo, APIMapReviewCopyFile file, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string sha256 = file.Sha256.ToLowerInvariant();

            if (!ReviewCopySource.IsChart(file.Filename))
                return await read(versionNo, sha256, cancellationToken).ConfigureAwait(false);

            // one chart at a time, so one asked for twice at once is downloaded once.
            await chartLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                if (!charts.TryGetValue(sha256, out byte[]? chart))
                    charts[sha256] = chart = await read(versionNo, sha256, cancellationToken).ConfigureAwait(false);

                return chart;
            }
            finally
            {
                chartLock.Release();
            }
        }

        /// <summary>Downloads the charts of many versions, 8 at once, for <see cref="ReadAsync"/> to return.</summary>
        public async Task PreloadChartsAsync(IEnumerable<APIBeatmapSetVersion> versions, CancellationToken cancellationToken)
        {
            await chartLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var missing = versions.SelectMany(v => v.Files.Where(f => ReviewCopySource.IsChart(f.Filename)).Select(f => (v.VersionNo, Sha256: f.Sha256.ToLowerInvariant())))
                                      .DistinctBy(f => f.Sha256).Where(f => !charts.ContainsKey(f.Sha256)).ToArray();

                await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
                    async (file, token) => charts[file.Sha256] = await read(file.VersionNo, file.Sha256, token).ConfigureAwait(false)).ConfigureAwait(false);
            }
            finally
            {
                chartLock.Release();
            }
        }

        /// <summary>
        /// The chart of a difficulty, or null. Only a chart has the ID, so the one filed under <paramref name="difficultyName"/> is read first.
        /// </summary>
        public async Task<byte[]?> FindChartAsync(APIBeatmapSetVersion version, int onlineId, string difficultyName, CancellationToken cancellationToken)
        {
            if (onlineId <= 0)
                return null;

            string filedAs = difficultyName.GetValidFilename();

            foreach (var file in version.Files.Where(f => ReviewCopySource.IsChart(f.Filename)).OrderByDescending(f => VersionSummary.DifficultyName(f.Filename) == filedAs))
            {
                byte[] chart = await ReadAsync(version.VersionNo, file, cancellationToken).ConfigureAwait(false);

                if (BeatmapManager.ReadInfo(new MemoryStream(chart)).OnlineID == onlineId)
                    return chart;
            }

            return null;
        }

        /// <summary>The chart of a difficulty in a version known by its number only, or null when that version does not have it.</summary>
        public async Task<byte[]?> FindChartAsync(int versionNo, int onlineId, string difficultyName, CancellationToken cancellationToken)
        {
            var version = (await ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(v => v.VersionNo == versionNo)
                          ?? throw new InvalidDataException($@"Version {versionNo} is not listed.");

            return await FindChartAsync(version, onlineId, difficultyName, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>The SHA-256 of the audio a chart names, or null when the version has no such file.</summary>
        public static string? AudioOf(APIBeatmapSetVersion version, byte[] chart)
        {
            string audio = BeatmapManager.ReadInfo(new MemoryStream(chart)).Metadata.AudioFile;
            return version.Files.FirstOrDefault(f => string.Equals(f.Filename.ToStandardisedPath(), audio, StringComparison.OrdinalIgnoreCase))?.Sha256;
        }

        /// <summary>Downloads to a temporary file, which the caller then owns.</summary>
        protected virtual async Task<string> DownloadFileAsync(int versionNo, string sha256, CancellationToken cancellationToken)
        {
            var download = new DownloadBeatmapSetVersionFileRequest(setId, versionNo, sha256);
            var downloaded = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            download.Success += path => downloaded.TrySetResult(path);
            download.Failure += e => downloaded.TrySetException(e);

            // Cancel() needs the API, and can run before PerformAsync has attached it.
            download.AttachAPI(api);

            using (cancellationToken.Register(download.Cancel))
            {
                await api.PerformAsync(download).ConfigureAwait(false);

                try
                {
                    return await downloaded.Task.ConfigureAwait(false);
                }
                catch
                {
                    // the request hands over its file on success only.
                    delete(download.TemporaryPath);
                    // an abort can also surface as the transport's own error.
                    cancellationToken.ThrowIfCancellationRequested();
                    throw;
                }
            }
        }

        private async Task<byte[]> read(int versionNo, string sha256, CancellationToken cancellationToken)
        {
            if (realm.Run(r => r.Find<RealmFile>(sha256) != null))
            {
                string stored = new RealmFile { Hash = sha256 }.GetStoragePath();

                if (storage.Exists(stored))
                {
                    using (var stream = storage.GetStream(stored))
                        return await stream.ReadAllBytesToArrayAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            string path = await DownloadFileAsync(versionNo, sha256, cancellationToken).ConfigureAwait(false);

            try
            {
                byte[] content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);

                using (var stream = new MemoryStream(content))
                {
                    if (stream.ComputeSHA2Hash() != sha256)
                        throw new InvalidDataException($@"The downloaded file is not {sha256}.");
                }

                return content;
            }
            finally
            {
                delete(path);
            }
        }

        private static void delete(string? path)
        {
            try
            {
                if (path != null)
                    File.Delete(path);
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not delete the downloaded version file at {path}: {e}");
            }
        }
    }
}
