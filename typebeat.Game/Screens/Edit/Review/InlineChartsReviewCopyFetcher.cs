// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Logging;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Fetches an upload through the review copy routes: the latest version's file list with its charts inline
    /// (<see cref="GetMapReviewCopyRequest"/>), then one by one only the files not already in the local file store
    /// (<see cref="DownloadMapReviewFileRequest"/>), never a video. Nothing is counted as a download. Only a server that sends
    /// <see cref="APIMapReviewList.OsuHistory"/> has these routes (see <see cref="ChoosingReviewCopyFetcher"/>).
    /// </summary>
    /// <remarks>
    /// <para>A chart is joined to its names by SHA-256, and one hash can stand under several names. A video is known by the
    /// charts' own <c>[Events]</c> Video lines, as the decoder reads them, and not by its extension alone; and a video that is
    /// also a chart's audio is fetched like any other file (<see cref="ReviewCopyMedia"/>).</para>
    /// <para>A file that answers 404 part way through belonged to a version that is no longer the latest: a new upload
    /// landed. The file list is read once more and the fetch starts over on it; a second 404 fails with "the map changed
    /// while it was being fetched".</para>
    /// </remarks>
    public class InlineChartsReviewCopyFetcher : IReviewCopyFetcher
    {
        private readonly IAPIProvider api;

        public InlineChartsReviewCopyFetcher(IAPIProvider api)
        {
            this.api = api;
        }

        public async Task<ReviewCopyFetch> FetchAsync(ReviewCopyFetchRequest request, CancellationToken cancellationToken)
        {
            for (int attempt = 0;; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var copy = await FetchCopyAsync(request.SetId, cancellationToken).ConfigureAwait(false);

                try
                {
                    return await fetchFiles(request, copy, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e) when (StatusOf(e) == HttpStatusCode.NotFound && !cancellationToken.IsCancellationRequested)
                {
                    if (attempt > 0)
                        throw new ReviewCopyException(ReviewCopyStrings.MapChangedWhileFetching.ToString(), e);

                    Logger.Log($@"A file of set {request.SetId}'s review copy is gone; a newer upload landed. Reading its file list again.");
                }
            }
        }

        /// <summary>
        /// Reads the latest version's file list with its charts inline.
        /// </summary>
        protected virtual Task<APIMapReviewCopy> FetchCopyAsync(long setId, CancellationToken cancellationToken)
            => perform(new GetMapReviewCopyRequest(setId), cancellationToken);

        /// <summary>
        /// Downloads one file of the latest version to a temporary file, whose path the caller then owns.
        /// </summary>
        /// <param name="setId">The set.</param>
        /// <param name="sha256">The file's SHA-256, lowercase hex.</param>
        /// <param name="progress">Takes the bytes received so far, on any thread.</param>
        /// <param name="cancellationToken">Stops the download.</param>
        protected virtual async Task<string> DownloadFileAsync(long setId, string sha256, Action<long> progress, CancellationToken cancellationToken)
        {
            var download = new DownloadMapReviewFileRequest(setId, sha256);
            var downloaded = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            download.Success += path => downloaded.TrySetResult(path);
            download.Failure += e => downloaded.TrySetException(e);
            download.Progressed += (current, _) => progress(current);

            using (cancellationToken.Register(() => download.Cancel()))
            {
                await api.PerformAsync(download).ConfigureAwait(false);
                return await downloaded.Task.ConfigureAwait(false);
            }
        }

        private async Task<ReviewCopyFetch> fetchFiles(ReviewCopyFetchRequest request, APIMapReviewCopy copy, CancellationToken cancellationToken)
        {
            var charts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            foreach (var chart in copy.Charts)
            {
                if (!string.IsNullOrEmpty(chart.Sha256))
                    charts.TryAdd(chart.Sha256, chart.Content);
            }

            // A video that is also a chart's audio is not one to leave out: without it the copy is silent.
            var videos = ReviewCopyMedia.VideosNamedBy(charts.Values);
            videos.ExceptWith(ReviewCopyMedia.AudioNamedBy(charts.Values));
            var files = new List<ReviewCopyFile>();
            var missing = new List<APIMapReviewCopyFile>();

            foreach (var file in copy.Files)
            {
                string sha256 = file.Sha256.ToLowerInvariant();

                if (charts.TryGetValue(sha256, out byte[]? content))
                {
                    byte[] bytes = content;
                    files.Add(ReviewCopyFile.WithContent(file.Filename, () => new MemoryStream(bytes, false), sha256, bytes.LongLength));
                }
                else if (request.IsPresentLocally(sha256))
                    files.Add(ReviewCopyFile.ByHash(file.Filename, sha256, file.Size));
                else if (!videos.Contains(file.Filename))
                    missing.Add(file);
            }

            long total = missing.Sum(f => Math.Max(0, f.Size));
            long done = 0;

            // One download per hash, however many names share it.
            var downloaded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (var file in missing)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string sha256 = file.Sha256.ToLowerInvariant();

                    if (!downloaded.TryGetValue(sha256, out string? path))
                    {
                        long before = done;
                        path = await DownloadFileAsync(request.SetId, sha256, received => report(before + received), cancellationToken).ConfigureAwait(false);
                        downloaded[sha256] = path;
                        done += Math.Max(0, file.Size);
                        report(done);
                    }

                    string opened = path;
                    files.Add(ReviewCopyFile.WithContent(file.Filename, () => File.OpenRead(opened), sha256, file.Size));
                }
            }
            catch
            {
                deleteAll(downloaded.Values);
                throw;
            }

            request.ReportProgress(1);

            return new ReviewCopyFetch(files, () => deleteAll(downloaded.Values));

            void report(long received)
            {
                if (total > 0)
                    request.ReportProgress((float)Math.Min(1, (double)received / total));
            }
        }

        /// <summary>
        /// The HTTP status a request failed with, when it says.
        /// </summary>
        public static HttpStatusCode? StatusOf(Exception e)
        {
            if (e is APIException { StatusCode: HttpStatusCode status })
                return status;

            // A body without an error message arrives as the bare status name.
            if (e is WebException && Enum.TryParse(e.Message, out HttpStatusCode named) && !int.TryParse(e.Message, out _))
                return named;

            return null;
        }

        private async Task<T> perform<T>(APIRequest<T> request, CancellationToken cancellationToken)
            where T : class
        {
            var answered = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

            request.Success += result => answered.TrySetResult(result);
            request.Failure += e => answered.TrySetException(e);

            using (cancellationToken.Register(() => request.Cancel()))
            {
                await api.PerformAsync(request).ConfigureAwait(false);
                return await answered.Task.ConfigureAwait(false);
            }
        }

        private static void deleteAll(IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                try
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
                catch (Exception e)
                {
                    Logger.Log($@"Could not delete the downloaded review copy file at {path}: {e}");
                }
            }
        }
    }
}
