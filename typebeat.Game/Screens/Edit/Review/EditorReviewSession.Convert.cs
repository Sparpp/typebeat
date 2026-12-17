// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// "Convert local changes to review": the reviewer's own copy of the map, unsaved edits included, is compared with the upload
    /// by the ruleset's converter (<see cref="IReviewChangeConverter"/>), and every difference becomes an unsent must-fix flag
    /// telling the owner what to change. Nothing is ever sent by this: the reviewer checks the flags and sends them as usual.
    /// </summary>
    /// <remarks>
    /// <para>The upload is the reviewer's own saved charts when those are the upload, and the review copy's charts otherwise
    /// (fetched first when there is none in hand). The reviewer's side is, for each difficulty, the open editor's state when it
    /// has unsaved edits, the edits held for it while a review is on, or else its saved chart. It is all gathered when the
    /// player asks, so whatever the editor does while the upload is fetched changes nothing.</para>
    /// <para>Only difficulties the reviewer changed are converted: one they never edited that is an earlier upload is left out
    /// like a missing one (owner rule), since comparing it would ask the mapper to undo every fix made since.</para>
    /// <para>What the reviewer already has a flag for this round, sent or kept unsent, is not converted again
    /// (<see cref="ReviewChangeInput.Said"/>), and nothing is converted while a write is in flight, since a submission's answer
    /// is what moves its flags into the sent review.</para>
    /// <para>The converter runs off the update thread. Its answer is dropped when the session ended, or the player, the set or the
    /// round changed, in the meantime. When the review has less room by then than it was given, it is run again with the
    /// room there is, so it coarsens its flags to fit rather than losing the last of them.</para>
    /// </remarks>
    public partial class EditorReviewSession
    {
        private static readonly string convert_failed = EditorReviewStrings.ConvertFailed.ToString();

        /// <summary>
        /// True from asking to convert local changes until their flags are added (or the conversion failed or was let go of).
        /// </summary>
        public bool IsConverting => conversion != null;

        /// <summary>
        /// Whether the reviewer's own copy has edits that are not saved: the open difficulty's, or those held while a review is on.
        /// </summary>
        public bool HasUnsavedEdits => host != null && !isOnCopy(host) ? host.HasUnsavedChanges : held.Count > 0;

        private Conversion? conversion;

        /// <summary>
        /// Converts the reviewer's local changes into unsent must-fix flags on the upload, replacing the flags an earlier
        /// conversion made that were not edited since, then starts the review so they show at once. The session posts how it
        /// went, and says what was merged or left out to fit the review.
        /// </summary>
        /// <returns>Whether a conversion is under way: false, with the reason posted, when it cannot be done.</returns>
        public bool ConvertLocalChanges()
        {
            if (disposed)
                return false;

            // One at a time.
            if (conversion != null)
                return true;

            // The editor is on its way somewhere else; what it holds is about to change.
            if (returningToOwnCopy || switchingToCopy || placeOnNextAttach)
                return false;

            // A submission in flight has not reached the sent review yet: converting now would write its flags again.
            if (isBusy.Value)
                return false;

            if (hardBlocker() is string reason)
            {
                postError(reason);
                return false;
            }

            var converter = host!.CreateReviewChangeConverter();

            if (converter == null)
            {
                postError(EditorReviewStrings.ConvertUnavailable);
                return false;
            }

            int room = conversionRoom;

            if (room <= 0)
            {
                postError(EditorReviewStrings.ReviewFull);
                return false;
            }

            var listing = List!;
            var started = new Conversion(userId, setId, listing.VersionNo, converter, room, alreadySaid());

            if (!gatherLocal(started, listing))
            {
                postError(convert_failed);
                return false;
            }

            conversion = started;

            if (started.Difficulties.All(d => d.UploadIsOwnSaved || d.Local == null))
                run(started, null);
            else if (copySource == null)
            {
                conversion = null;
                postError(ReviewCopyStrings.FetchFailed);
                return false;
            }
            else
            {
                started.WaitingForCopy = true;

                int ticket = ++copyTicket;
                copySource.Ensure(listing, copy => onConversionCopyReady(started, ticket, copy));
            }

            changed();
            return conversion == started;
        }

        /// <summary>
        /// Keeps converted flags as unsent drafts, each on the difficulty it names (or on none, for the whole set): the flags an
        /// earlier conversion made and the player has not edited since are replaced (except those in a submission still in flight),
        /// a flag that says the same as one the player already has (sent this round, or kept unsent) is left out, fresh local ids
        /// are given, and no more are kept than <see cref="DraftRoom"/> allows. Nothing is sent, and placing is not needed.
        /// </summary>
        /// <param name="flags">Must-fix drafts as <see cref="IReviewChangeConverter"/> gives them. A flag whose difficulty and
        /// checksum are not a live difficulty of the listing as it is now is refused.</param>
        /// <returns>What was kept, or null when the session takes no review flags now (no listing, the player's own map, or a map
        /// that cannot be reviewed), in which case nothing changed.</returns>
        internal ReviewConvertedDrafts? AddConvertedDrafts(IReadOnlyList<APIMapReviewFlag> flags)
        {
            if (disposed || List == null || !draftsLoaded || setId <= 0 || userId <= APIUser.SYSTEM_USER_ID || IsOwner || !List.Reviewable)
                return null;

            var accepted = new List<APIMapReviewFlag>(flags.Count);

            foreach (var flag in flags)
            {
                if (namesLiveDifficulty(List, flag))
                    accepted.Add(flag);
            }

            int refused = flags.Count - accepted.Count;

            if (refused > 0)
                Logger.Log($@"{refused} converted flag(s) named no live difficulty of set {setId} as it is now, and were left out.");

            int replaced = drafts.RemoveAll(isReplaceableConverted);

            var said = alreadySaid();
            var fresh = accepted.Where(flag => !said.Any(had => ReviewChangeInput.SaysTheSame(flag, had))).ToList();
            int kept = Math.Min(DraftRoom, fresh.Count);

            for (int i = 0; i < kept; i++)
            {
                var flag = fresh[i];

                flag.Id = 0;
                flag.LocalId = --lastLocalId;
                flag.Converted = true;
                flag.BeatmapMd5 = flag.BeatmapMd5?.ToLowerInvariant();

                drafts.Add(flag);
            }

            if (replaced > 0 || kept > 0)
            {
                // The unsent flags were rewritten wholesale, so a step from before could put back a flag converting replaced.
                clearDraftHistory();
                saveDrafts();
            }

            changed();

            return new ReviewConvertedDrafts(kept, replaced, refused, fresh.Count - kept, accepted.Count - fresh.Count);
        }

        /// <summary>
        /// How many flags a conversion may add: the draft room, measured as if the flags an earlier conversion made were gone
        /// already, as they will be.
        /// </summary>
        private int conversionRoom => DraftRoom + drafts.Count(isReplaceableConverted);

        /// <summary>
        /// The flags the player already has this round that a conversion must not write again: those of their sent review, and
        /// the unsent ones a conversion keeps (placed by hand, edited, or being sent).
        /// </summary>
        private List<APIMapReviewFlag> alreadySaid()
        {
            var said = new List<APIMapReviewFlag>(ownCurrentReview()?.Flags ?? new List<APIMapReviewFlag>());
            said.AddRange(drafts.Where(d => !isReplaceableConverted(d)));
            return said;
        }

        /// <summary>
        /// Whether an unsent flag was made by a conversion and left as it was, so the next conversion replaces it. One in a
        /// submission still in flight is not: its answer removes it once the server has it.
        /// </summary>
        private bool isReplaceableConverted(APIMapReviewFlag draft) => draft.Converted && (submitting == null || !submitting.Keys.Contains(draft.LocalId));

        private static bool namesLiveDifficulty(APIMapReviewList listing, APIMapReviewFlag flag)
        {
            if (MapReviewWire.NamesNoDifficulty(flag.Scope))
                return flag.BeatmapId == null && flag.BeatmapMd5 == null;

            if (flag.BeatmapId is not long beatmapId)
                return false;

            foreach (var live in listing.Beatmaps)
            {
                if (live.Id == beatmapId)
                    return ReviewLocalCopyClassifier.SameChecksum(flag.BeatmapMd5, live.Checksum);
            }

            return false;
        }

        #region Gathering

        /// <summary>
        /// Notes, for every live difficulty of <paramref name="listing"/>, where the reviewer's side of it comes from, reading
        /// the editor now. Charts on disk are only read later, off the update thread.
        /// </summary>
        /// <remarks>
        /// A difficulty the reviewer has no copy of, or one they never edited that is an earlier upload
        /// (<see cref="ReviewDifficultyCopy.Outdated"/>), has no side of theirs, and is left out. Their unsaved or held edits of
        /// an earlier upload are converted all the same: the tray warned that the edits started there.
        /// </remarks>
        /// <returns>False when the editor's state could not be encoded.</returns>
        private bool gatherLocal(Conversion into, APIMapReviewList listing)
        {
            var own = ownSet?.Beatmaps;
            var openHost = host != null && !isOnCopy(host) ? host : null;
            var bases = basesFor(setId);

            foreach (var live in listing.Beatmaps)
            {
                var mine = own == null ? null : ReviewLocalCopyClassifier.FindOwn(listing, live, own);
                string? savedPath = mine?.File?.File.GetStoragePath();
                ChartSource? local = null;

                if (mine != null)
                {
                    if (openHost != null && openHost.ReviewBeatmap.ID == mine.ID && openHost.HasUnsavedChanges)
                    {
                        if (openHost.EncodeCurrentState() is not string state)
                            return false;

                        local = ChartSource.FromText(state);
                    }
                    else if (HeldEditsFor(mine.ID) is ReviewHeldEdits edits && sameChecksum(edits.BaseMD5, mine.MD5Hash))
                        local = ChartSource.FromText(edits.State);
                    else if (ReviewLocalCopyClassifier.ClassifyDifficulty(listing, live, mine, history, bases, out _) == ReviewDifficultyCopy.Outdated)
                        local = null;
                    else if (savedPath != null)
                        local = ChartSource.FromStore(savedPath);
                    else
                    {
                        Logger.Log($@"The saved chart of {mine} is not in the file store; it cannot be converted.");
                        return false;
                    }
                }

                bool ownIsUpload = mine != null && savedPath != null && sameChecksum(mine.MD5Hash, live.Checksum);

                into.Difficulties.Add(new PendingDifficulty(live.Id, live.Checksum, local, ownIsUpload ? ChartSource.FromStore(savedPath!) : null));
            }

            return true;
        }

        private void onConversionCopyReady(Conversion waiting, int ticket, ReviewCopy copy)
        {
            if (disposed || conversion != waiting || ticket != copyTicket)
                return;

            waiting.WaitingForCopy = false;

            if (List == null || !copy.Matches(List) || List.VersionNo != waiting.Round)
            {
                conversion = null;
                postError(EditorReviewStrings.MapChangedWhileConverting);

                // The upload moved on: read the listing again, so the next try is against it.
                Refresh();
                return;
            }

            var uploads = new ChartSource?[waiting.Difficulties.Count];

            for (int i = 0; i < uploads.Length; i++)
            {
                // Left out: nothing of the reviewer's to compare it with.
                if (waiting.Difficulties[i].Local == null)
                    continue;

                if (copy.ForOnlineId(waiting.Difficulties[i].OnlineId) is not ReviewCopyDifficulty uploaded)
                {
                    conversion = null;
                    postError(convert_failed);
                    changed();
                    return;
                }

                uploads[i] = ChartSource.FromCopy(uploaded);
            }

            run(waiting, uploads);
            changed();
        }

        #endregion

        #region Converting

        /// <summary>
        /// Reads every chart and converts, off the update thread, then goes on on the update thread.
        /// </summary>
        /// <param name="running">The conversion.</param>
        /// <param name="uploads">The uploaded charts from the review copy, in listing order (none for a difficulty left out);
        /// null when the reviewer's own saved charts are the upload.</param>
        private void run(Conversion running, IReadOnlyList<ChartSource?>? uploads)
        {
            var files = storage.GetStorageForDirectory(@"files");
            var token = running.Cancellation.Token;

            Task.Run(() =>
            {
                var difficulties = new List<ReviewChangeDifficulty>(running.Difficulties.Count);

                for (int i = 0; i < running.Difficulties.Count; i++)
                {
                    token.ThrowIfCancellationRequested();

                    var difficulty = running.Difficulties[i];
                    string? local = difficulty.Local?.Read(files);

                    // A difficulty left out is not compared, so its upload is not read.
                    string uploaded = local == null ? string.Empty : (uploads?[i] ?? difficulty.OwnUpload!).Read(files);

                    difficulties.Add(new ReviewChangeDifficulty(difficulty.OnlineId, difficulty.Md5, uploaded, local));
                }

                running.Charts = difficulties;

                return running.Converter.Convert(new ReviewChangeInput(difficulties, running.Room, running.Said), token);
            }, token).ContinueWith(task => api.Schedule(() => onConverted(running, task)), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        /// <summary>
        /// Converts the charts <paramref name="running"/> read again, with the room and the flags already said it has now.
        /// </summary>
        private void refit(Conversion running)
        {
            var charts = running.Charts!;
            var token = running.Cancellation.Token;

            Task.Run(() => running.Converter.Convert(new ReviewChangeInput(charts, running.Room, running.Said), token), token)
                .ContinueWith(task => api.Schedule(() => onConverted(running, task)), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private void onConverted(Conversion finished, Task<ReviewChangeResult> task)
        {
            if (disposed || conversion != finished)
                return;

            conversion = null;

            if (task.IsCanceled)
            {
                changed();
                return;
            }

            if (task.IsFaulted)
            {
                Logger.Error(task.Exception, @"Converting local changes to a review failed.");
                postError(convert_failed);
                changed();
                return;
            }

            if (userId != finished.UserId)
            {
                changed();
                return;
            }

            if (setId != finished.SetId || List == null || List.VersionNo != finished.Round)
            {
                postError(EditorReviewStrings.MapChangedWhileConverting);
                changed();
                return;
            }

            var result = task.GetResultSafely();

            // The review may have less room by now than the conversion was given (the player's sent review read again with more
            // flags, a converted flag taken over), and losing the last flags to that would leave changes out that coarser flags
            // could have kept: the conversion is run again, once, with the room there is.
            if (!finished.Refitted && finished.Charts != null && List != null && hardBlocker(acceptRefreshing: true) == null)
            {
                var said = alreadySaid();
                int room = conversionRoom;

                if (room > 0 && result.Flags.Count(f => namesLiveDifficulty(List, f) && !said.Any(had => ReviewChangeInput.SaysTheSame(f, had))) > room)
                {
                    finished.Refitted = true;
                    finished.Room = room;
                    finished.Said = said;

                    conversion = finished;
                    refit(finished);
                    changed();
                    return;
                }
            }

            if (AddConvertedDrafts(result.Flags) is not ReviewConvertedDrafts added)
            {
                postError(hardBlocker(acceptRefreshing: true) ?? convert_failed);
                changed();
                return;
            }

            int dropped = result.Dropped + added.NoRoom;
            int alreadySaidCount = result.AlreadySaid + added.AlreadySaid;

            if (added.Added == 0)
            {
                if (dropped > 0)
                    postError(EditorReviewStrings.ReviewFull);
                else if (alreadySaidCount > 0)
                    post(EditorReviewStrings.NothingNewToConvert);
                else
                    post(EditorReviewStrings.NothingToConvert);

                return;
            }

            post(convertedMessage(added.Added, result.Merged, dropped, alreadySaidCount));

            // Placing shows them at once, wherever the review happens; between the editors of a switch, the next one starts it.
            if (host == null)
                startWhenAttached = true;
            else
                startReview(allowRetry: true);

            changed();
        }

        /// <summary>
        /// What the player is told once converted flags are kept: how many, and in plain words what was grouped or left out to fit,
        /// and what their review already had.
        /// </summary>
        private static LocalisableString convertedMessage(int added, int merged, int dropped, int alreadySaid)
        {
            LocalisableString message = EditorReviewStrings.ConvertedFlags(added);

            if (merged > 0)
                message = LocalisableString.Interpolate($@"{message}, {EditorReviewStrings.ConvertedMerged(merged)}");

            if (dropped > 0)
                message = LocalisableString.Interpolate($@"{message}, {EditorReviewStrings.ConvertedDropped}");

            if (alreadySaid > 0)
                message = LocalisableString.Interpolate($@"{message}, {EditorReviewStrings.ConvertedAlreadySaid(alreadySaid)}");

            return message;
        }

        /// <summary>
        /// Lets go of the conversion under way, whatever it is doing: its answer is ignored.
        /// </summary>
        private void abandonConversion()
        {
            if (conversion == null)
                return;

            conversion.Cancellation.Cancel();
            conversion = null;
        }

        /// <summary>
        /// Lets go of a conversion that is waiting for the review copy, for when that request is cancelled, superseded or failed.
        /// </summary>
        private void abandonConversionWaitingForCopy()
        {
            if (conversion?.WaitingForCopy == true)
                abandonConversion();
        }

        #endregion

        /// <summary>
        /// One conversion: who asked, for which set and round, with how much room and what is already said, and where each
        /// difficulty's two sides come from.
        /// </summary>
        private sealed class Conversion
        {
            public readonly long UserId;
            public readonly long SetId;
            public readonly int Round;
            public readonly IReviewChangeConverter Converter;

            /// <summary>How many flags it may give.</summary>
            public int Room;

            /// <summary>The flags the player already has, which it does not write again.</summary>
            public IReadOnlyList<APIMapReviewFlag> Said;

            /// <summary>The charts once read, for running it again with less room. Written off the update thread before the
            /// answer is handed over.</summary>
            public volatile IReadOnlyList<ReviewChangeDifficulty>? Charts;

            /// <summary>Whether it was already run again to fit the room.</summary>
            public bool Refitted;

            /// <summary>
            /// Every live difficulty of the listing, in listing order.
            /// </summary>
            public readonly List<PendingDifficulty> Difficulties = new List<PendingDifficulty>();

            public readonly CancellationTokenSource Cancellation = new CancellationTokenSource();

            public bool WaitingForCopy;

            public Conversion(long userId, long setId, int round, IReviewChangeConverter converter, int room, IReadOnlyList<APIMapReviewFlag> said)
            {
                UserId = userId;
                SetId = setId;
                Round = round;
                Converter = converter;
                Room = room;
                Said = said;
            }
        }

        /// <param name="OnlineId">The live difficulty's online id.</param>
        /// <param name="Md5">The listing's checksum of it.</param>
        /// <param name="Local">The reviewer's side of it, or null when it is left out: they have no copy of it, or never edited the
        /// earlier upload they have.</param>
        /// <param name="OwnUpload">The reviewer's saved chart when it is the upload; null when the upload comes from the review copy.</param>
        private sealed record PendingDifficulty(long OnlineId, string Md5, ChartSource? Local, ChartSource? OwnUpload)
        {
            public bool UploadIsOwnSaved => OwnUpload != null;
        }

        /// <summary>
        /// Where a chart's text comes from: in hand, a file in the game's file store, or a review copy's difficulty. Read on any thread.
        /// </summary>
        private sealed class ChartSource
        {
            private readonly string? text;
            private readonly string? storagePath;
            private readonly ReviewCopyDifficulty? copy;

            private ChartSource(string? text, string? storagePath, ReviewCopyDifficulty? copy)
            {
                this.text = text;
                this.storagePath = storagePath;
                this.copy = copy;
            }

            public static ChartSource FromText(string text) => new ChartSource(text, null, null);

            public static ChartSource FromStore(string storagePath) => new ChartSource(null, storagePath, null);

            public static ChartSource FromCopy(ReviewCopyDifficulty copy) => new ChartSource(null, null, copy);

            /// <param name="files">The game's file store.</param>
            public string Read(Storage files)
            {
                if (text != null)
                    return text;

                using (var stream = copy?.OpenChart() ?? files.GetStream(storagePath!) ?? throw new FileNotFoundException(@"A saved chart is missing from the file store.", storagePath))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                    return reader.ReadToEnd();
            }
        }
    }

    /// <summary>
    /// What <see cref="EditorReviewSession.AddConvertedDrafts"/> kept.
    /// </summary>
    /// <param name="Added">How many flags became unsent drafts.</param>
    /// <param name="Replaced">How many unsent flags of an earlier conversion, not edited since, they replaced.</param>
    /// <param name="Refused">How many named no live difficulty with its checksum, and were left out.</param>
    /// <param name="NoRoom">How many did not fit in the review, and were left out.</param>
    /// <param name="AlreadySaid">How many said the same as a flag the player already has, and were left out.</param>
    internal readonly record struct ReviewConvertedDrafts(int Added, int Replaced, int Refused, int NoRoom, int AlreadySaid = 0);
}
