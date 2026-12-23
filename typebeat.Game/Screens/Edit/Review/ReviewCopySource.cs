// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Database;
using typebeat.Game.IO;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Makes review copies for one editing visit: the copy in hand when it still matches the listing, else one rebuilt from
    /// the disk cache (<see cref="ReviewCopyCache"/>) with no network, else the upload fetched (<see cref="IReviewCopyFetcher"/>),
    /// checked against the listing, built (<see cref="ReviewCopyBuilder"/>) and cached.
    /// </summary>
    /// <remarks>
    /// <para>A fetched upload must hold every live difficulty of the listing, by md5 and by the BeatmapID inside the file.
    /// When it does not, the listing is read once more: the upload may be newer than the listing was, in which case it is
    /// used as it is, or the listing may have moved on in between, in which case the upload is fetched once more. If that
    /// still does not match, the request fails with "the map changed while it was being fetched".</para>
    /// <para>The work runs off the update thread; <see cref="State"/>, <see cref="Copy"/> and every callback change or run
    /// on it. The disk cache is the exception: its writes happen on the work's thread, and they and <see cref="Forget"/>'s drop
    /// take turns (<see cref="cacheLock"/>), so a forgotten set's copy is never written back after it was dropped.</para>
    /// </remarks>
    public class ReviewCopySource : IReviewCopySource
    {
        public IBindable<ReviewCopyState> State => state;

        public ReviewCopy? Copy { get; private set; }

        private readonly Bindable<ReviewCopyState> state = new Bindable<ReviewCopyState>(ReviewCopyState.IDLE);

        private readonly ReviewCopyBuilder builder;
        private readonly ReviewCopyCache cache;
        private readonly IReviewCopyFetcher fetcher;
        private readonly Func<long, CancellationToken, Task<APIMapReviewList>> readListing;
        private readonly Action<Action> schedule;

        /// <summary>
        /// The request being worked on, or null.
        /// </summary>
        private Work? current;

        /// <summary>
        /// Moves on with every request, cancel and drop, so a callback scheduled for an older one does not run.
        /// </summary>
        private int ticket;

        private Task sweeping = Task.CompletedTask;

        /// <summary>
        /// Held while the disk cache is changed. A work writes under it only while it is not cancelled, and <see cref="Forget"/>
        /// cancels the work before it drops under it: either the write is whole before the drop, which removes it, or it never
        /// happens.
        /// </summary>
        private readonly object cacheLock = new object();

        private bool disposed;

        /// <summary>
        /// The real thing: fetches through <paramref name="api"/> (the review copy routes on a server that has them, the whole
        /// package otherwise; see <see cref="ChoosingReviewCopyFetcher"/>) and keeps copies under the game's storage.
        /// </summary>
        public ReviewCopySource(IAPIProvider api, RealmAccess realm, Storage storage, RulesetStore rulesets)
            : this(new ReviewCopyBuilder(realm, storage, rulesets.GetRuleset), new ReviewCopyCache(storage),
                new ChoosingReviewCopyFetcher(new InlineChartsReviewCopyFetcher(api), new PackageReviewCopyFetcher(api)),
                (setId, cancellationToken) => readListingAsync(api, setId, cancellationToken), api.Schedule)
        {
        }

        /// <param name="builder">Builds a copy from files.</param>
        /// <param name="cache">The copies kept on disk.</param>
        /// <param name="fetcher">Fetches an upload. A strategy that picks between fetchers per listing can stand here.</param>
        /// <param name="readListing">Reads a set's review listing again, for a fetched upload that does not match.</param>
        /// <param name="schedule">Runs an action on the update thread.</param>
        public ReviewCopySource(ReviewCopyBuilder builder, ReviewCopyCache cache, IReviewCopyFetcher fetcher, Func<long, CancellationToken, Task<APIMapReviewList>> readListing,
                                Action<Action> schedule)
        {
            this.builder = builder;
            this.cache = cache;
            this.fetcher = fetcher;
            this.readListing = readListing;
            this.schedule = schedule;
        }

        public void Ensure(APIMapReviewList listing, Action<ReviewCopy>? onReady = null)
        {
            if (disposed)
                return;

            var inHand = Copy;

            if (inHand != null && inHand.Matches(listing))
            {
                // Whatever else was being made is not wanted any more.
                stop();
                state.Value = ReviewCopyState.IDLE;

                int request = ticket;

                if (onReady != null)
                {
                    schedule(() =>
                    {
                        if (!disposed && request == ticket && Copy == inHand)
                            onReady(inHand);
                    });
                }

                return;
            }

            if (current != null && sameUpload(current.Listing, listing))
            {
                // Already on its way: only the newest caller hears about it.
                ticket++;
                current.OnReady = onReady;
                return;
            }

            stop();

            var work = current = new Work(listing, onReady);
            state.Value = ReviewCopyState.BUILDING;

            var waitForSweep = sweeping;
            _ = Task.Run(() => run(work, waitForSweep));
        }

        public void Cancel()
        {
            if (disposed)
                return;

            stop();
            state.Value = ReviewCopyState.IDLE;
        }

        public void Forget(long setId)
        {
            if (disposed)
                return;

            if (current?.Listing.SetId == setId)
            {
                stop();
                state.Value = ReviewCopyState.IDLE;
            }

            if (Copy?.SetId == setId)
                Copy = null;

            // Waits for a write of the work stopped above that is already under way; it cannot start one after this.
            lock (cacheLock)
                cache.Drop(setId);
        }

        public void SweepStale()
        {
            if (disposed)
                return;

            sweeping = Task.Run(() =>
            {
                int removed = cache.Sweep(DateTimeOffset.UtcNow);

                if (removed > 0)
                    Logger.Log($@"Removed {removed} review copies left alone for more than {ReviewCopyCache.MAX_AGE.TotalDays:0} days.");
            });
        }

        private void stop()
        {
            ticket++;

            current?.Cancellation.Cancel();
            current = null;
        }

        private async Task run(Work work, Task waitForSweep)
        {
            var cancellationToken = work.Cancellation.Token;

            try
            {
                // A sweep that started first could otherwise remove an entry this is about to read.
                await waitForSweep.ConfigureAwait(false);

                var copy = await obtain(work, cancellationToken).ConfigureAwait(false);

                schedule(() =>
                {
                    if (disposed || current != work)
                        return;

                    current = null;
                    Copy = copy;
                    state.Value = ReviewCopyState.IDLE;
                    work.OnReady?.Invoke(copy);
                });
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                // Cancelled, superseded or dropped: whatever stopped it has already moved the state on.
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not make the review copy of set {work.Listing.SetId}: {e}");

                string message = messageFor(e);

                schedule(() =>
                {
                    if (disposed || current != work)
                        return;

                    current = null;
                    state.Value = ReviewCopyState.Failed(message);
                });
            }
        }

        private async Task<ReviewCopy> obtain(Work work, CancellationToken cancellationToken)
        {
            var listing = work.Listing;

            // Nothing to review, and nothing worth downloading a package for.
            if (listing.Beatmaps.Count == 0)
                throw new ReviewCopyException(ReviewCopyStrings.Unreadable.ToString());

            var fromDisk = fromCache(listing, cancellationToken);

            if (fromDisk != null)
                return fromDisk;

            bool listingReadAgain = false;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using (var fetch = await fetchUpload(work, listing, cancellationToken).ConfigureAwait(false))
                {
                    setState(work, ReviewCopyState.BUILDING);

                    var charts = readCharts(fetch.Files, cancellationToken);
                    var coverage = ReviewCopyBuilder.Check(listing, charts);

                    if (coverage == ReviewCopyCoverage.Mismatch && !listingReadAgain)
                    {
                        listingReadAgain = true;
                        listing = await readListingAgain(listing.SetId, cancellationToken).ConfigureAwait(false);
                        coverage = ReviewCopyBuilder.Check(listing, charts);

                        // The listing moved on after the upload was fetched: fetch the upload it names now.
                        if (coverage == ReviewCopyCoverage.Mismatch)
                            continue;
                    }

                    switch (coverage)
                    {
                        case ReviewCopyCoverage.Mismatch:
                            throw new ReviewCopyException(ReviewCopyStrings.MapChangedWhileFetching.ToString());

                        case ReviewCopyCoverage.Unreadable:
                            throw new ReviewCopyException(ReviewCopyStrings.Unreadable.ToString());
                    }

                    ReviewCopy copy;

                    try
                    {
                        copy = builder.Build(listing, charts, fetch.Files.Where(f => !IsChart(f.Filename)).ToList(), cancellationToken);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        throw new ReviewCopyException(ReviewCopyStrings.Unreadable.ToString(), e);
                    }

                    changeCache(cancellationToken, () => cache.Write(copy, DateTimeOffset.UtcNow));
                    return copy;
                }
            }
        }

        /// <summary>
        /// The copy rebuilt from the disk cache, or null when the cache cannot make it.
        /// </summary>
        private ReviewCopy? fromCache(APIMapReviewList listing, CancellationToken cancellationToken)
        {
            var entry = cache.Read(listing.SetId);

            if (entry == null || !cache.CanServe(entry, listing, builder.IsPresentLocally))
                return null;

            var charts = new List<ReviewCopyChart>();

            foreach (var beatmap in entry.Beatmaps)
            {
                byte[]? content = cache.ReadChart(entry.SetId, beatmap.SHA256);

                if (content == null)
                    return null;

                charts.Add(builder.ReadChart(beatmap.Filename, content));
            }

            if (ReviewCopyBuilder.Check(listing, charts) != ReviewCopyCoverage.Covered)
            {
                // A chart on disk is not what the entry says it is.
                changeCache(cancellationToken, () => cache.Drop(listing.SetId));
                return null;
            }

            var others = ReviewCopyCache.OtherFiles(entry).Select(f => ReviewCopyFile.ByHash(f.Filename, f.SHA256, f.Size)).ToList();

            try
            {
                var copy = builder.Build(listing, charts, others, cancellationToken);
                changeCache(cancellationToken, () => cache.Touch(entry, DateTimeOffset.UtcNow));
                return copy;
            }
            catch (ReviewCopyMissingFileException e)
            {
                Logger.Log($@"The review copy of set {listing.SetId} on disk is missing {e.Filename}; fetching it again.");
                return null;
            }
        }

        private async Task<ReviewCopyFetch> fetchUpload(Work work, APIMapReviewList listing, CancellationToken cancellationToken)
        {
            work.Downloading = true;
            setState(work, ReviewCopyState.Fetching());

            try
            {
                return await fetcher.FetchAsync(new ReviewCopyFetchRequest(listing, progress =>
                {
                    if (work.Downloading)
                        setState(work, ReviewCopyState.Fetching(Math.Clamp(progress, 0, 1)));
                }, builder.IsPresentLocally), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested && e is not ReviewCopyException)
            {
                throw new ReviewCopyException(serverMessage(e) ?? ReviewCopyStrings.FetchFailed.ToString(), e);
            }
            finally
            {
                work.Downloading = false;
            }
        }

        private async Task<APIMapReviewList> readListingAgain(long setId, CancellationToken cancellationToken)
        {
            try
            {
                return await readListing(setId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ReviewCopyException(serverMessage(e) ?? ReviewCopyStrings.FetchFailed.ToString(), e);
            }
        }

        private List<ReviewCopyChart> readCharts(IReadOnlyList<ReviewCopyFile> files, CancellationToken cancellationToken)
        {
            var charts = new List<ReviewCopyChart>();

            foreach (var file in files)
            {
                if (!IsChart(file.Filename))
                    continue;

                cancellationToken.ThrowIfCancellationRequested();

                using (var stream = file.OpenRead())
                {
                    if (stream != null)
                        charts.Add(builder.ReadChart(file.Filename, stream.ReadAllBytesToArray()));
                }
            }

            return charts;
        }

        /// <summary>
        /// Changes the disk cache for a work, unless it was stopped (cancelled, superseded or forgotten) by then.
        /// </summary>
        /// <exception cref="OperationCanceledException">The work was stopped; nothing was changed.</exception>
        private void changeCache(CancellationToken cancellationToken, Action change)
        {
            lock (cacheLock)
            {
                cancellationToken.ThrowIfCancellationRequested();
                change();
            }
        }

        private void setState(Work work, ReviewCopyState newState) => schedule(() =>
        {
            if (disposed || current != work)
                return;

            // Progress that arrives after the download finished is stale.
            if (newState.Phase == ReviewCopyPhase.Fetching && !work.Downloading)
                return;

            state.Value = newState;
        });

        /// <summary>
        /// Difficulties sit at the top of a set; a difficulty file in a folder is only a file (as on import).
        /// </summary>
        internal static bool IsChart(string filename) => !filename.Contains('/') && TypeBeatFileExtensions.IsDifficulty(filename);

        private static bool sameUpload(APIMapReviewList a, APIMapReviewList b)
        {
            if (a.SetId != b.SetId || a.VersionNo != b.VersionNo || a.Beatmaps.Count != b.Beatmaps.Count)
                return false;

            return a.Beatmaps.All(x => b.Beatmaps.Any(y => y.Id == x.Id && string.Equals(y.Checksum, x.Checksum, StringComparison.OrdinalIgnoreCase)));
        }

        private static string messageFor(Exception e) => e is ReviewCopyException ? e.Message : ReviewCopyStrings.Unreadable.ToString();

        /// <summary>
        /// The server's own words, when it sent some.
        /// </summary>
        private static string? serverMessage(Exception e) => e is APIException && !string.IsNullOrEmpty(e.Message) ? e.Message : null;

        private static async Task<APIMapReviewList> readListingAsync(IAPIProvider api, long setId, CancellationToken cancellationToken)
        {
            var request = new GetMapReviewsRequest(setId);
            var answered = new TaskCompletionSource<APIMapReviewList>(TaskCreationOptions.RunContinuationsAsynchronously);

            request.Success += list => answered.TrySetResult(list);
            request.Failure += e => answered.TrySetException(e);

            using (cancellationToken.Register(() => request.Cancel()))
            {
                api.Queue(request);
                return await answered.Task.ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;

            stop();
            disposed = true;

            GC.SuppressFinalize(this);
        }

        private sealed class Work
        {
            public readonly APIMapReviewList Listing;

            public readonly CancellationTokenSource Cancellation = new CancellationTokenSource();

            public Action<ReviewCopy>? OnReady;

            public volatile bool Downloading;

            public Work(APIMapReviewList listing, Action<ReviewCopy>? onReady)
            {
                Listing = listing;
                OnReady = onReady;
            }
        }
    }

    /// <summary>
    /// A review copy could not be made. The message is for the player.
    /// </summary>
    public class ReviewCopyException : Exception
    {
        public ReviewCopyException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }
    }
}
