// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Bindables;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Where a review happens. A reviewer whose own copy is the upload (unsaved edits aside) places flags on it; one with saved
    /// edits, an older version or missing difficulties places them on the hidden <see cref="ReviewCopy"/>, which the editor
    /// switches to. Either way the reviewer's own copy is never touched: unsaved edits are held (in memory and on disk) while the
    /// review is on and put back as one undoable change when it stops.
    /// </summary>
    /// <remarks>
    /// <para>The editor on the review copy is only ever placing flags. Everything that would leave placing there (stopping, an
    /// account change, a newer upload, picking someone else's review) goes back to the reviewer's own copy instead, and placing
    /// only ends once that editor has attached, so the copy's editor never runs unlocked.</para>
    /// <para>The copy keeps the upload's online ids and md5s, so drafts are stamped with the upload's identity and kept in the
    /// same draft file as on the reviewer's own copy.</para>
    /// </remarks>
    public partial class EditorReviewSession
    {
        /// <summary>
        /// What the review copy source is doing: idle, building, fetching with progress, or failed with a message.
        /// </summary>
        public IBindable<ReviewCopyState> CopyState => copyState;

        /// <summary>
        /// While the review copy is being fetched and the server said how much there is, how much has arrived, in whole percent.
        /// </summary>
        public int? CopyProgressPercent => progressPercent(copyState.Value);

        /// <summary>
        /// Whether the editor is on the review copy.
        /// </summary>
        public bool OnReviewCopy => host != null && isOnCopy(host);

        /// <summary>
        /// Whether the editor is on its way back from the review copy to the reviewer's own copy. Placing goes on until it is there.
        /// </summary>
        public bool ReturningToOwnCopy => returningToOwnCopy;

        /// <summary>
        /// The version of the review copy the editor is on, or 0 when it is not on one.
        /// </summary>
        public int ReviewCopyVersion => host == null ? 0 : copyOf(host.ReviewBeatmap)?.VersionNo ?? 0;

        /// <summary>
        /// How the reviewer's own copy compares with the upload, with what the review tray says about it. Asking allocates nothing.
        /// </summary>
        public ReviewLocalCopyResult LocalCopyResult => classify();

        /// <summary>
        /// How the reviewer's own copy compares with the upload: it decides where <see cref="StartReview"/> takes the editor.
        /// </summary>
        public ReviewLocalCopy LocalCopy => classify().State;

        /// <summary>
        /// The reviewer's own set, as the last editor on it had it: the same as the open set unless the editor is on the review copy.
        /// </summary>
        internal BeatmapSetInfo? OwnBeatmapSet => ownSet;

        /// <summary>
        /// The source of the review copy, or null when there is none.
        /// </summary>
        internal IReviewCopySource? CopySource => copySource;

        private readonly IReviewCopySource? copySource;
        private readonly IBindable<ReviewCopyState> copyState = new Bindable<ReviewCopyState>(ReviewCopyState.IDLE);

        private readonly ReviewHeldEditsStore heldStore;
        private readonly ReviewBaseRecordStore baseStore;

        /// <summary>
        /// The unsent edits held this visit, by the local id of the reviewer's difficulty they belong to. Also on disk.
        /// </summary>
        private readonly Dictionary<Guid, ReviewHeldEdits> held = new Dictionary<Guid, ReviewHeldEdits>();

        /// <summary>
        /// The reviewer's own difficulty whose edits were held last this visit. Stopping goes back to it while they are held.
        /// </summary>
        private BeatmapInfo? lastHeldFrom;

        /// <summary>
        /// Set while the editor is left to update the reviewer's copy, which takes the held edits with it.
        /// </summary>
        private bool leavingToUpdate;

        private bool heldSwept;

        private BeatmapSetInfo? ownSet;

        /// <summary>
        /// The reviewer's own difficulty the latest review on the copy started from.
        /// </summary>
        private BeatmapInfo? reviewStartedFrom;

        /// <summary>
        /// The copy the editor was last switched to. It stays the one the open editor is on even after the source has made a
        /// newer one.
        /// </summary>
        private ReviewCopy? enteredCopy;

        private bool switchingToCopy;
        private bool returningToOwnCopy;

        /// <summary>
        /// The editor on the copy that was asked to switch back, so it is asked once.
        /// </summary>
        private IEditorReviewHost? returnRequestedOf;

        /// <summary>
        /// The review to show once the editor is back on the reviewer's own copy, and whether to go to its first flag there.
        /// </summary>
        private (long Id, bool ToFirstFlag, bool WithAnswered)? selectOnReturn;

        /// <summary>
        /// Moves on with every request for the copy and every cancel, so a copy that arrives for an older request is ignored.
        /// </summary>
        private int copyTicket;

        /// <summary>
        /// The copy request (<see cref="copyTicket"/>) the latest "Start a review" waits on, or null when it waits on none.
        /// </summary>
        private int? startTicket;

        private bool startAfterRefresh;
        private bool startWhenAttached;

        /// <summary>
        /// The upload history of the current listing (<see cref="ReviewLocalCopyClassifier.HistoryOf"/>).
        /// </summary>
        private Dictionary<string, int>? history;

        private long basesSetId = -1;
        private Dictionary<long, ReviewBaseRecord> bases = new Dictionary<long, ReviewBaseRecord>();

        private ReviewCopyPhase shownCopyPhase;
        private int? shownCopyPercent;
        private string? shownCopyMessage;

        private bool onCopyOrReturning => returningToOwnCopy || switchingToCopy || (host != null && isOnCopy(host));

        #region Starting a review

        /// <summary>
        /// "Start a review": places flags wherever the review can happen. On a copy that is the upload, here; with unsaved
        /// edits, on the same difficulty reloaded as saved, the edits held; otherwise on the review copy, which is fetched first
        /// when there is none in hand (<see cref="CopyState"/> follows it, <see cref="CancelReviewCopy"/> stops it).
        /// </summary>
        public ReviewStartOutcome StartReview() => startReview(allowRetry: true);

        /// <summary>
        /// Stops fetching the review copy. Asking again starts over.
        /// </summary>
        public void CancelReviewCopy()
        {
            forgetCopyRequest();
            changed();
        }

        /// <param name="allowRetry">Whether a copy newer than the listing may read the listing again and start over once.</param>
        private ReviewStartOutcome startReview(bool allowRetry)
        {
            if (disposed)
                return ReviewStartOutcome.Refused;

            if (returningToOwnCopy || placeOnNextAttach)
                return ReviewStartOutcome.Switching;

            if (mode.Value == ReviewSessionMode.Placing)
                return ReviewStartOutcome.Placing;

            if (hardBlocker() is string reason)
            {
                postError(reason);
                return ReviewStartOutcome.Refused;
            }

            var current = host!;

            if (isOnCopy(current))
            {
                enterPlacing();
                changed();
                return ReviewStartOutcome.Placing;
            }

            switch (LocalCopy)
            {
                case ReviewLocalCopy.Same:
                case ReviewLocalCopy.UnsavedChanges:
                    return startOnOwnCopy(current);

                case ReviewLocalCopy.Changed:
                case ReviewLocalCopy.Outdated:
                    return startOnReviewCopy(allowRetry);

                default:
                    return ReviewStartOutcome.Refused;
            }
        }

        private ReviewStartOutcome startOnOwnCopy(IEditorReviewHost ownHost)
        {
            var listing = List!;
            var current = ownHost.ReviewBeatmap;

            // A difficulty that is not part of the upload cannot carry flags: the review opens on one that is.
            var target = isLive(listing, current) ? current : firstLiveOwn(listing);

            if (target == null)
            {
                postError(blocker_difficulty_not_live);
                return ReviewStartOutcome.Refused;
            }

            if (target.ID == current.ID && !ownHost.HasUnsavedChanges)
            {
                if (placeHereBlocker() is string reason)
                {
                    postError(reason);
                    return ReviewStartOutcome.Refused;
                }

                enterPlacing();
                changed();
                return ReviewStartOutcome.Placing;
            }

            holdEdits(ownHost);

            placeOnNextAttach = true;
            ownHost.SwitchWithoutSaving(target);

            changed();
            return ReviewStartOutcome.Switching;
        }

        private ReviewStartOutcome startOnReviewCopy(bool allowRetry)
        {
            if (copySource == null)
            {
                postError(ReviewCopyStrings.FetchFailed);
                return ReviewStartOutcome.Refused;
            }

            // A conversion waiting for the copy is superseded: only the newest request hears of it.
            abandonConversionWaitingForCopy();

            int ticket = ++copyTicket;
            startTicket = ticket;
            copySource.Ensure(List!, copy => onCopyReady(ticket, copy, allowRetry));

            changed();
            return ReviewStartOutcome.Fetching;
        }

        private void onCopyReady(int ticket, ReviewCopy copy, bool allowRetry)
        {
            if (disposed || ticket != copyTicket)
                return;

            if (List == null || !copy.Matches(List))
            {
                // The upload moved on while it was fetched: the listing is read again, and the review starts on that.
                if (allowRetry)
                {
                    startAfterRefresh = true;
                    Refresh();
                }
                else
                {
                    startTicket = null;
                    postError(ReviewCopyStrings.MapChangedWhileFetching);
                }

                return;
            }

            startTicket = null;

            if (mode.Value == ReviewSessionMode.Placing || returningToOwnCopy || placeOnNextAttach)
                return;

            // Between the editors of a difficulty switch: the next one to attach goes on.
            if (host == null)
            {
                startWhenAttached = true;
                return;
            }

            if (isOnCopy(host))
                return;

            if (hardBlocker() is string reason)
            {
                postError(reason);
                changed();
                return;
            }

            var current = host.ReviewBeatmap;
            var target = copyDifficultyFor(copy, current);

            if (target.OnlineId != current.OnlineID)
                post(EditorReviewStrings.ReviewingOtherDifficulty);

            holdEdits(host);

            reviewStartedFrom = current;
            enteredCopy = copy;
            switchingToCopy = true;
            placeOnNextAttach = true;

            host.SwitchWithoutSaving(target.BeatmapInfo);
            changed();
        }

        /// <summary>
        /// The reviewer's own editor attached where the switch to the review copy was awaited. That switch waits for an open save
        /// prompt, so another switch went ahead instead (a difficulty the player picked, whose prompt they answered by saving
        /// their changes or letting them go). The edits held for the review are the ones that answer was about, so they are let
        /// go rather than coming back later, and placing waits for the player to start a review again.
        /// </summary>
        private void switchToCopyOvertaken()
        {
            placeOnNextAttach = false;

            if (reviewStartedFrom != null)
                letGoOfHeldEdits(reviewStartedFrom.ID);
        }

        /// <summary>
        /// Lets go of a "Start a review" that is still waiting: for the copy (whose fetch stops), for the listing it reads again, or
        /// for the next editor to attach. A conversion waiting for the copy is left alone.
        /// </summary>
        private void abandonPendingStart()
        {
            startAfterRefresh = false;
            startWhenAttached = false;

            // A later request for the copy (a conversion's) took over the source; it is not this start's to stop.
            if (startTicket != null && startTicket == copyTicket)
                forgetCopyRequest();

            startTicket = null;
        }

        /// <summary>
        /// Lets go of a request for the copy: its answer is ignored and any fetch stops.
        /// </summary>
        private void forgetCopyRequest()
        {
            copyTicket++;
            startTicket = null;
            startAfterRefresh = false;
            startWhenAttached = false;
            abandonConversionWaitingForCopy();

            if (copySource != null && copySource.State.Value.Phase != ReviewCopyPhase.Idle)
                copySource.Cancel();
        }

        private void onCopyStateChanged(ValueChangedEvent<ReviewCopyState> state)
        {
            if (disposed)
                return;

            // Progress moves in small steps; the tray is only rebuilt for a new whole percent.
            int? percent = progressPercent(state.NewValue);

            if (state.NewValue.Phase == shownCopyPhase && percent == shownCopyPercent && state.NewValue.Message == shownCopyMessage)
                return;

            shownCopyPhase = state.NewValue.Phase;
            shownCopyPercent = percent;
            shownCopyMessage = state.NewValue.Message;

            // The tray says why; the conversion that was waiting for the copy is over.
            if (state.NewValue.Phase == ReviewCopyPhase.Failed)
                abandonConversionWaitingForCopy();

            changed();
        }

        private static int? progressPercent(ReviewCopyState state)
            => state.Phase == ReviewCopyPhase.Fetching && state.Progress is float progress ? (int)Math.Floor(progress * 100) : null;

        #endregion

        #region Coming back

        /// <summary>
        /// Ends placing: on the reviewer's own copy at once (their held edits come back), on the review copy by going back to
        /// their own copy, where it ends once that editor attaches.
        /// </summary>
        /// <param name="reason">Why, for the player; null when they asked.</param>
        private void endPlacing(string? reason)
        {
            if (onCopyOrReturning)
            {
                beginReturn(reason);
                return;
            }

            leavePlacing();

            if (reason != null)
                postError(reason);

            if (host != null)
                giveBackHeldEdits(host);
        }

        /// <summary>
        /// Takes the editor from the review copy back to the reviewer's own copy. Placing goes on (the copy's editor stays locked)
        /// until the reviewer's editor attaches.
        /// </summary>
        private void beginReturn(string? reason)
        {
            if (reason != null)
                postError(reason);

            returningToOwnCopy = true;
            switchingToCopy = false;
            placeOnNextAttach = false;

            requestReturnSwitch();
        }

        /// <summary>
        /// Asks the editor on the copy, once, to switch to the reviewer's own difficulty.
        /// </summary>
        private void requestReturnSwitch()
        {
            if (host == null || !isOnCopy(host) || returnRequestedOf == host)
                return;

            returnRequestedOf = host;

            var target = ownReturnTarget(host.ReviewBeatmap);

            if (target == null)
            {
                // Never had an editor on the reviewer's own copy (only possible when one was opened on the copy directly), so
                // there is nowhere to go back to but out of the editor.
                Logger.Log(@"The review copy has no copy of the reviewer's to go back to; leaving the editor.");
                host.ExitWithoutSaving(() => { });
                return;
            }

            host.SwitchWithoutSaving(target);
        }

        private void finishReturn()
        {
            returningToOwnCopy = false;
            returnRequestedOf = null;

            leavePlacing();

            if (selectOnReturn is (long reviewId, bool toFirstFlag, bool withAnswered))
            {
                selectOnReturn = null;

                if (findReview(reviewId) is APIMapReview review)
                {
                    Selected = review;
                    setMode(ReviewSessionMode.Viewing);

                    if (toFirstFlag)
                    {
                        changed();
                        showFirstFlag(withAnswered);
                    }
                }
            }
        }

        /// <summary>
        /// The reviewer's own difficulty to go back to from <paramref name="copyBeatmap"/>: the one their held edits belong to
        /// while any are held, so they come back; otherwise the one with its online id, otherwise the one the review started from.
        /// </summary>
        private BeatmapInfo? ownReturnTarget(BeatmapInfo copyBeatmap)
        {
            if (heldDifficulty() is BeatmapInfo heldOn)
                return heldOn;

            if (ownSet == null)
                return reviewStartedFrom;

            foreach (var own in ownSet.Beatmaps)
            {
                if (own.OnlineID > 0 && own.OnlineID == copyBeatmap.OnlineID)
                    return own;
            }

            if (reviewStartedFrom != null)
                return reviewStartedFrom;

            return ownSet.Beatmaps.Count > 0 ? ownSet.Beatmaps[0] : null;
        }

        /// <summary>
        /// Called by an editor leaving for good (not for a difficulty switch). Lets go of the edits held for a switch the editor
        /// never made, says so when edits are still held, and names the reviewer's own difficulty to show once the editor is gone
        /// when it was on the review copy.
        /// </summary>
        /// <returns>The beatmap to make current instead of the one the editor was on, or null to keep it.</returns>
        internal BeatmapInfo? LeavingEditor(BeatmapInfo current)
        {
            if (disposed)
                return null;

            // The editor leaving is the one these edits were held from, its switch to the review still waiting: the switch waits
            // for an open save prompt (the review copy arrived while it was up), and leaving means the player answered it, saving
            // these very changes or letting them go. Kept, they would come back on the next visit as though they had not.
            if ((switchingToCopy || placeOnNextAttach) && !isCopyBeatmap(current) && held.ContainsKey(current.ID))
                letGoOfHeldEdits(current.ID);

            // Leaving to update the copy takes them with it; the player was asked.
            if (held.Count > 0 && !leavingToUpdate)
                post(EditorReviewStrings.HeldEditsKept);

            return isCopyBeatmap(current) ? ownReturnTarget(current) : null;
        }

        #endregion

        #region Held edits

        /// <summary>
        /// Keeps the editor's unsaved edits before it makes way for a review, in memory and on disk. Text still being typed is
        /// one of them: the review copy can arrive in the middle of a word.
        /// </summary>
        private void holdEdits(IEditorReviewHost ownHost)
        {
            ownHost.CommitPendingText();

            if (!ownHost.HasUnsavedChanges)
                return;

            string? state = ownHost.EncodeCurrentState();

            if (state == null)
                return;

            var beatmap = ownHost.ReviewBeatmap;
            var edits = new ReviewHeldEdits(beatmap.ID, beatmap.MD5Hash, state);

            held[beatmap.ID] = edits;
            lastHeldFrom = beatmap;
            heldStore.Save(edits);
        }

        /// <summary>
        /// Once placing on the reviewer's own copy is over, puts their held edits back on the difficulty they were held from. When
        /// the editor is on another one (the review started from a difficulty that is not part of the upload, and went to one that
        /// is), it goes back there first, and they come back as that editor attaches.
        /// </summary>
        private void giveBackHeldEdits(IEditorReviewHost ownHost)
        {
            if (heldDifficulty() is BeatmapInfo heldOn && heldOn.ID != ownHost.ReviewBeatmap.ID)
            {
                ownHost.SwitchWithoutSaving(heldOn);
                return;
            }

            restoreHeldEdits(ownHost);
        }

        /// <summary>
        /// The reviewer's own difficulty whose edits were held last this visit, while they are still held; otherwise null.
        /// </summary>
        private BeatmapInfo? heldDifficulty()
        {
            if (lastHeldFrom == null || !held.ContainsKey(lastHeldFrom.ID))
                return null;

            // The set the last own editor had, when it still lists the difficulty: what a switch opens next.
            if (ownSet != null)
            {
                foreach (var own in ownSet.Beatmaps)
                {
                    if (own.ID == lastHeldFrom.ID)
                        return own;
                }
            }

            return lastHeldFrom;
        }

        /// <summary>
        /// Puts edits held for the editor's difficulty back onto it, as one undoable change. When its saved file has changed since
        /// they were held (a write to every difficulty, such as syncing the metadata or moving the audio gain, rewrites this one
        /// too), they still come back, never dropped unseen: one undo returns to the file as it is now, and the player is asked to
        /// check them before saving.
        /// </summary>
        private void restoreHeldEdits(IEditorReviewHost ownHost)
        {
            var beatmap = ownHost.ReviewBeatmap;

            bool fromThisVisit = held.Remove(beatmap.ID, out var edits);
            edits ??= heldStore.Load(beatmap.ID);

            if (edits == null)
                return;

            heldStore.Delete(beatmap.ID);

            if (lastHeldFrom?.ID == beatmap.ID)
                lastHeldFrom = null;

            // The difficulty already reads as they would make it (they were saved after all): nothing to give back.
            if (ownHost.EncodeCurrentState() == edits.State)
                return;

            ownHost.ApplyUnsavedState(edits.State);

            if (!sameChecksum(edits.BaseMD5, beatmap.MD5Hash))
                post(EditorReviewStrings.HeldEditsRestoredChanged);
            else if (!fromThisVisit)
                post(EditorReviewStrings.HeldEditsRestored);
        }

        /// <summary>
        /// The unsaved edits held for one of the reviewer's difficulties, or null.
        /// </summary>
        internal ReviewHeldEdits? HeldEditsFor(Guid beatmapId) => held.TryGetValue(beatmapId, out var edits) ? edits : heldStore.Load(beatmapId);

        /// <summary>
        /// The names of the reviewer's own difficulties that have unsaved edits, so the player can be asked before they are lost
        /// ("Update my copy"): the open one's, and those held this visit or from an earlier one. Reads the disk: for a click, not
        /// for every frame.
        /// </summary>
        public IReadOnlyList<string> DifficultiesWithUnsavedEdits()
        {
            var names = new List<string>();

            if (ownSet == null)
                return names;

            foreach (var own in ownSet.Beatmaps)
            {
                bool openAndUnsaved = host?.HasUnsavedChanges == true && host.ReviewBeatmap.ID == own.ID;

                if (openAndUnsaved || held.ContainsKey(own.ID) || heldStore.Exists(own.ID))
                    names.Add(own.DifficultyName);
            }

            return names;
        }

        /// <summary>
        /// Lets go of every edit held for the reviewer's own difficulties: an update of their copy gives each of them a new local
        /// id, which no held edits could ever come back on. The player has been asked.
        /// </summary>
        /// <param name="ownDifficulties">The local ids of the reviewer's own difficulties as they are before the update.</param>
        private void dropHeldEdits(IEnumerable<Guid> ownDifficulties)
        {
            foreach (var id in ownDifficulties)
                letGoOfHeldEdits(id);

            lastHeldFrom = null;
        }

        /// <summary>
        /// Forgets the edits held for one of the reviewer's difficulties, in memory and on disk, without putting them back.
        /// </summary>
        private void letGoOfHeldEdits(Guid beatmapId)
        {
            held.Remove(beatmapId);
            heldStore.Delete(beatmapId);

            if (lastHeldFrom?.ID == beatmapId)
                lastHeldFrom = null;
        }

        /// <summary>
        /// Once per session, off the update thread: removes the held edits of difficulties that no longer exist, which an update
        /// of a set (new local ids) or a deleted difficulty leaves behind.
        /// </summary>
        private void sweepHeldEdits()
        {
            if (heldSwept || realm == null)
                return;

            heldSwept = true;

            var store = heldStore;

            try
            {
                // Realm's own async runner: the reads are on a realm of the runner's thread, and realm waits for them before closing.
                _ = realm.RunAsync(r => store.SweepOrphans(id => r.Find<BeatmapInfo>(id) != null));
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not sweep the held edits of difficulties that no longer exist: {e}");
            }
        }

        #endregion

        #region Local copy

        /// <summary>
        /// The editor's state changed in a way that can change <see cref="LocalCopy"/>: a save, or its unsaved changes coming or
        /// going.
        /// </summary>
        internal void HostChanged()
        {
            if (!disposed)
                changed();
        }

        private ReviewLocalCopyResult classify()
        {
            if (List == null || ownSet == null || WorksOnMap || !isSignedIn || setId <= 0)
                return ReviewLocalCopyResult.NONE;

            return ReviewLocalCopyClassifier.Classify(List, ownSet.Beatmaps, HasUnsavedEdits, history, basesFor(setId));
        }

        /// <summary>
        /// Notes, for a listing just read, the upload history and what the reviewer's copy is based on.
        /// </summary>
        private void recordBases(APIMapReviewList list)
        {
            history = ReviewLocalCopyClassifier.HistoryOf(list);

            if (ownSet == null || setId <= 0 || IsOwner)
                return;

            var records = basesFor(setId);

            if (ReviewLocalCopyClassifier.UpdateBases(list, ownSet.Beatmaps, history, records))
                baseStore.Save(setId, records);
        }

        private Dictionary<long, ReviewBaseRecord> basesFor(long forSetId)
        {
            if (basesSetId != forSetId)
            {
                bases = baseStore.Load(forSetId);
                basesSetId = forSetId;
            }

            return bases;
        }

        private bool isOnCopy(IEditorReviewHost editorHost) => isCopyBeatmap(editorHost.ReviewBeatmap);

        private bool isCopyBeatmap(BeatmapInfo beatmap) => copyOf(beatmap) != null;

        private ReviewCopy? copyOf(BeatmapInfo beatmap)
        {
            if (enteredCopy?.Holds(beatmap) == true)
                return enteredCopy;

            var inHand = copySource?.Copy;
            return inHand?.Holds(beatmap) == true ? inHand : null;
        }

        private static bool isLive(APIMapReviewList listing, BeatmapInfo beatmap)
        {
            if (beatmap.OnlineID <= 0)
                return false;

            foreach (var live in listing.Beatmaps)
            {
                if (live.Id == beatmap.OnlineID)
                    return true;
            }

            return false;
        }

        private BeatmapInfo? firstLiveOwn(APIMapReviewList listing)
        {
            if (ownSet == null)
                return null;

            foreach (var live in listing.Beatmaps)
            {
                if (ReviewLocalCopyClassifier.FindOwn(listing, live, ownSet.Beatmaps) is BeatmapInfo own)
                    return own;
            }

            return null;
        }

        /// <summary>
        /// The copy's difficulty to review from <paramref name="own"/>: the one with its online id, else the one of its name,
        /// else the first.
        /// </summary>
        private static ReviewCopyDifficulty copyDifficultyFor(ReviewCopy copy, BeatmapInfo own)
        {
            if (copy.ForOnlineId(own.OnlineID) is ReviewCopyDifficulty byId && own.OnlineID > 0)
                return byId;

            foreach (var difficulty in copy.Difficulties)
            {
                if (string.Equals(difficulty.BeatmapInfo.DifficultyName, own.DifficultyName, StringComparison.Ordinal))
                    return difficulty;
            }

            return copy.Difficulties[0];
        }

        #endregion

        /// <summary>
        /// Lets go of the copy source with the session: the copy's disk cache goes too unless the player has unsent flags for the
        /// set, which a later visit reviews on it again.
        /// </summary>
        private void disposeCopySource()
        {
            if (copySource == null)
                return;

            copyState.UnbindAll();

            if (setId > 0 && !hasUnsentFlags())
                copySource.Forget(setId);

            copySource.Dispose();
        }

        private bool hasUnsentFlags()
        {
            if (draftsLoaded)
                return drafts.Count > 0;

            if (userId <= APIUser.SYSTEM_USER_ID)
                return false;

            // Unread this visit: what is on disk counts, and an unreadable file is kept to be safe.
            return draftStore.Load(userId, setId)?.Flags.Count != 0;
        }
    }

    /// <summary>
    /// What <see cref="EditorReviewSession.StartReview"/> did.
    /// </summary>
    public enum ReviewStartOutcome
    {
        /// <summary>
        /// Nothing: the session said why.
        /// </summary>
        Refused,

        /// <summary>
        /// Placing on the open difficulty.
        /// </summary>
        Placing,

        /// <summary>
        /// The editor is switching to where the review happens, and places as it comes up.
        /// </summary>
        Switching,

        /// <summary>
        /// The review copy is being made; the editor switches to it once it is ready.
        /// </summary>
        Fetching,
    }
}
