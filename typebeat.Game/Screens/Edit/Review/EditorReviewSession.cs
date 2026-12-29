// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using osu.Framework.Bindables;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Select;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Map reviews for the set open in the editor: the server's listing, which review is shown, the player's
    /// unsent flags, and the lock that keeps a reviewer from changing someone else's map while placing flags.
    /// </summary>
    /// <remarks>
    /// <para>One session lives on each <see cref="EditorLoader"/>, so it outlasts every difficulty switch, discard
    /// and reload (each of which builds a new <see cref="Editor"/> that attaches to it), and dies after an upload
    /// or on leaving the editor, which is when a review round can change.</para>
    /// <para>Everything here is touched on the update thread only. Request callbacks arrive there through the
    /// API, and each handler first checks it still belongs to the newest request of its kind and to the player
    /// it was sent for.</para>
    /// <para>The session alone tells the player how its writes went; callers never post their own feedback.</para>
    /// <para>A reviewer whose own copy differs from the upload reviews on the hidden review copy instead (see the other half
    /// of this class, <c>EditorReviewSession.Copy.cs</c>): the editor switches to it to place flags and back to the
    /// reviewer's own copy for everything else, and the reviewer's own copy, unsaved edits included, is never touched.</para>
    /// </remarks>
    public partial class EditorReviewSession : IDisposable
    {
        /// <summary>
        /// The most flags one submission may carry; the server refuses more.
        /// </summary>
        public const int MAX_FLAGS_PER_SUBMISSION = 300;

        /// <summary>
        /// The most flags one review may hold at a time (withdrawn ones aside); the server refuses a submission
        /// that would take it past this.
        /// </summary>
        public const int MAX_LIVE_FLAGS_PER_REVIEW = 300;

        private static readonly string blocker_sign_in = EditorReviewStrings.SignInToReview.ToString();
        private static readonly string blocker_set_not_uploaded = EditorReviewStrings.SetNotUploaded.ToString();
        private static readonly string blocker_difficulty_not_uploaded = EditorReviewStrings.DifficultyNotUploaded.ToString();
        private static readonly string blocker_loading = EditorReviewStrings.StillLoading.ToString();
        private static readonly string blocker_own_map = EditorReviewStrings.OwnMap.ToString();
        private static readonly string blocker_not_reviewable = EditorReviewStrings.NotReviewable.ToString();
        private static readonly string blocker_out_of_date = EditorReviewStrings.OutOfDate.ToString();
        private static readonly string blocker_difficulty_not_live = EditorReviewStrings.DifficultyNotLive.ToString();
        private static readonly string blocker_unsaved = EditorReviewStrings.NeedsMapAsUploaded.ToString();
        private static readonly string blocker_newer_upload = EditorReviewStrings.NewerUploadWhileReviewing.ToString();
        private static readonly string reviews_unavailable = EditorReviewStrings.ReviewsUnavailable.ToString();
        private static readonly string write_failed = EditorReviewStrings.WriteFailed.ToString();
        private static readonly string no_longer_exists = EditorReviewStrings.NoLongerExists.ToString();

        public IBindable<ReviewFetchState> FetchState => fetchState;

        /// <summary>
        /// Why the listing could not be read, for the player; null unless <see cref="FetchState"/> is
        /// <see cref="ReviewFetchState.Failed"/>.
        /// </summary>
        public string? FailureMessage { get; private set; }

        /// <summary>
        /// The set's reviews as last read. Kept through a refresh, so it can be older than <see cref="FetchState"/> suggests.
        /// </summary>
        public APIMapReviewList? List { get; private set; }

        /// <summary>
        /// Whether the signed-in player owns the set, as the server says.
        /// </summary>
        public bool IsOwner => List != null && userId > APIUser.SYSTEM_USER_ID && List.OwnerId == userId;

        public bool CanModerate => List?.CanModerate == true;

        /// <summary>The difficulties given to others and accepted, whoever is signed in. None before the listing is read.</summary>
        public IReadOnlySet<int> Given => List?.Beatmaps.Where(b => b.Collaborators?.Length > 0).Select(b => (int)b.Id).ToHashSet() ?? new HashSet<int>();

        /// <summary>The difficulties of <see cref="List"/> given to the signed-in player. Kept, as the editor asks every frame.</summary>
        private HashSet<int> givenToPlayer = [];

        /// <summary>Whether the owner gave the signed-in player a difficulty.</summary>
        public bool IsCollaborator => givenToPlayer.Count > 0;

        /// <summary>Whether the signed-in player may upload this difficulty: the owner may every one, a collaborator those given to them.</summary>
        public bool IsOwnDifficulty(int onlineId) => IsOwner || givenToPlayer.Contains(onlineId);

        /// <summary>Whether the signed-in player has this difficulty from the map's owner, who alone changes what the whole set shares.</summary>
        public bool IsGivenDifficulty(int onlineId) => !IsOwner && IsOwnDifficulty(onlineId);

        /// <summary>Whether the map is the signed-in player's, in part or in whole, so not one they can review.</summary>
        public bool WorksOnMap => IsOwner || IsCollaborator;

        public IBindable<ReviewSessionMode> Mode => mode;

        /// <summary>
        /// True exactly while placing flags: the editor refuses every change to the map.
        /// </summary>
        public IBindable<bool> Locked => locked;

        /// <summary>
        /// While viewing, the picked review. While placing, the player's own review of the current round,
        /// or null before their first submission.
        /// </summary>
        public APIMapReview? Selected { get; private set; }

        /// <summary>
        /// Whether the player may mark the selected review's flags: they own the set, the review is of the
        /// current round and the set can still be reviewed.
        /// </summary>
        public bool CanResolve => IsOwner && Selected != null && Selected.Current && List?.Reviewable == true;

        /// <summary>
        /// The flags to draw on the difficulty open in the editor: those on that difficulty and the ones that name no
        /// difficulty (whole-set and setting flags). While viewing they come from the picked review; while placing,
        /// from the player's submitted review followed by their unsent flags. Flags the owner has answered (fixed or
        /// won't fix) are left out unless <see cref="ShowAnswered"/> is on. The same list instance is refilled
        /// whenever <see cref="Revision"/> changes.
        /// </summary>
        public IReadOnlyList<APIMapReviewFlag> VisibleFlags => visibleFlags;

        /// <summary>
        /// Whether <see cref="VisibleFlags"/> keeps the flags the owner has answered. Off by default, so what is shown
        /// is what is still open; the counts of <see cref="Summarise"/> include answered flags either way.
        /// </summary>
        public readonly Bindable<bool> ShowAnswered = new Bindable<bool>();

        /// <summary>
        /// While a flag popover is open for writing, it takes the time when the player clicks the editor's
        /// timestamp (the clock at the bottom left), instead of that click opening the seek box. Given the
        /// clock's time; answers whether it took it. Set and cleared by the popover itself; null otherwise.
        /// </summary>
        public Func<double, bool>? TimestampTarget { get; set; }

        /// <summary>
        /// Increases whenever anything a consumer draws may have changed. Polling it is free.
        /// </summary>
        public int Revision { get; private set; }

        /// <summary>
        /// The online id of the difficulty open in the editor, or -1 when there is none.
        /// </summary>
        public long CurrentBeatmapOnlineId => host?.ReviewBeatmap.OnlineID ?? -1;

        /// <summary>
        /// The md5 of the difficulty open in the editor as last saved, or empty when there is none.
        /// </summary>
        public string CurrentBeatmapMd5 => host?.ReviewBeatmap.MD5Hash ?? string.Empty;

        /// <summary>
        /// Null when a review may begin, otherwise the reason, for the player: signed out, a set never uploaded, the listing
        /// not read, the player's own map, or a map that cannot be reviewed now. How the player's copy compares with the
        /// upload is not a blocker: <see cref="LocalCopy"/> decides where the review happens (<see cref="StartReview"/>).
        /// </summary>
        public string? PlacingBlocker => hardBlocker();

        /// <summary>
        /// How many flags the player has placed but not sent, across every difficulty.
        /// </summary>
        public int UnsentCount => drafts.Count;

        /// <summary>
        /// How many more flags the player may place before their review would hold more than
        /// <see cref="MAX_LIVE_FLAGS_PER_REVIEW"/>, counting those already sent this round and the unsent ones.
        /// </summary>
        public int DraftRoom => Math.Max(0, MAX_LIVE_FLAGS_PER_REVIEW - (ownCurrentReview()?.Flags.Count ?? 0) - drafts.Count);

        /// <summary>
        /// How many unsent flags were dropped because a newer version was uploaded or the player changed.
        /// Reading it resets it, so the tray says so once.
        /// </summary>
        public int DiscardedDraftCount
        {
            get
            {
                int count = discardedDraftCount;
                discardedDraftCount = 0;
                return count;
            }
        }

        /// <summary>
        /// True while a write is in flight. Every write refuses to start while it is.
        /// </summary>
        public IBindable<bool> IsBusy => isBusy;

        private readonly IAPIProvider api;
        private readonly Storage storage;
        private readonly INotificationOverlay? notifications;
        private readonly BeatmapModelDownloader? downloader;
        private readonly IPerformFromScreenRunner? performer;
        private readonly RealmAccess? realm;
        private readonly ReviewDraftStore draftStore;

        private readonly IBindable<APIUser> localUser;
        private readonly IBindable<APIState> apiState;

        private readonly Bindable<ReviewFetchState> fetchState = new Bindable<ReviewFetchState>(ReviewFetchState.Idle);
        private readonly Bindable<ReviewSessionMode> mode = new Bindable<ReviewSessionMode>();
        private readonly Bindable<bool> locked = new Bindable<bool>();
        private readonly Bindable<bool> isBusy = new Bindable<bool>();

        private readonly List<APIMapReviewFlag> visibleFlags = new List<APIMapReviewFlag>();
        private readonly List<APIMapReviewFlag> drafts = new List<APIMapReviewFlag>();

        /// <summary>
        /// The submission in flight, while the session still follows it.
        /// </summary>
        private Submission? submitting;

        private IEditorReviewHost? host;

        /// <summary>
        /// Moved copies of sent flags whose withdrawal was never answered (see <see cref="MoveSent"/>), by the copy's key: the
        /// server id of the flag each is a copy of. The next listing read says whether it was withdrawn.
        /// </summary>
        private readonly Dictionary<long, long> unansweredMoves = new Dictionary<long, long>();

        /// <summary>
        /// The set the session is about; -1 until an editor attaches.
        /// </summary>
        private long setId = -1;

        /// <summary>
        /// The player the listing and the drafts belong to.
        /// </summary>
        private long userId;

        private GetMapReviewsRequest? fetchRequest;
        private APIRequest? writeRequest;

        private bool draftsLoaded;
        private int draftsRound;
        private long lastLocalId;
        private int discardedDraftCount;

        /// <summary>
        /// Set when the player chose to drop their changes and place flags: the next editor to attach starts placing.
        /// </summary>
        private bool placeOnNextAttach;

        /// <summary>
        /// The review to show as soon as a listing is read (<see cref="ShowReview"/>).
        /// </summary>
        private (long Id, bool WithAnswered)? reviewToShow;

        private bool disposed;

        /// <param name="api">The game's API.</param>
        /// <param name="storage">Where the unsent flags, held edits and base records are kept, and the game's file store, which
        /// "Convert local changes to review" reads the reviewer's saved charts from.</param>
        /// <param name="notifications">Where the session tells the player how things went.</param>
        /// <param name="downloader">Downloads an update of the set, for "Update my copy".</param>
        /// <param name="performer">Takes the game to song select once the editor is left for an update.</param>
        /// <param name="copySource">Makes the review copy. The session owns it and disposes it. Without one, a reviewer whose
        /// copy differs from the upload cannot review.</param>
        /// <param name="realm">The game's realm, which says which difficulties still exist, so held edits left for one that does
        /// not are swept away. Without it, none are.</param>
        public EditorReviewSession(IAPIProvider api, Storage storage, INotificationOverlay? notifications, BeatmapModelDownloader? downloader,
                                   IPerformFromScreenRunner? performer, IReviewCopySource? copySource = null, RealmAccess? realm = null)
        {
            this.api = api;
            this.storage = storage;
            this.notifications = notifications;
            this.downloader = downloader;
            this.performer = performer;
            this.copySource = copySource;
            this.realm = realm;

            draftStore = new ReviewDraftStore(storage);
            heldStore = new ReviewHeldEditsStore(storage);
            baseStore = new ReviewBaseRecordStore(storage);

            if (copySource != null)
            {
                copySource.SweepStale();
                copyState = copySource.State.GetBoundCopy();
                copyState.BindValueChanged(onCopyStateChanged);
            }

            userId = api.LocalUser.Value.OnlineID;

            // Both can change off the update thread (the API thread drives the connection state), so the work is
            // moved onto it before anything is touched.
            localUser = api.LocalUser.GetBoundCopy();
            localUser.BindValueChanged(_ => api.Schedule(onAccountChanged));

            apiState = api.State.GetBoundCopy();
            apiState.BindValueChanged(_ => api.Schedule(onConnectionChanged));

            ShowAnswered.BindValueChanged(_ =>
            {
                if (!disposed)
                    changed();
            });
        }

        #region Editor attachment

        /// <summary>
        /// Called by each editor as it loads, before it shows its first screen. When the player asked to place
        /// flags after a reload, this is where placing starts, so the editor comes up locked. An editor on the review copy
        /// always comes up locked, and the reviewer's own editor that a review comes back to gets their held edits back.
        /// </summary>
        internal void Attach(IEditorReviewHost newHost)
        {
            if (disposed)
                return;

            host = newHost;

            // On the update thread, which realm's async runner needs.
            sweepHeldEdits();

            bool onCopy = isOnCopy(newHost);

            if (switchingToCopy && !onCopy)
                switchToCopyOvertaken();

            switchingToCopy = false;
            switchingToRepeat = false;

            // Every way back from the review copy leads to the reviewer's own copy, so it is kept while the editor is away.
            if (!onCopy)
                ownSet = newHost.ReviewBeatmapSet;

            long newSetId = newHost.ReviewBeatmapSet.OnlineID;
            bool setChanged = newSetId != setId;
            setId = newSetId;

            bool accountChanged = checkAccount();

            // One that failed is asked for again as well: the review under way goes on with the last listing meanwhile.
            if (!accountChanged && (setChanged || fetchState.Value is ReviewFetchState.Idle or ReviewFetchState.Unavailable or ReviewFetchState.Failed))
                Refresh();

            if (onCopy)
                attachOnCopy();
            else
                attachOnOwnCopy(newHost, accountChanged);

            changed();
        }

        private void attachOnOwnCopy(IEditorReviewHost ownHost, bool accountChanged)
        {
            if (returningToOwnCopy)
                finishReturn();
            else if (!accountChanged)
            {
                if (placeOnNextAttach)
                {
                    placeOnNextAttach = false;

                    // A refresh in flight is judged on the listing it will replace; its answer checks again.
                    if (placeHereBlocker(acceptRefreshing: true) is string reason)
                        postError(reason);
                    else
                        enterPlacing();
                }
                else if (mode.Value == ReviewSessionMode.Placing && placeHereBlocker(acceptRefreshing: true, acceptReconnecting: true) is string reason)
                {
                    // A difficulty switch can land on one that was never uploaded, or one with stray changes.
                    leavePlacing();
                    postError(reason);
                }

                if (startWhenAttached)
                {
                    startWhenAttached = false;
                    startReview(allowRetry: false);
                }
            }

            if (mode.Value != ReviewSessionMode.Placing && !placeOnNextAttach)
                restoreHeldEdits(ownHost);
        }

        private void attachOnCopy()
        {
            placeOnNextAttach = false;

            // A way back was asked for while the switch here was under way.
            if (returningToOwnCopy)
            {
                requestReturnSwitch();
                return;
            }

            bool wasPlacing = mode.Value == ReviewSessionMode.Placing;

            // The review copy is only for placing flags: an editor on it never runs unlocked.
            if (!wasPlacing)
                enterPlacing();

            if (placeHereBlocker(acceptRefreshing: true, acceptReconnecting: wasPlacing) is string reason)
                beginReturn(reason);
        }

        /// <summary>
        /// Called by an editor that is going away. A later editor may already have attached, in which case nothing changes.
        /// </summary>
        internal void Detach(IEditorReviewHost oldHost)
        {
            if (host != oldHost)
                return;

            host = null;
            changed();
        }

        /// <summary>
        /// The reload that would have started placing did not happen (the switch was cancelled).
        /// </summary>
        internal void CancelPendingPlace()
        {
            placeOnNextAttach = false;
            switchingToCopy = false;
            switchingToRepeat = false;
            repeatToShow = null;

            // The player kept editing rather than leave: an update that was to follow is not happening either.
            leavingToUpdate = false;
        }

        #endregion

        #region Listing

        /// <summary>
        /// Reads the set's reviews again. Does nothing visible when the player is signed out or the set was never
        /// uploaded, beyond reporting <see cref="ReviewFetchState.Unavailable"/>.
        /// </summary>
        public void Refresh()
        {
            if (disposed)
                return;

            fetchRequest?.Cancel();
            fetchRequest = null;

            if (!isSignedIn || setId <= 0)
            {
                forgetReviewToShow();

                FailureMessage = null;
                fetchState.Value = ReviewFetchState.Unavailable;
                changed();
                return;
            }

            var request = new GetMapReviewsRequest(setId);
            long requestedFor = userId;
            long requestedSet = setId;

            request.Success += list =>
            {
                if (fetchRequest != request)
                    return;

                fetchRequest = null;

                if (checkAccount() || requestedFor != userId || requestedSet != setId)
                    return;

                onListLoaded(list);
            };

            request.Failure += e =>
            {
                if (fetchRequest != request)
                    return;

                fetchRequest = null;

                if (e is OperationCanceledException)
                    return;

                // A review waiting on this listing does not start on a later one unasked; the tray offers it again.
                if (startAfterRefresh)
                    abandonPendingStart();

                forgetReviewToShow();

                FailureMessage = isNotFound(e) ? reviews_unavailable : messageFor(e);
                fetchState.Value = ReviewFetchState.Failed;
                changed();
            };

            fetchRequest = request;
            FailureMessage = null;
            fetchState.Value = ReviewFetchState.Loading;
            changed();

            api.Queue(request);
        }

        /// <summary>
        /// Lets go of a review asked for (<see cref="ShowReview"/>) whose listing could not be read: shown on a later one, it
        /// would end the placing or take over the editing the player went on with. An editor opened for the review still waits
        /// for its first listing.
        /// </summary>
        private void forgetReviewToShow()
        {
            if (List != null)
                reviewToShow = null;
        }

        private void onListLoaded(APIMapReviewList list)
        {
            List = list;
            givenToPlayer = list.Beatmaps.Where(b => b.Collaborators?.Contains(userId) == true).Select(b => (int)b.Id).ToHashSet();
            FailureMessage = null;
            fetchState.Value = ReviewFetchState.Loaded;

            reconcileDrafts(list.VersionNo);
            settleUnansweredMoves(list);
            recordBases(list);

            switch (mode.Value)
            {
                case ReviewSessionMode.Viewing:
                    var fresh = Selected == null ? null : findReview(Selected.Id);

                    if (fresh == null)
                    {
                        Selected = null;
                        setMode(ReviewSessionMode.None);
                    }
                    else
                        Selected = fresh;

                    break;

                case ReviewSessionMode.Placing:
                    Selected = ownCurrentReview();

                    // A newer upload (or the player gaining the set) ends placing on the spot, on the review copy by going
                    // back to the reviewer's own copy. With no editor attached (between the editors of a difficulty switch)
                    // there is nothing to judge yet; the next to attach does.
                    if (host != null && !returningToOwnCopy && placeHereBlocker() is string reason)
                        endPlacing(reason);

                    break;
            }

            if (reviewToShow is (long wanted, bool withAnswered))
            {
                reviewToShow = null;
                select(wanted, toFirstFlag: true, withAnswered);
            }

            if (startAfterRefresh)
            {
                startAfterRefresh = false;
                startReview(allowRetry: false);
            }

            changed();
        }

        #endregion

        #region Viewing and placing

        /// <summary>
        /// Shows one review's flags. Leaves placing if the player was placing; on the review copy, by going back to the
        /// reviewer's own copy first, where the review is then shown.
        /// </summary>
        /// <param name="reviewId">The review to show.</param>
        /// <param name="toFirstFlag">Whether the editor goes to the first of its flags, on another difficulty if none are on the open one.</param>
        public void Select(long reviewId, bool toFirstFlag = false) => select(reviewId, toFirstFlag, withAnswered: false);

        /// <param name="reviewId">The review to show.</param>
        /// <param name="toFirstFlag">Whether the editor goes to the first of its flags (<see cref="ShowReview"/>).</param>
        /// <param name="withAnswered">Whether its answered flags are then shown too.</param>
        private void select(long reviewId, bool toFirstFlag, bool withAnswered)
        {
            var review = findReview(reviewId);

            if (review == null)
                return;

            if (onCopyOrReturning)
            {
                selectOnReturn = (reviewId, toFirstFlag, withAnswered);
                beginReturn(null);
                changed();
                return;
            }

            // Picking a review is the player's latest word: a review of their own still waiting for the copy does not take the
            // editor to the copy once it arrives.
            abandonPendingStart();

            bool wasPlacing = mode.Value == ReviewSessionMode.Placing;

            Selected = review;
            setMode(ReviewSessionMode.Viewing);

            if (wasPlacing && host != null)
                giveBackHeldEdits(host);

            changed();

            if (toFirstFlag)
                showFirstFlag(withAnswered);
        }

        /// <summary>
        /// Takes the editor to the first flag of the review that is showing, <see cref="VisibleFlags"/> being up to date. When none
        /// are on the difficulty open but some are on others, to the one with the most of them.
        /// </summary>
        private void showFirstFlag(bool withAnswered)
        {
            if (withAnswered)
                ShowAnswered.Value = true;

            if (flaggedElsewhere() is (BeatmapInfo difficulty, var time))
                host?.SwitchToFlags(difficulty, time);
            else
                host?.ShowFlags(visibleFlags.Min(f => f.AnchorMs));
        }

        private (BeatmapInfo Difficulty, double? FirstFlag)? flaggedElsewhere()
        {
            if (host == null || Selected == null || visibleFlags.Any(f => !MapReviewWire.NamesNoDifficulty(f.Scope)))
                return null;

            var flagged = Selected.Flags.Where(f => !MapReviewWire.NamesNoDifficulty(f.Scope) && (ShowAnswered.Value || !isAnswered(f)))
                                  .GroupBy(f => f.BeatmapId).OrderByDescending(g => g.Count());

            foreach (var flags in flagged)
            {
                if (host.ReviewBeatmapSet.Beatmaps.FirstOrDefault(b => b.OnlineID > 0 && b.OnlineID == flags.Key) is BeatmapInfo difficulty)
                    return (difficulty, flags.Min(f => f.AnchorMs));
            }

            return null;
        }

        /// <summary>
        /// Shows one review's flags as picking it does (<see cref="Select"/>), and takes the editor to the first of them. The
        /// listing is read for it first, since the review may be newer than the one in hand; with no editor yet, the one the
        /// next editor reads is waited for. A review that is gone by then shows nothing, nor does one whose listing fails to load
        /// in an editor that already has one.
        /// </summary>
        /// <param name="reviewId">The review to show.</param>
        /// <param name="withAnswered">Whether to turn <see cref="ShowAnswered"/> on for it. It is left as it is otherwise.</param>
        public void ShowReview(long reviewId, bool withAnswered = false)
        {
            reviewToShow = (reviewId, withAnswered);

            if (host != null)
                Refresh();
        }

        /// <summary>
        /// Shows no review. On the review copy, goes back to the reviewer's own copy.
        /// </summary>
        public void Deselect()
        {
            if (mode.Value == ReviewSessionMode.None && Selected == null)
                return;

            if (onCopyOrReturning)
            {
                beginReturn(null);
                changed();
                return;
            }

            bool wasPlacing = mode.Value == ReviewSessionMode.Placing;

            Selected = null;
            setMode(ReviewSessionMode.None);

            if (wasPlacing && host != null)
                giveBackHeldEdits(host);

            changed();
        }

        /// <summary>
        /// Starts placing flags right here, which locks the editor: only on a copy exactly as uploaded (the reviewer's own
        /// with nothing unsaved, or the review copy). <see cref="StartReview"/> is what the player asks for, and goes wherever
        /// the review can happen.
        /// </summary>
        /// <returns>False, with nothing changed, when placing cannot start here.</returns>
        public bool StartPlacing()
        {
            if (mode.Value == ReviewSessionMode.Placing)
                return true;

            if (returningToOwnCopy || placeHereBlocker() != null)
                return false;

            enterPlacing();
            changed();
            return true;
        }

        /// <summary>
        /// Stops placing flags and unlocks the editor. Unsent flags stay on disk. On the review copy, the editor goes back to
        /// the reviewer's own copy, staying locked until it is there. Held edits come back either way.
        /// </summary>
        public void StopPlacing()
        {
            if (mode.Value != ReviewSessionMode.Placing)
                return;

            endPlacing(null);
            changed();
        }

        /// <summary>
        /// Drops the unsaved changes (asking first) and reloads the difficulty, and the reloaded editor starts placing as it
        /// comes up: "Discard changes" for a copy whose only difference is unsaved edits.
        /// </summary>
        public void DiscardChangesAndPlace()
        {
            if (host == null || onCopyOrReturning)
                return;

            if (hardBlocker() is string reason)
            {
                postError(reason);
                return;
            }

            host.DiscardAndReload(() => placeOnNextAttach = true);
        }

        /// <summary>
        /// "Discard changes": for unsaved edits only, <see cref="DiscardChangesAndPlace"/>; for saved edits, which the tray has
        /// confirmed, replaces the reviewer's copy with the upload by leaving the editor (without asking about unsaved changes)
        /// and downloading the update.
        /// </summary>
        public void DiscardLocalChanges()
        {
            switch (LocalCopy)
            {
                case ReviewLocalCopy.UnsavedChanges:
                    DiscardChangesAndPlace();
                    break;

                case ReviewLocalCopy.Changed:
                    updateMapAndExit(askToSave: false);
                    break;
            }
        }

        /// <summary>
        /// "Update my copy": leaves the editor and downloads the latest upload of the set. The reviewer's unsaved edits, held ones
        /// included (<see cref="DifficultiesWithUnsavedEdits"/>), go with their copy, so the tray asks first.
        /// </summary>
        /// <param name="confirmed">Whether the player was asked and lets their changes go. Otherwise the editor is left through
        /// the usual save prompt.</param>
        public void UpdateMapAndExit(bool confirmed = false) => updateMapAndExit(askToSave: !confirmed);

        private void updateMapAndExit(bool askToSave)
        {
            if (host == null || onCopyOrReturning)
                return;

            // Captured now: the editor, its loader and this session are gone by the time the download starts.
            var set = host.ReviewBeatmapSet;
            string title = host.ReviewBeatmap.Metadata.GetDisplayTitle();
            var setDownloader = downloader;
            var notificationOverlay = notifications;
            var runner = performer;
            var ownDifficulties = set.Beatmaps.Select(b => b.ID).ToArray();

            leavingToUpdate = true;

            if (askToSave)
                host.PromptToSaveThenExit(afterExit);
            else
                host.ExitWithoutSaving(afterExit);

            void afterExit()
            {
                // The update gives every difficulty a new local id, which no held edits could come back on.
                dropHeldEdits(ownDifficulties);

                if (runner == null)
                    startUpdate();
                else
                    runner.PerformFromScreen(_ => startUpdate(), SongSelectChoice.SCREEN_TYPES);
            }

            void startUpdate()
            {
                if (setDownloader == null)
                    return;

                if (setDownloader.GetExistingDownload(set) != null)
                {
                    notificationOverlay?.Post(new SimpleNotification { Text = EditorReviewStrings.AlreadyUpdatingMap(title) });
                    return;
                }

                setDownloader.DownloadAsUpdate(set);
                notificationOverlay?.Post(new SimpleNotification { Text = EditorReviewStrings.UpdatingMap(title) });
            }
        }

        private void enterPlacing()
        {
            Selected = ownCurrentReview();
            setMode(ReviewSessionMode.Placing);
        }

        private void leavePlacing()
        {
            Selected = null;
            setMode(ReviewSessionMode.None);
        }

        private void setMode(ReviewSessionMode newMode)
        {
            mode.Value = newMode;
            locked.Value = newMode == ReviewSessionMode.Placing;
        }

        /// <summary>
        /// Why no review can begin at all, whatever copy the editor is on: the reason, or null.
        /// </summary>
        /// <param name="acceptRefreshing">Whether the last listing still counts while a newer one is being read.
        /// Only safe where the answer is checked again when it lands (placing re-checks in <see cref="onListLoaded"/>).</param>
        /// <param name="acceptReconnecting">Whether a player whose connection is down for the moment still counts as signed in:
        /// for placing that is under way, which needs no connection until something is sent.</param>
        private string? hardBlocker(bool acceptRefreshing = false, bool acceptReconnecting = false)
        {
            bool connected = api.State.Value == APIState.Online || (acceptReconnecting && api.State.Value is APIState.Failing or APIState.Connecting);

            if (!connected || !isSignedIn)
                return blocker_sign_in;

            if (host == null || setId <= 0)
                return blocker_set_not_uploaded;

            bool listUsable = fetchState.Value == ReviewFetchState.Loaded || (acceptRefreshing && fetchState.Value == ReviewFetchState.Loading);

            if (!listUsable || List == null)
                return FailureMessage ?? blocker_loading;

            if (WorksOnMap)
                return blocker_own_map;

            if (!List.Reviewable)
                return blocker_not_reviewable;

            return null;
        }

        /// <summary>
        /// Why flags cannot be placed on the difficulty open in the editor: a hard blocker (<see cref="hardBlocker"/>), or a
        /// copy that is not exactly the upload. On the review copy that can only mean a newer upload.
        /// </summary>
        /// <param name="acceptRefreshing">As for <see cref="hardBlocker"/>.</param>
        /// <param name="acceptReconnecting">As for <see cref="hardBlocker"/>.</param>
        private string? placeHereBlocker(bool acceptRefreshing = false, bool acceptReconnecting = false)
        {
            if (hardBlocker(acceptRefreshing, acceptReconnecting) is string reason)
                return reason;

            string? differs = differsFromUpload();

            if (differs != null && host != null && isOnCopy(host))
                return blocker_newer_upload;

            return differs;
        }

        private string? differsFromUpload()
        {
            if (host == null || List == null)
                return blocker_set_not_uploaded;

            var current = host.ReviewBeatmap;

            if (current.OnlineID <= 0)
                return blocker_difficulty_not_uploaded;

            bool currentIsLive = false;
            var localBeatmaps = host.ReviewBeatmapSet.Beatmaps;

            for (int i = 0; i < List.Beatmaps.Count; i++)
            {
                var live = List.Beatmaps[i];

                if (live.Id == current.OnlineID)
                {
                    currentIsLive = true;

                    // The open difficulty's own info is the one a save refreshes.
                    if (!sameChecksum(current.MD5Hash, live.Checksum))
                        return blocker_out_of_date;

                    continue;
                }

                BeatmapInfo? local = null;

                for (int j = 0; j < localBeatmaps.Count; j++)
                {
                    if (localBeatmaps[j].OnlineID == live.Id)
                    {
                        local = localBeatmaps[j];
                        break;
                    }
                }

                if (local == null || !sameChecksum(local.MD5Hash, live.Checksum))
                    return blocker_out_of_date;
            }

            // Uploaded once, but no longer part of the map: the server would refuse every flag on it.
            if (!currentIsLive)
                return blocker_difficulty_not_live;

            if (host.HasUnsavedChanges)
                return blocker_unsaved;

            return null;
        }

        private static bool sameChecksum(string local, string server) => string.Equals(local, server, StringComparison.OrdinalIgnoreCase);

        #endregion

        #region Drafts

        /// <summary>
        /// Keeps a new unsent flag, placed on the difficulty open in the editor.
        /// </summary>
        /// <param name="flag">The flag to keep.</param>
        /// <param name="difficulty">The difficulty it goes on instead, one that <see cref="CanFlag"/>.</param>
        /// <returns>The flag's key (its local id), or 0 when the player is not placing (or the editor is on its way back from
        /// the review copy) or <see cref="DraftRoom"/> is used up, in which case nothing is kept.</returns>
        public long AddDraft(APIMapReviewFlag flag, BeatmapInfo? difficulty = null) => addDraft(flag, true, difficulty);

        /// <summary>
        /// Whether flags can be placed on <paramref name="difficulty"/>, another one of the set than the open one: it is part
        /// of the upload under review, as it is there.
        /// </summary>
        public bool CanFlag(BeatmapInfo difficulty)
            => mode.Value == ReviewSessionMode.Placing && difficulty.OnlineID > 0
                                                       && List?.Beatmaps.Any(live => live.Id == difficulty.OnlineID && sameChecksum(difficulty.MD5Hash, live.Checksum)) == true;

        /// <summary>
        /// Keeps several new unsent flags at once, as <see cref="AddDraft"/> keeps one, and as one step of the editor's Undo.
        /// Only as many as <see cref="DraftRoom"/> allows are kept, the first ones; that also keeps the unsent flags within
        /// what one submission may carry.
        /// </summary>
        /// <returns>The keys of the flags kept, in order: empty when the player is not placing (or the editor is on its way
        /// back from the review copy) or there is no room.</returns>
        public IReadOnlyList<long> AddDrafts(IReadOnlyList<APIMapReviewFlag> flags)
        {
            int count = Math.Min(flags.Count, Math.Min(DraftRoom, MAX_FLAGS_PER_SUBMISSION - drafts.Count));

            if (mode.Value != ReviewSessionMode.Placing || returningToOwnCopy || count <= 0)
                return Array.Empty<long>();

            var keys = new long[count];
            var changes = new DraftChange[count];

            for (int i = 0; i < count; i++)
            {
                stampDifficulty(flags[i], null);

                changes[i] = keepDraft(flags[i]);
                keys[i] = changes[i].Key;
            }

            recordDraftStep(changes);
            saveDrafts();
            changed();

            return keys;
        }

        /// <summary>Puts <paramref name="flag"/>, stamped with its difficulty, on the unsent flags as a new one.</summary>
        /// <returns>The change, for the undo history.</returns>
        private DraftChange keepDraft(APIMapReviewFlag flag)
        {
            flag.Id = 0;
            flag.LocalId = --lastLocalId;
            drafts.Add(flag);

            return new DraftChange(flag.LocalId, drafts.Count - 1, null, flag.Clone());
        }

        /// <param name="flag">The flag to keep.</param>
        /// <param name="undoable">Whether the editor's Undo can take it back (see <see cref="UndoDraftChange"/>).</param>
        /// <param name="difficulty">The difficulty it goes on, or null for the open one.</param>
        private long addDraft(APIMapReviewFlag flag, bool undoable, BeatmapInfo? difficulty = null)
        {
            if (mode.Value != ReviewSessionMode.Placing || returningToOwnCopy || DraftRoom <= 0)
                return 0;

            flag.Id = 0;
            flag.LocalId = --lastLocalId;
            stampDifficulty(flag, null, difficulty);

            drafts.Add(flag);

            if (undoable)
                recordDraftChange(flag.LocalId, drafts.Count - 1, null, flag);

            saveDrafts();
            changed();

            return flag.LocalId;
        }

        /// <summary>
        /// Replaces an unsent flag, keeping its key and the difficulty it was placed on. A converted flag edited this way is the
        /// player's own from then on: converting again keeps it.
        /// </summary>
        public void UpdateDraft(long key, APIMapReviewFlag flag)
        {
            int index = drafts.FindIndex(d => d.LocalId == key);

            if (index < 0)
                return;

            if (submitting != null && submitting.Keys.Contains(key))
                submitting.Edited.Add(key);

            // Changed since it was moved: it is no longer only a copy, so it is kept either way.
            unansweredMoves.Remove(key);

            flag.Id = 0;
            flag.LocalId = key;
            flag.Converted = false;
            stampDifficulty(flag, drafts[index]);

            recordDraftChange(key, index, drafts[index], flag);

            drafts[index] = flag;
            saveDrafts();
            changed();
        }

        public void RemoveDraft(long key) => removeDraft(key, true);

        /// <param name="key">The flag's local id.</param>
        /// <param name="undoable">Whether the editor's Undo can put it back (see <see cref="UndoDraftChange"/>).</param>
        private void removeDraft(long key, bool undoable)
        {
            int index = drafts.FindIndex(d => d.LocalId == key);

            if (index < 0)
                return;

            if (undoable)
                recordDraftChange(key, index, drafts[index], null);

            drafts.RemoveAt(index);
            saveDrafts();
            changed();
        }

        private void stampDifficulty(APIMapReviewFlag flag, APIMapReviewFlag? placedAs, BeatmapInfo? difficulty = null)
        {
            if (MapReviewWire.NamesNoDifficulty(flag.Scope))
            {
                flag.BeatmapId = null;
                flag.BeatmapMd5 = null;
                return;
            }

            flag.BeatmapId = placedAs?.BeatmapId ?? difficulty?.OnlineID ?? CurrentBeatmapOnlineId;
            flag.BeatmapMd5 = (placedAs?.BeatmapMd5 ?? difficulty?.MD5Hash ?? CurrentBeatmapMd5).ToLowerInvariant();
        }

        /// <summary>
        /// Brings the drafts in line with a fresh listing: read from disk the first time, dropped when they were
        /// placed on an older round.
        /// </summary>
        private void reconcileDrafts(int round)
        {
            if (!draftsLoaded)
            {
                // An unreadable file reads as none; it is left alone (or set aside) rather than written over.
                var stored = draftStore.Load(userId, setId);

                drafts.Clear();
                drafts.AddRange(stored?.Flags ?? new List<APIMapReviewFlag>());
                draftsRound = stored?.Round ?? round;
                draftsLoaded = true;

                foreach (var draft in drafts)
                    lastLocalId = Math.Min(lastLocalId, draft.LocalId);
            }

            bool discarded = drafts.Count > 0 && draftsRound != round;

            if (discarded)
            {
                discardedDraftCount += drafts.Count;
                drafts.Clear();
                clearDraftHistory();
                forgetRepeats();
            }

            draftsRound = round;

            // Kept drafts are on disk as they are; only dropping some changes the file.
            if (discarded)
                saveDrafts();
        }

        private void saveDrafts()
        {
            if (!draftsLoaded || setId <= 0 || userId <= APIUser.SYSTEM_USER_ID)
                return;

            draftStore.Save(userId, setId, draftsRound, drafts);
        }

        #endregion

        #region Writes

        /// <summary>
        /// Sends the unsent flags that exist now as the player's review: at most <see cref="MAX_FLAGS_PER_SUBMISSION"/>,
        /// and no more than the review has room for. On success exactly those are removed; on failure all of them stay.
        /// </summary>
        /// <remarks>
        /// The server may store a submission whose answer never reaches the session (the editor closed, or the player
        /// changed, while it was in flight), so such a submission is left to finish, and its answer still removes what it
        /// stored from the unsent flags on disk. Otherwise the next submission would send them again.
        /// </remarks>
        public void Submit()
        {
            if (drafts.Count == 0 || !canWrite())
                return;

            if (WorksOnMap)
            {
                postError(blocker_own_map);
                return;
            }

            int room = MAX_LIVE_FLAGS_PER_REVIEW - (ownCurrentReview()?.Flags.Count ?? 0);

            if (room <= 0)
            {
                postError(EditorReviewStrings.ReviewFullSent(MAX_LIVE_FLAGS_PER_REVIEW));
                return;
            }

            var sent = drafts.Take(Math.Min(MAX_FLAGS_PER_SUBMISSION, room)).ToList();
            var submission = new Submission(userId, setId, draftsRound, sent);

            submitting = submission;

            runWrite(new SubmitMapReviewRequest(setId, List!.VersionNo, sent), review =>
            {
                forgetSent(submission);
                replaceReview(review);
            }, EditorReviewStrings.ReviewSent, reviews_unavailable, _ => forgetSent(submission));
        }

        /// <summary>
        /// Takes back one of the player's own submitted flags, while the owner has not answered it.
        /// </summary>
        public void Withdraw(long flagId)
        {
            if (!canWrite())
                return;

            runWrite(new WithdrawMapReviewFlagRequest(setId, flagId), replaceReview, EditorReviewStrings.FlagWithdrawn);
        }

        /// <summary>
        /// Changes one of the player's own submitted flags in place, while the owner has not answered it: its kind,
        /// severity and detail become those of <paramref name="edited"/>. Its place, snapshot and difficulty never change
        /// (the server keeps the ones it stored), so this is not a move (see <see cref="MoveSent"/>).
        /// </summary>
        /// <param name="flagId">The flag's server id.</param>
        /// <param name="edited">The flag as the player set it up; only its kind, severity and detail are sent.</param>
        /// <param name="finished">Told whether the change went through, once its answer is in, while the session still follows
        /// it.</param>
        /// <returns>Whether the change was sent.</returns>
        public bool EditSent(long flagId, APIMapReviewFlag edited, Action<bool>? finished = null)
        {
            if (!canWrite())
                return false;

            runWrite(new EditMapReviewFlagRequest(setId, flagId, edited), review =>
            {
                replaceReview(review);
                finished?.Invoke(true);
            }, EditorReviewStrings.FlagEdited, failed: _ => finished?.Invoke(false));
            return true;
        }

        /// <summary>
        /// Moves one of the player's own submitted flags to <paramref name="moved"/>, a copy of it on its new place. The
        /// server can't move a flag, so the flag is withdrawn and the copy becomes an unsent flag, to be submitted again.
        /// </summary>
        /// <remarks>
        /// The copy is kept before the withdrawal is sent, so nothing is lost when its answer never arrives (the editor
        /// closed, or the player changed, while it was in flight). It is taken away again when the server refuses the
        /// withdrawal, so the flag is not left both sent and unsent. When the withdrawal fails without an answer (the
        /// connection dropped), the server may have done it: the listing is read again, and the copy is taken away only if
        /// that still has the flag.
        /// </remarks>
        /// <returns>Whether the move was started.</returns>
        public bool MoveSent(long flagId, APIMapReviewFlag moved)
        {
            if (mode.Value != ReviewSessionMode.Placing || !canWrite())
                return false;

            if (DraftRoom <= 0)
            {
                postError(EditorReviewStrings.ReviewFull);
                return false;
            }

            // A change to a sent flag, so neither the copy nor taking it away again is the editor's Undo to take back.
            long key = addDraft(moved, false);

            if (key == 0)
                return false;

            runWrite(new WithdrawMapReviewFlagRequest(setId, flagId), replaceReview, EditorReviewStrings.FlagMoved, failed: e =>
            {
                if (certainlyNotDone(e))
                {
                    removeDraft(key, false);
                    return;
                }

                unansweredMoves[key] = flagId;
                Refresh();
            });
            return true;
        }

        /// <summary>
        /// Takes away the moved copies whose flag <paramref name="list"/> still has: those were not withdrawn after all.
        /// </summary>
        private void settleUnansweredMoves(APIMapReviewList list)
        {
            if (unansweredMoves.Count == 0)
                return;

            var moves = unansweredMoves.ToArray();
            unansweredMoves.Clear();

            foreach (var (key, flagId) in moves)
            {
                if (list.Reviews.Any(r => r.Flags.Any(f => f.Id == flagId)))
                    removeDraft(key, false);
            }
        }

        /// <summary>
        /// The owner marks a flag fixed, won't fix (with <paramref name="note"/>), or open again.
        /// </summary>
        /// <param name="flagId">The flag's server id.</param>
        /// <param name="status">One of the status strings in <see cref="MapReviewWire"/>.</param>
        /// <param name="note">The won't fix reason; null for the other two.</param>
        public void Resolve(long flagId, string status, string? note)
        {
            if (!canWrite())
                return;

            LocalisableString done = status switch
            {
                MapReviewWire.STATUS_FIXED => EditorReviewStrings.FlagFixed,
                MapReviewWire.STATUS_WONT_FIX => EditorReviewStrings.FlagWontFix,
                _ => EditorReviewStrings.FlagReopened,
            };

            runWrite(new ResolveMapReviewFlagRequest(setId, flagId, status, note), replaceReview, done);
        }

        /// <summary>
        /// The owner hides a review from their tray, or shows it again.
        /// </summary>
        public void SetHidden(long reviewId, bool hidden)
        {
            if (!canWrite())
                return;

            runWrite(new HideMapReviewRequest(setId, reviewId, hidden), replaceReview, hidden ? EditorReviewStrings.ReviewHidden : EditorReviewStrings.ReviewShown);
        }

        /// <summary>
        /// Deletes a review: the player's own while none of its flags is answered, or anyone's for a moderator.
        /// </summary>
        public void Delete(long reviewId)
        {
            if (!canWrite())
                return;

            runWrite(new DeleteMapReviewRequest(setId, reviewId), _ =>
            {
                List?.Reviews.RemoveAll(r => r.Id == reviewId);

                if (Selected?.Id == reviewId)
                {
                    Selected = null;

                    // Placing carries on: the next submission starts a fresh review.
                    if (mode.Value == ReviewSessionMode.Viewing)
                        setMode(ReviewSessionMode.None);
                }
            }, EditorReviewStrings.ReviewDeleted);
        }

        private bool canWrite()
        {
            if (disposed || isBusy.Value)
                return false;

            if (api.State.Value != APIState.Online || !isSignedIn)
            {
                postError(blocker_sign_in);
                return false;
            }

            return List != null && setId > 0;
        }

        /// <param name="request">The write.</param>
        /// <param name="apply">What its answer changes, while the session still follows it.</param>
        /// <param name="done">What the player is told when it went through.</param>
        /// <param name="notFound">What the player is told when the server no longer has what it was about; by default,
        /// that the review or flag no longer exists.</param>
        /// <param name="orphaned">What its answer changes when it arrives after the session let go of the write.</param>
        /// <param name="failed">What a failure undoes, while the session still follows the write. The server may have done the
        /// write all the same (see <see cref="certainlyNotDone"/>).</param>
        private void runWrite<T>(APIRequest<T> request, Action<T> apply, LocalisableString done, string? notFound = null, Action<T>? orphaned = null,
                                 Action<Exception>? failed = null)
            where T : class
        {
            long requestedFor = userId;

            request.Success += result =>
            {
                if (writeRequest != request)
                {
                    orphaned?.Invoke(result);
                    return;
                }

                writeRequest = null;
                submitting = null;
                isBusy.Value = false;

                if (checkAccount() || requestedFor != userId)
                {
                    orphaned?.Invoke(result);
                    return;
                }

                apply(result);
                changed();
                post(done);
            };

            request.Failure += e =>
            {
                if (writeRequest != request)
                    return;

                writeRequest = null;
                submitting = null;
                isBusy.Value = false;

                if (e is OperationCanceledException)
                    return;

                failed?.Invoke(e);

                // The server's "not found" is not written for the player; the review or flag went away elsewhere
                // (withdrawn, deleted by a moderator, or the set hidden).
                bool gone = isNotFound(e);

                postError(gone ? notFound ?? no_longer_exists : messageFor(e));

                // A conflict means the set moved on (a new upload, a status change), and a missing target means the
                // listing is stale: read it again either way.
                if (gone || e is APIException { StatusCode: HttpStatusCode.Conflict })
                    Refresh();
            };

            writeRequest = request;
            isBusy.Value = true;

            api.Queue(request);
        }

        /// <summary>
        /// Puts a review returned by a write in place of the listed one with its id, or first in the listing when it is new.
        /// </summary>
        private void replaceReview(APIMapReview review)
        {
            if (List == null)
                return;

            int index = List.Reviews.FindIndex(r => r.Id == review.Id);

            if (index >= 0)
                List.Reviews[index] = review;
            else
                List.Reviews.Insert(0, review);

            if (Selected?.Id == review.Id)
                Selected = review;
            else if (mode.Value == ReviewSessionMode.Placing && review.UserId == userId && review.Current)
            {
                // The player has one live review a round, so a different one coming back means the server started afresh
                // (the one shown was deleted elsewhere): it takes the old one's place.
                List.Reviews.RemoveAll(r => r.Id != review.Id && r.UserId == userId && r.Current);
                Selected = review;
            }
        }

        /// <summary>
        /// Removes from the unsent flags those <paramref name="submission"/> stored, except any changed since it was sent,
        /// which were not sent as they now stand. Works on the file when the session no longer holds that player's drafts.
        /// </summary>
        private void forgetSent(Submission submission)
        {
            bool stored(APIMapReviewFlag d) => submission.Keys.Contains(d.LocalId) && !submission.Edited.Contains(d.LocalId);

            if (!disposed && draftsLoaded && userId == submission.UserId && setId == submission.SetId)
            {
                // The review is sent: what led up to it is no longer anything to undo.
                clearDraftHistory();
                forgetRepeats();

                if (drafts.RemoveAll(stored) > 0)
                {
                    saveDrafts();
                    changed();
                }

                return;
            }

            var file = draftStore.Load(submission.UserId, submission.SetId);

            if (file == null || file.Value.Round != submission.Round)
                return;

            if (file.Value.Flags.RemoveAll(stored) > 0)
                draftStore.Save(submission.UserId, submission.SetId, submission.Round, file.Value.Flags);
        }

        /// <summary>
        /// Stops following the write in flight. A submission is left to finish (see <see cref="Submit"/>); any other
        /// write is abandoned.
        /// </summary>
        private void letGoOfWrite()
        {
            if (submitting == null)
                writeRequest?.Cancel();

            submitting = null;
            writeRequest = null;
            isBusy.Value = false;
        }

        /// <summary>
        /// One submission: who sent it for which set and round, the keys of the unsent flags it carries, and those of
        /// them changed after it was sent.
        /// </summary>
        private class Submission
        {
            public readonly long UserId;
            public readonly long SetId;
            public readonly int Round;
            public readonly HashSet<long> Keys = new HashSet<long>();
            public readonly HashSet<long> Edited = new HashSet<long>();

            public Submission(long userId, long setId, int round, IEnumerable<APIMapReviewFlag> sent)
            {
                UserId = userId;
                SetId = setId;
                Round = round;

                foreach (var flag in sent)
                    Keys.Add(flag.LocalId);
            }
        }

        #endregion

        public ReviewSummary Summarise(APIMapReview review)
        {
            long current = CurrentBeatmapOnlineId;
            int onThisDifficulty = 0;
            int resolved = 0;
            int addedLater = 0;

            foreach (var flag in review.Flags)
            {
                if (isOnDifficulty(flag, current))
                    onThisDifficulty++;

                if (isAnswered(flag))
                    resolved++;

                if (flag.Batch > 1)
                    addedLater++;
            }

            return new ReviewSummary(review.Flags.Count, onThisDifficulty, resolved, addedLater);
        }

        #region Account

        private bool isSignedIn => api.State.Value != APIState.Offline && api.LocalUser.Value.OnlineID > APIUser.SYSTEM_USER_ID;

        private void onAccountChanged()
        {
            if (!disposed)
                checkAccount();
        }

        private void onConnectionChanged()
        {
            if (disposed || checkAccount())
                return;

            // Coming back online after the listing was skipped (or flushed by an outage) reads it again.
            if (api.State.Value == APIState.Online && (fetchState.Value == ReviewFetchState.Unavailable || fetchState.Value == ReviewFetchState.Failed))
                Refresh();
            else
                changed();
        }

        /// <summary>
        /// When the signed-in player is not the one the session was built for, starts over for the new one:
        /// stops placing or viewing, drops the listing and the unsent flags held in memory (theirs stay on disk),
        /// abandons any request in flight and reads the listing again. On the review copy, placing stops by going back to the
        /// reviewer's own copy, so the editor stays locked until it is there.
        /// </summary>
        /// <returns>Whether the player had changed.</returns>
        private bool checkAccount()
        {
            long now = api.LocalUser.Value.OnlineID;

            if (now == userId)
                return false;

            userId = now;

            fetchRequest?.Cancel();
            fetchRequest = null;
            letGoOfWrite();
            forgetCopyRequest();
            abandonConversion();
            forgetRepeats();

            bool backFromCopy = onCopyOrReturning;
            bool wasPlacing = mode.Value == ReviewSessionMode.Placing;

            placeOnNextAttach = false;
            selectOnReturn = null;
            Selected = null;

            if (backFromCopy)
            {
                setMode(ReviewSessionMode.Placing);
                beginReturn(null);
            }
            else
            {
                setMode(ReviewSessionMode.None);

                if (wasPlacing && host != null)
                    giveBackHeldEdits(host);
            }

            List = null;
            givenToPlayer = [];
            FailureMessage = null;
            fetchState.Value = ReviewFetchState.Idle;

            drafts.Clear();
            unansweredMoves.Clear();
            draftsLoaded = false;
            draftsRound = 0;
            clearDraftHistory();

            Refresh();
            return true;
        }

        #endregion

        private void changed()
        {
            collectVisible(visibleFlags, CurrentBeatmapOnlineId, true);

            // The difficulty open may have changed, and each has its own history.
            updateDraftHistory();
            reconcileRepeats();

            Revision++;
        }

        /// <summary>
        /// Fills <paramref name="flags"/> with those on another difficulty of the set than the open one, chosen as
        /// <see cref="VisibleFlags"/> are. The ones that name no difficulty are left to the open one. They change only when
        /// <see cref="Revision"/> does.
        /// </summary>
        public void CollectFlagsOn(BeatmapInfo difficulty, List<APIMapReviewFlag> flags) => collectVisible(flags, difficulty.OnlineID, false);

        /// <param name="visible">The list to fill.</param>
        /// <param name="beatmapId">The difficulty's online id.</param>
        /// <param name="withGeneral">Whether to take the flags that name no difficulty as well.</param>
        private void collectVisible(List<APIMapReviewFlag> visible, long beatmapId, bool withGeneral)
        {
            visible.Clear();

            if (Selected != null && mode.Value != ReviewSessionMode.None)
                addVisible(Selected.Flags);

            if (mode.Value == ReviewSessionMode.Placing)
                addVisible(drafts);

            void addVisible(List<APIMapReviewFlag> flags)
            {
                bool showAnswered = ShowAnswered.Value;

                foreach (var flag in flags)
                {
                    if (isOnDifficulty(flag, beatmapId) && (withGeneral || !MapReviewWire.NamesNoDifficulty(flag.Scope)) && (showAnswered || !isAnswered(flag)))
                        visible.Add(flag);
                }
            }
        }

        private static bool isOnDifficulty(APIMapReviewFlag flag, long beatmapId)
            => MapReviewWire.NamesNoDifficulty(flag.Scope) || (beatmapId > 0 && flag.BeatmapId == beatmapId);

        /// <summary>
        /// Whether the owner has marked the flag fixed or won't fix. An unsent flag has no status, so it never is.
        /// </summary>
        private static bool isAnswered(APIMapReviewFlag flag)
            => flag.Status == MapReviewWire.STATUS_FIXED || flag.Status == MapReviewWire.STATUS_WONT_FIX;

        private APIMapReview? findReview(long reviewId) => List?.Reviews.Find(r => r.Id == reviewId);

        private APIMapReview? ownCurrentReview() => List?.Reviews.Find(r => r.UserId == userId && r.Current);

        private static bool isNotFound(Exception e)
            => e is APIException { StatusCode: HttpStatusCode.NotFound }
               // A body without an error message arrives as the bare status name.
               || (e is WebException && e.Message == nameof(HttpStatusCode.NotFound));

        /// <summary>
        /// Whether a failed write surely changed nothing on the server: it was refused, or never sent. After any other failure
        /// (a timeout, a dropped connection) the server may have done it without the answer arriving.
        /// </summary>
        private static bool certainlyNotDone(Exception e)
            => (e is APIException { StatusCode: HttpStatusCode code } && (int)code >= 400 && (int)code < 500)
               || isNotFound(e)
               || e is APIAccess.WebRequestFlushedException
               || (e is WebException && e.Message == APIAccess.NOT_LOGGED_IN_MESSAGE);

        /// <summary>
        /// The server's own words when it sent some, otherwise a general apology.
        /// </summary>
        private static string messageFor(Exception e)
        {
            if (e is APIException && !string.IsNullOrEmpty(e.Message))
                return e.Message;

            if (e is WebException && e.Message == APIAccess.NOT_LOGGED_IN_MESSAGE)
                return blocker_sign_in;

            return write_failed;
        }

        private void post(LocalisableString text) => notifications?.Post(new SimpleNotification { Text = text });

        private void postError(LocalisableString text) => notifications?.Post(new SimpleErrorNotification { Text = text });

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;

            fetchRequest?.Cancel();
            fetchRequest = null;
            letGoOfWrite();
            abandonConversion();
            forgetRepeats();

            localUser.UnbindAll();
            apiState.UnbindAll();

            disposeCopySource();

            GC.SuppressFinalize(this);
        }
    }
}
