// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Logging;
using typebeat.Game.IO.Archives;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Utils;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Fetches an upload as the whole package, the way "update map" does but without importing it: the set download without
    /// video (<see cref="DownloadBeatmapSetRequest"/>), opened where it landed and deleted once read. Works against every
    /// server, at the cost of the whole package's bandwidth and one counted download per fetch.
    /// </summary>
    public class PackageReviewCopyFetcher : IReviewCopyFetcher
    {
        private readonly IAPIProvider api;

        public PackageReviewCopyFetcher(IAPIProvider api)
        {
            this.api = api;
        }

        /// <summary>
        /// The download to perform.
        /// </summary>
        protected virtual DownloadBeatmapSetRequest CreateRequest(long setId) => new DownloadBeatmapSetRequest(new APIBeatmapSet { OnlineID = (int)setId }, noVideo: true);

        public async Task<ReviewCopyFetch> FetchAsync(ReviewCopyFetchRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var download = CreateRequest(request.SetId);
            var downloaded = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            download.Success += path => downloaded.TrySetResult(path);
            download.Failure += e => downloaded.TrySetException(e);
            download.DownloadProgressed += request.ReportProgress;

            string packagePath;

            using (cancellationToken.Register(() => download.Cancel()))
            {
                // Performed directly, never queued: a large download would hold the review listing and the review writes up
                // behind it. And never through BeatmapModelDownloader, whose success imports the package into realm.
                await api.PerformAsync(download).ConfigureAwait(false);
                packagePath = await downloaded.Task.ConfigureAwait(false);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                deletePackage(packagePath);
                cancellationToken.ThrowIfCancellationRequested();
            }

            return OpenPackage(packagePath);
        }

        /// <summary>
        /// Reads a downloaded package, named as an import would name its files. Disposing the result deletes the package.
        /// </summary>
        internal static ReviewCopyFetch OpenPackage(string packagePath)
        {
            FileStream? stream = null;
            ZipArchiveReader? reader = null;

            try
            {
                stream = File.OpenRead(packagePath);
                reader = new ZipArchiveReader(stream, Path.GetFileName(packagePath));

                var package = reader;
                var files = ArchiveFilenames.Shortened(package).Select(name =>
                {
                    if (FilesystemSanityCheckHelpers.IncursPathTraversalRisk(name.shortened))
                        throw new InvalidDataException($@"Filename ""{name.original}"" is not allowed.");

                    return ReviewCopyFile.WithContent(name.shortened, () => package.GetStream(name.original));
                }).ToList();

                var opened = stream;

                return new ReviewCopyFetch(files, () =>
                {
                    package.Dispose();
                    opened.Dispose();
                    deletePackage(packagePath);
                });
            }
            catch
            {
                reader?.Dispose();
                stream?.Dispose();
                deletePackage(packagePath);
                throw;
            }
        }

        private static void deletePackage(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not delete the downloaded review copy package at {path}: {e}");
            }
        }
    }
}
