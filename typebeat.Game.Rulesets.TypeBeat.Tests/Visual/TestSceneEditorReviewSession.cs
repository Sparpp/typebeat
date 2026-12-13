// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The editor's map review session against a faked server: who may place flags and why not, what the remedies
    /// do, that submitting removes exactly the flags it sent, that writes are single-flight and keep drafts on
    /// failure, where drafts are kept, and what a change of player does. An editor stand-in replaces the editor,
    /// whose own part (the lock) is covered by <see cref="TestSceneEditorReviewLock"/>.
    /// </summary>
    public partial class TestSceneEditorReviewSession : OsuTestScene
    {
        private const int other_user_id = 2002;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private ReviewTestSetup server = null!;
        private ReviewTestSetup.RecordingNotifications notifications = null!;
        private TemporaryNativeStorage? storage;
        private EditorStandIn host = null!;
        private EditorReviewSession? session;

        private EditorReviewSession reviews => session!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("set up the server and the editor stand-in", () =>
            {
                session?.Dispose();
                session = null;
                storage?.Dispose();
                storage = new TemporaryNativeStorage($@"review-session-{Guid.NewGuid():N}");

                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                server = new ReviewTestSetup();
                server.Install(dummyApi);
                notifications = new ReviewTestSetup.RecordingNotifications();
                host = new EditorStandIn();
            });
        }

        [Test]
        public void TestReviewerMayPlaceAndOwnerMayNot()
        {
            startSession();

            AddAssert("not the owner", () => !reviews.IsOwner && !reviews.CanModerate);
            AddAssert("nothing blocks placing", () => reviews.PlacingBlocker, () => Is.Null);
            AddAssert("placing starts", () => reviews.StartPlacing());
            AddAssert("locked while placing", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);
            AddAssert("no own review yet", () => reviews.Selected, () => Is.Null);
            AddStep("stop placing", () => reviews.StopPlacing());
            AddAssert("unlocked", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);

            AddStep("serve the listing as the owner gets it", () => server.List = ReviewTestSetup.OwnerList());
            startSession();

            AddAssert("the owner", () => reviews.IsOwner);
            AddAssert("blocked as the owner", () => reviews.PlacingBlocker, () => Is.EqualTo(EditorReviewStrings.OwnMap.ToString()));
            AddAssert("placing refused", () => !reviews.StartPlacing());
            AddAssert("nothing changed", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);
        }

        [Test]
        public void TestOwnerViewsAReviewAndResolvesItsFlags()
        {
            AddStep("serve the listing as the owner gets it", () => server.List = ReviewTestSetup.OwnerList());
            startSession();

            AddStep("pick the first review", () => reviews.Select(501));
            AddAssert("viewing, not locked", () => reviews.Mode.Value == ReviewSessionMode.Viewing && !reviews.Locked.Value);
            AddAssert("shows the flags on this difficulty and the set-wide one",
                () => reviews.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9001, 9003 }));
            AddAssert("may resolve", () => reviews.CanResolve);
            AddAssert("first review counted", () => reviews.Summarise(reviews.List!.Reviews[0]), () => Is.EqualTo(new ReviewSummary(3, 2, 0, 0)));
            AddAssert("second review counted", () => reviews.Summarise(reviews.List!.Reviews[1]), () => Is.EqualTo(new ReviewSummary(1, 1, 0, 1)));

            int revision = 0;
            AddStep("mark a flag fixed", () =>
            {
                revision = reviews.Revision;
                reviews.Resolve(9001, MapReviewWire.STATUS_FIXED, null);
            });
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);
            AddAssert("sent as fixed without a note",
                () => server.RequestsOf<ResolveMapReviewFlagRequest>().Single().Body, () => Is.EqualTo(@"{""status"":""fixed""}"));
            AddAssert("the selected review was replaced", () => reviews.Selected, () => Is.SameAs(reviews.List!.Reviews[0]));
            AddAssert("the flag reads fixed", () => flagIn(reviews.Selected!, 9001).Status, () => Is.EqualTo(MapReviewWire.STATUS_FIXED));
            AddAssert("one resolved", () => reviews.Summarise(reviews.Selected!).Resolved, () => Is.EqualTo(1));
            AddAssert("revision moved", () => reviews.Revision, () => Is.GreaterThan(revision));
            AddAssert("told the player", () => notifications.Texts.Last(), () => Is.EqualTo(EditorReviewStrings.FlagFixed.ToString()));

            AddStep("open it again", () => reviews.Resolve(9001, MapReviewWire.STATUS_OPEN, null));
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);
            AddAssert("the flag reads open", () => flagIn(reviews.Selected!, 9001).Status, () => Is.EqualTo(MapReviewWire.STATUS_OPEN));
        }

        [Test]
        public void TestEachBlockerAndItsRemedy()
        {
            startSession();

            AddStep("leave unsaved changes", () => host.HasUnsavedChanges = true);
            assertBlocker(EditorReviewStrings.NeedsMapAsUploaded, ReviewPlacingRemedy.DiscardChanges);
            AddAssert("placing refused", () => !reviews.StartPlacing() && !reviews.Locked.Value);

            AddStep("drop the changes and place", () => reviews.DiscardChangesAndPlace());
            AddAssert("the editor reloaded once", () => host.Reloads, () => Is.EqualTo(1));
            AddAssert("not placing before the next editor", () => reviews.Mode.Value, () => Is.EqualTo(ReviewSessionMode.None));
            AddStep("the reloaded editor attaches", () => reviews.Attach(host));
            AddAssert("it comes up placing", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);
            AddStep("stop placing", () => reviews.StopPlacing());
            AddStep("another editor attaches", () => reviews.Attach(host));
            AddAssert("the request to place was used up", () => reviews.Mode.Value, () => Is.EqualTo(ReviewSessionMode.None));

            AddStep("leave unsaved changes again", () => host.HasUnsavedChanges = true);
            AddStep("drop the changes and place", () => reviews.DiscardChangesAndPlace());
            AddStep("the switch is cancelled", () => reviews.CancelPendingPlace());
            AddStep("a later editor attaches", () => reviews.Attach(host));
            AddAssert("it does not come up placing", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);

            AddStep("change the local copy", () => host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5);
            assertBlocker(EditorReviewStrings.OutOfDate, ReviewPlacingRemedy.UpdateMap);
            AddStep("update the map", () => reviews.UpdateMapAndExit());
            AddAssert("left the editor through its save prompt", () => host.Exits, () => Is.EqualTo(1));
            AddStep("match the upload again", () => host.Beatmap.MD5Hash = ReviewTestSetup.MD5);

            AddStep("upload a second difficulty", () => server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5)));
            refresh();
            assertBlocker(EditorReviewStrings.OutOfDate, ReviewPlacingRemedy.UpdateMap);
            AddStep("have it locally", () => host.Beatmap.BeatmapSet!.Beatmaps.Add(new BeatmapInfo
            {
                OnlineID = (int)ReviewTestSetup.OTHER_BEATMAP_ID,
                MD5Hash = ReviewTestSetup.OTHER_MD5.ToUpperInvariant(),
            }));
            AddAssert("nothing blocks placing", () => reviews.PlacingBlocker, () => Is.Null);

            AddStep("take this difficulty out of the map", () => server.List.Beatmaps.RemoveAll(b => b.Id == ReviewTestSetup.BEATMAP_ID));
            refresh();
            assertBlocker(EditorReviewStrings.DifficultyNotLive, ReviewPlacingRemedy.None);
            AddStep("put it back", () => server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap()));

            AddStep("rank the map", () => server.List.Reviewable = false);
            refresh();
            assertBlocker(EditorReviewStrings.NotReviewable, ReviewPlacingRemedy.None);
            AddStep("back to pending", () => server.List.Reviewable = true);
            refresh();
            AddAssert("nothing blocks placing", () => reviews.PlacingBlocker, () => Is.Null);

            AddStep("go offline", () => dummyApi.SetState(APIState.Offline));
            assertBlocker(EditorReviewStrings.SignInToReview, ReviewPlacingRemedy.None);
            AddStep("submit offline", () => reviews.Submit());
            AddStep("withdraw offline", () => reviews.Withdraw(9001));
            AddAssert("no write was sent", () => server.Requests.All(r => r is GetMapReviewsRequest));
            AddStep("come back", () => dummyApi.SetState(APIState.Online));
            AddUntilStep("nothing blocks placing", () => reviews.PlacingBlocker, () => Is.Null);

            AddStep("open a difficulty that was never uploaded", () => host.Beatmap.OnlineID = -1);
            assertBlocker(EditorReviewStrings.DifficultyNotUploaded, ReviewPlacingRemedy.None);
            AddStep("back to the uploaded one", () => host.Beatmap.OnlineID = (int)ReviewTestSetup.BEATMAP_ID);

            AddStep("hold the next listing", () => server.HoldListings = true);
            AddStep("refresh", () => reviews.Refresh());
            AddAssert("loading", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loading));
            assertBlocker(EditorReviewStrings.StillLoading, ReviewPlacingRemedy.None);
            AddStep("answer it", () =>
            {
                server.HoldListings = false;
                server.ReleaseHeld();
            });
            AddUntilStep("loaded", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));

            AddStep("an older server answers 404", () => server.Refuse = r => r is GetMapReviewsRequest ? ReviewTestSetup.Refusal(HttpStatusCode.NotFound, @"not found") : null);
            AddStep("refresh", () => reviews.Refresh());
            AddUntilStep("failed", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Failed));
            AddAssert("reviews unavailable", () => reviews.FailureMessage, () => Is.EqualTo(EditorReviewStrings.ReviewsUnavailable.ToString()));
            assertBlocker(EditorReviewStrings.ReviewsUnavailable, ReviewPlacingRemedy.None);

            AddStep("a set that was never uploaded", () =>
            {
                server.Refuse = null;
                host.Beatmap.BeatmapSet!.OnlineID = -1;
            });
            startSession();
            AddAssert("unavailable", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Unavailable));
            assertBlocker(EditorReviewStrings.SetNotUploaded, ReviewPlacingRemedy.None);
        }

        [Test]
        public void TestSubmitRemovesExactlyTheSentDrafts()
        {
            startSession();

            long first = 0, second = 0, third = 0;

            AddStep("place two flags", () =>
            {
                reviews.StartPlacing();
                first = reviews.AddDraft(ReviewTestSetup.CreateDraft());
                second = reviews.AddDraft(ReviewTestSetup.CreateDraft(MapReviewWire.SCOPE_SET));
            });
            AddAssert("negative distinct keys", () => first < 0 && second < 0 && first != second);
            AddAssert("stamped with the open difficulty", () =>
            {
                var word = reviews.VisibleFlags.Single(f => f.Key == first);
                var set = reviews.VisibleFlags.Single(f => f.Key == second);
                return word.BeatmapId == ReviewTestSetup.BEATMAP_ID && word.BeatmapMd5 == ReviewTestSetup.MD5
                                                                    && set.BeatmapId == null && set.BeatmapMd5 == null;
            });

            AddStep("hold writes and submit", () =>
            {
                server.HoldWrites = true;
                reviews.Submit();
            });
            AddAssert("busy", () => reviews.IsBusy.Value);
            AddStep("place a third while it is in flight", () => third = reviews.AddDraft(ReviewTestSetup.CreateDraft()));
            AddStep("answer", () => server.ReleaseHeld());
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);

            AddAssert("only the third is unsent", () => reviews.UnsentCount == 1 && reviews.VisibleFlags.Last().Key == third);
            AddAssert("the two were sent, without local ids", () =>
            {
                var body = JObject.Parse(server.RequestsOf<SubmitMapReviewRequest>().Single().Body);
                var flags = (JArray)body["flags"]!;
                return flags.Count == 2 && flags.All(f => f["local_id"] == null) && body["version_no"]!.Value<int>() == ReviewTestSetup.ROUND;
            });
            AddAssert("the own review is selected", () => reviews.Selected?.UserId, () => Is.EqualTo(DummyAPIAccess.DUMMY_USER_ID));
            AddAssert("listed first", () => reviews.List!.Reviews[0], () => Is.SameAs(reviews.Selected));
            AddAssert("submitted then unsent flags shown", () => reviews.VisibleFlags.Select(f => f.IsDraft), () => Is.EqualTo(new[] { false, false, true }));
            AddAssert("told the player", () => notifications.Texts.Last(), () => Is.EqualTo(EditorReviewStrings.ReviewSent.ToString()));
        }

        [Test]
        public void TestEditingADraftWhileSubmittingKeepsTheEdit()
        {
            startSession();

            long first = 0, second = 0;

            AddStep("place two flags", () =>
            {
                reviews.StartPlacing();
                first = reviews.AddDraft(ReviewTestSetup.CreateDraft());
                second = reviews.AddDraft(ReviewTestSetup.CreateDraft());
            });
            AddStep("hold writes and submit", () =>
            {
                server.HoldWrites = true;
                reviews.Submit();
            });
            AddStep("change the first while it is in flight", () =>
            {
                var edited = ReviewTestSetup.CreateDraft();
                edited.Kind = MapReviewWire.KIND_LATE;
                reviews.UpdateDraft(first, edited);
            });
            AddStep("answer", () => server.ReleaseHeld());
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);

            AddAssert("both were sent as they stood", () =>
            {
                var flags = (JArray)JObject.Parse(server.RequestsOf<SubmitMapReviewRequest>().Single().Body)["flags"]!;
                return flags.Count == 2 && flags.All(f => f["kind"]!.Value<string>() == MapReviewWire.KIND_EARLY);
            });
            AddAssert("the changed flag is still unsent, as changed", () =>
            {
                var draft = reviews.VisibleFlags.Single(f => f.IsDraft);
                return reviews.UnsentCount == 1 && draft.Key == first && draft.Kind == MapReviewWire.KIND_LATE;
            });
            AddAssert("the unchanged one is gone", () => reviews.VisibleFlags.All(f => f.Key != second));
        }

        [Test]
        public void TestPlacingShowsOnlyThisDifficultysFlags()
        {
            EditorStandIn other = null!;

            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
                other = new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5);
            });
            startSession();

            long word = 0, set = 0, setting = 0, later = 0;

            AddStep("place a word flag, a set-wide one and one on a setting", () =>
            {
                reviews.StartPlacing();
                word = reviews.AddDraft(ReviewTestSetup.CreateDraft());
                set = reviews.AddDraft(ReviewTestSetup.CreateDraft(MapReviewWire.SCOPE_SET));
                setting = reviews.AddDraft(ReviewTestSetup.CreateDraft(MapReviewWire.SCOPE_SETTING));
            });
            AddAssert("the setting flag names no difficulty", () =>
            {
                var flag = reviews.VisibleFlags.Single(f => f.Key == setting);
                return flag.BeatmapId == null && flag.BeatmapMd5 == null;
            });
            AddStep("submit", () => reviews.Submit());
            AddUntilStep("submitted", () => reviews.Selected?.Flags.Count == 3 && !reviews.IsBusy.Value);
            AddAssert("sent with its field and no difficulty", () =>
            {
                var sent = (JObject)JObject.Parse(server.RequestsOf<SubmitMapReviewRequest>().Single().Body)["flags"]![2]!;
                return (string?)sent["setting_key"] == @"setup/Resources/Background" && sent["beatmap_id"] == null && sent["beatmap_md5"] == null;
            });
            AddStep("place another word flag", () => later = reviews.AddDraft(ReviewTestSetup.CreateDraft()));
            AddAssert("all four shown here", () => reviews.VisibleFlags.Count, () => Is.EqualTo(4));

            AddStep("switch to the other difficulty", () => reviews.Attach(other));
            AddAssert("still placing", () => reviews.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Placing));
            AddAssert("only the flags naming no difficulty shown", () => reviews.VisibleFlags.Select(f => f.Scope),
                () => Is.EqualTo(new[] { MapReviewWire.SCOPE_SET, MapReviewWire.SCOPE_SETTING }));
            AddAssert("the unsent one is kept", () => reviews.UnsentCount, () => Is.EqualTo(1));

            AddStep("switch back", () => reviews.Attach(host));
            AddAssert("all four shown again", () => reviews.VisibleFlags.Count, () => Is.EqualTo(4));
            AddAssert("the unsent one last", () => reviews.VisibleFlags.Last().Key, () => Is.EqualTo(later));
        }

        [Test]
        public void TestAnsweredFlagsAreHiddenUnlessAskedFor()
        {
            AddStep("serve a review with one flag fixed and one won't fix", () =>
            {
                server.List = ReviewTestSetup.OwnerList();
                server.List.Reviews[0].Flags.Add(ReviewTestSetup.CreateFlag(9005, status: MapReviewWire.STATUS_FIXED));
                server.List.Reviews[0].Flags.Add(ReviewTestSetup.CreateFlag(9006, scope: MapReviewWire.SCOPE_SET, status: MapReviewWire.STATUS_WONT_FIX));
            });
            startSession();

            AddStep("pick the review", () => reviews.Select(501));
            AddAssert("hidden by default", () => !reviews.ShowAnswered.Value);
            AddAssert("only the open flags shown", () => reviews.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9001, 9003 }));
            AddAssert("the counts still include them", () => reviews.Summarise(reviews.Selected!), () => Is.EqualTo(new ReviewSummary(5, 4, 2, 0)));

            int revision = 0;
            AddStep("show answered flags", () =>
            {
                revision = reviews.Revision;
                reviews.ShowAnswered.Value = true;
            });
            AddAssert("revision moved", () => reviews.Revision, () => Is.GreaterThan(revision));
            AddAssert("every flag on this difficulty shown", () => reviews.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9001, 9003, 9005, 9006 }));

            AddStep("hide them again", () => reviews.ShowAnswered.Value = false);
            AddAssert("only the open flags again", () => reviews.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9001, 9003 }));
        }

        [Test]
        public void TestDifficultySwitchDuringARefreshKeepsPlacing()
        {
            startSession();
            placeDrafts(1);

            AddStep("hold the next listing", () => server.HoldListings = true);
            AddStep("refresh", () => reviews.Refresh());
            AddAssert("loading", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loading));

            int posted = 0;
            AddStep("another editor attaches", () =>
            {
                posted = notifications.Posted.Count;
                reviews.Attach(host);
            });
            AddAssert("still placing", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);
            AddAssert("no error", () => notifications.Posted.Count, () => Is.EqualTo(posted));
            AddStep("the listing answers", () => server.ReleaseHeld());
            AddUntilStep("loaded", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));

            AddStep("stop placing and leave unsaved changes", () =>
            {
                reviews.StopPlacing();
                host.HasUnsavedChanges = true;
            });
            AddStep("drop the changes and place", () => reviews.DiscardChangesAndPlace());
            AddStep("a refresh starts before the reload lands", () => reviews.Refresh());
            AddAssert("loading", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loading));
            AddStep("the reloaded editor attaches", () => reviews.Attach(host));
            AddAssert("it comes up placing", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);

            AddStep("the map is ranked meanwhile, and the listing answers", () =>
            {
                server.List.Reviewable = false;
                server.HoldListings = false;
                server.ReleaseHeld();
            });
            AddUntilStep("placing ends once the answer lands", () => !reviews.Locked.Value);
            AddAssert("said why", () => notifications.Posted.Last() is SimpleErrorNotification error && error.Text.ToString() == EditorReviewStrings.NotReviewable.ToString());
        }

        [Test]
        public void TestSecondSubmitWhileBusySendsNothing()
        {
            startSession();
            placeDrafts(1);

            AddStep("hold writes and submit twice", () =>
            {
                server.HoldWrites = true;
                reviews.Submit();
                reviews.Submit();
            });
            AddAssert("one submission sent", () => server.RequestsOf<SubmitMapReviewRequest>().Count(), () => Is.EqualTo(1));
            AddStep("withdraw while busy", () => reviews.Withdraw(9001));
            AddAssert("no withdrawal sent", () => !server.RequestsOf<WithdrawMapReviewFlagRequest>().Any());
            AddStep("answer", () => server.ReleaseHeld());
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);
            AddAssert("nothing unsent", () => reviews.UnsentCount, () => Is.Zero);
        }

        [Test]
        public void TestFailedSubmitKeepsDrafts()
        {
            const string refusal = @"This review has reached its flag limit.";

            startSession();
            placeDrafts(2);

            AddStep("the server refuses", () => server.Refuse = r => r is SubmitMapReviewRequest ? ReviewTestSetup.Refusal(HttpStatusCode.UnprocessableEntity, refusal) : null);
            AddStep("submit", () => reviews.Submit());
            AddUntilStep("write finished", () => server.RequestsOf<SubmitMapReviewRequest>().Any() && !reviews.IsBusy.Value);
            AddAssert("both still unsent", () => reviews.UnsentCount, () => Is.EqualTo(2));
            AddAssert("still placing", () => reviews.Locked.Value);
            AddAssert("the server's words shown as an error", () => notifications.Posted.Last() is SimpleErrorNotification error && error.Text.ToString() == refusal);
        }

        [Test]
        public void TestWithdrawReplacesTheReview()
        {
            startSession();
            placeDrafts(2);

            AddStep("submit", () => reviews.Submit());
            AddUntilStep("submitted", () => reviews.Selected?.Flags.Count == 2 && !reviews.IsBusy.Value);

            APIMapReview before = null!;
            AddStep("withdraw the first", () =>
            {
                before = reviews.Selected!;
                reviews.Withdraw(before.Flags[0].Id);
            });
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);
            AddAssert("a new review object", () => reviews.Selected, () => Is.Not.SameAs(before));
            AddAssert("one flag left", () => reviews.Selected!.Flags.Single().Id, () => Is.EqualTo(before.Flags[1].Id));
            AddAssert("the listing holds it", () => reviews.List!.Reviews.Single(r => r.Id == before.Id), () => Is.SameAs(reviews.Selected));
        }

        [Test]
        public void TestDraftsArePerUserAndDroppedOnANewRound()
        {
            string ownFile = ReviewDraftStore.PathFor(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID);
            string otherFile = ReviewDraftStore.PathFor(other_user_id, ReviewTestSetup.SET_ID);

            startSession();
            placeDrafts(1);

            AddAssert("kept on disk for this player", () => storage!.Exists(ownFile));

            AddStep("sign in as someone else", () => dummyApi.LocalUser.Value = new APIUser { Id = other_user_id, Username = @"someone else" });
            AddUntilStep("their listing loaded", () => reviews.FetchState.Value == ReviewFetchState.Loaded && server.Requests.Count(r => r is GetMapReviewsRequest) == 2);
            AddAssert("none of the first player's flags", () => reviews.UnsentCount, () => Is.Zero);
            AddAssert("the first player's file kept", () => storage!.Exists(ownFile));
            AddAssert("nothing written for the second", () => !storage!.Exists(otherFile));

            AddStep("sign back in", () => dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" });
            AddUntilStep("the flag is back", () => reviews.FetchState.Value == ReviewFetchState.Loaded && reviews.UnsentCount == 1);

            AddStep("a new version is uploaded", () => server.List.VersionNo = ReviewTestSetup.ROUND + 1);
            refresh();
            AddAssert("the flag is dropped", () => reviews.UnsentCount, () => Is.Zero);
            AddAssert("and counted once", () => reviews.DiscardedDraftCount == 1 && reviews.DiscardedDraftCount == 0);
            AddAssert("the file is gone", () => !storage!.Exists(ownFile));
        }

        [Test]
        public void TestChangingPlayerWhilePlacingUnlocksAndSendsNothing()
        {
            startSession();
            placeDrafts(1);

            AddStep("sign in as someone else", () => dummyApi.LocalUser.Value = new APIUser { Id = other_user_id, Username = @"someone else" });
            AddUntilStep("unlocked", () => !reviews.Locked.Value);
            AddAssert("not placing or viewing", () => reviews.Mode.Value == ReviewSessionMode.None && reviews.Selected == null);
            AddAssert("nothing unsent in memory", () => reviews.UnsentCount, () => Is.Zero);
            AddStep("try to submit", () => reviews.Submit());
            AddAssert("no submission sent", () => !server.RequestsOf<SubmitMapReviewRequest>().Any());
        }

        [Test]
        public void TestAnswerForTheFormerPlayerOnlyForgetsWhatWasStored()
        {
            startSession();
            placeDrafts(1);

            AddStep("hold writes and submit", () =>
            {
                server.HoldWrites = true;
                reviews.Submit();
            });
            AddStep("sign in as someone else", () => dummyApi.LocalUser.Value = new APIUser { Id = other_user_id, Username = @"someone else" });
            AddUntilStep("their listing loaded", () => reviews.FetchState.Value == ReviewFetchState.Loaded && server.Requests.Count(r => r is GetMapReviewsRequest) == 2);
            AddAssert("not busy", () => !reviews.IsBusy.Value);

            int revision = 0;
            AddStep("the first player's submission answers", () =>
            {
                revision = reviews.Revision;
                server.ReleaseHeld();
            });
            AddAssert("nothing changed", () => reviews.Revision, () => Is.EqualTo(revision));
            AddAssert("not told it was sent", () => notifications.Texts, () => Does.Not.Contain(EditorReviewStrings.ReviewSent.ToString()));
            AddAssert("no review of theirs listed", () => reviews.List!.Reviews.All(r => r.UserId != DummyAPIAccess.DUMMY_USER_ID));

            // The server stored it, so sending it again would only make a second copy.
            AddAssert("the stored flag is no longer kept as unsent", () => !storage!.Exists(ReviewDraftStore.PathFor(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID)));

            AddStep("sign back in", () => dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" });
            AddUntilStep("their review is listed with it", () => reviews.FetchState.Value == ReviewFetchState.Loaded
                                                                 && reviews.List!.Reviews.Single(r => r.UserId == DummyAPIAccess.DUMMY_USER_ID).Flags.Count == 1);
            AddAssert("and nothing is unsent", () => reviews.UnsentCount, () => Is.Zero);
        }

        [Test]
        public void TestLeavingWhileSubmittingForgetsOnlyWhatWasStored()
        {
            string ownFile = ReviewDraftStore.PathFor(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID);

            startSession();
            placeDrafts(2);

            AddStep("hold writes and submit", () =>
            {
                server.HoldWrites = true;
                reviews.Submit();
            });
            AddStep("leave the editor", () => session!.Dispose());
            AddStep("the submission answers", () => server.ReleaseHeld());
            AddUntilStep("what it stored is no longer kept as unsent", () => !storage!.Exists(ownFile));

            startSession();
            AddAssert("nothing unsent on the next visit", () => reviews.UnsentCount, () => Is.Zero);
            AddAssert("the review holds both", () => reviews.List!.Reviews.Single(r => r.UserId == DummyAPIAccess.DUMMY_USER_ID).Flags.Count, () => Is.EqualTo(2));

            placeDrafts(1);
            AddStep("submit again, to be refused, and leave", () =>
            {
                server.Refuse = r => r is SubmitMapReviewRequest ? ReviewTestSetup.Refusal(HttpStatusCode.UnprocessableEntity, @"refused") : null;
                reviews.Submit();
                session!.Dispose();
            });
            AddStep("the refusal answers", () => server.ReleaseHeld());
            startSession();
            AddAssert("the refused flag is still unsent", () => reviews.UnsentCount, () => Is.EqualTo(1));
        }

        [Test]
        public void TestTheReviewFlagLimitIsKept()
        {
            const int sent = EditorReviewSession.MAX_LIVE_FLAGS_PER_REVIEW - 2;

            AddStep("serve their review with room for two more flags", () => server.List.Reviews.Insert(0, ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID,
                Enumerable.Range(0, sent).Select(i => ReviewTestSetup.CreateFlag(30000 + i)).ToArray())));
            startSession();

            long third = 0;

            AddStep("place three flags", () =>
            {
                reviews.StartPlacing();
                reviews.AddDraft(ReviewTestSetup.CreateDraft());
                reviews.AddDraft(ReviewTestSetup.CreateDraft());
                third = reviews.AddDraft(ReviewTestSetup.CreateDraft());
            });
            AddAssert("the third is refused", () => third == 0 && reviews.UnsentCount == 2 && reviews.DraftRoom == 0);

            AddStep("their review gains a flag elsewhere", () => server.List.Reviews[0].Flags.Add(ReviewTestSetup.CreateFlag(40000)));
            refresh();
            AddStep("submit", () => reviews.Submit());
            AddUntilStep("write finished", () => server.RequestsOf<SubmitMapReviewRequest>().Any() && !reviews.IsBusy.Value);
            AddAssert("only what fits was sent", () => ((JArray)JObject.Parse(server.RequestsOf<SubmitMapReviewRequest>().Single().Body)["flags"]!).Count, () => Is.EqualTo(1));
            AddAssert("the other is still unsent", () => reviews.UnsentCount, () => Is.EqualTo(1));

            AddStep("submit again", () => reviews.Submit());
            AddAssert("nothing more is sent", () => server.RequestsOf<SubmitMapReviewRequest>().Count(), () => Is.EqualTo(1));
            AddAssert("said why", () => notifications.Posted.Last() is SimpleErrorNotification error
                                        && error.Text.ToString() == EditorReviewStrings.ReviewFullSent(EditorReviewSession.MAX_LIVE_FLAGS_PER_REVIEW).ToString());
        }

        [Test]
        public void TestAWriteToSomethingGoneSaysSoAndReadsAgain()
        {
            AddStep("serve the listing as the owner gets it", () => server.List = ReviewTestSetup.OwnerList());
            startSession();

            AddStep("pick the first review", () => reviews.Select(501));
            AddStep("a moderator deletes it", () => server.List.Reviews.RemoveAll(r => r.Id == 501));

            int listings = 0;
            AddStep("mark a flag of it fixed", () =>
            {
                listings = server.RequestsOf<GetMapReviewsRequest>().Count();
                reviews.Resolve(9001, MapReviewWire.STATUS_FIXED, null);
            });
            AddUntilStep("read again", () => server.RequestsOf<GetMapReviewsRequest>().Count() > listings && reviews.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("said so in the player's words", () => notifications.Posted.OfType<SimpleErrorNotification>().Last().Text.ToString(),
                () => Is.EqualTo(EditorReviewStrings.NoLongerExists.ToString()));
            AddAssert("the deleted review is no longer shown", () => reviews.Selected == null && reviews.Mode.Value == ReviewSessionMode.None);
        }

        [Test]
        public void TestASubmitAfterTheReviewWasDeletedElsewhereShowsTheNewOne()
        {
            startSession();
            placeDrafts(1);

            AddStep("submit", () => reviews.Submit());
            AddUntilStep("submitted", () => reviews.Selected?.Flags.Count == 1 && !reviews.IsBusy.Value);

            long deleted = 0;
            AddStep("a moderator deletes it", () =>
            {
                deleted = reviews.Selected!.Id;
                server.List.Reviews.RemoveAll(r => r.Id == deleted);
            });
            AddStep("place another flag and submit", () =>
            {
                reviews.AddDraft(ReviewTestSetup.CreateDraft());
                reviews.Submit();
            });
            AddUntilStep("write finished", () => server.RequestsOf<SubmitMapReviewRequest>().Count() == 2 && !reviews.IsBusy.Value);
            AddAssert("the new review is shown", () => reviews.Selected!.Id, () => Is.Not.EqualTo(deleted));
            AddAssert("with the flag just sent", () => reviews.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(reviews.Selected!.Flags.Select(f => f.Id)));
            AddAssert("and the deleted one is no longer listed", () => reviews.List!.Reviews.All(r => r.Id != deleted));
        }

        [Test]
        public void TestAListingWithNoEditorAttachedKeepsPlacing()
        {
            startSession();
            placeDrafts(1);

            int posted = 0;
            AddStep("hold the next listing", () => server.HoldListings = true);
            AddStep("refresh, and the editor goes for a difficulty switch", () =>
            {
                posted = notifications.Posted.Count;
                reviews.Refresh();
                reviews.Detach(host);
            });
            AddStep("the listing answers", () =>
            {
                server.HoldListings = false;
                server.ReleaseHeld();
            });
            AddUntilStep("loaded", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddAssert("still placing", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);
            AddAssert("no error", () => notifications.Posted.Count, () => Is.EqualTo(posted));
            AddStep("the next editor attaches", () => reviews.Attach(host));
            AddAssert("placing carries on", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);
        }

        [Test]
        public void TestAnUnreadableDraftFileIsSetAside()
        {
            string ownFile = ReviewDraftStore.PathFor(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID);

            AddStep("leave a file that does not read", () =>
            {
                var directory = storage!.GetStorageForDirectory($@"{ReviewDraftStore.DIRECTORY}/{DummyAPIAccess.DUMMY_USER_ID}");

                using (var stream = directory.CreateFileSafely($@"{ReviewTestSetup.SET_ID}.json"))
                using (var writer = new StreamWriter(stream))
                    writer.Write(@"{ ""flags"": [ {");
            });
            startSession();
            AddAssert("no flags read", () => reviews.UnsentCount, () => Is.Zero);
            AddAssert("the file is set aside, not deleted", () => !storage!.Exists(ownFile) && storage.Exists(ownFile + @".unreadable"));
        }

        private void startSession()
        {
            AddStep("start a session", () =>
            {
                session?.Dispose();
                session = new EditorReviewSession(dummyApi, storage!, notifications, null, new Bindable<bool>(), null);
                session.Attach(host);
            });
            AddUntilStep("listing read", () => reviews.FetchState.Value != ReviewFetchState.Loading);
        }

        private void refresh()
        {
            int listings = 0;

            AddStep("refresh", () =>
            {
                listings = server.RequestsOf<GetMapReviewsRequest>().Count();
                reviews.Refresh();
            });
            AddUntilStep("listing read", () => server.RequestsOf<GetMapReviewsRequest>().Count() > listings && reviews.FetchState.Value == ReviewFetchState.Loaded);
        }

        private void placeDrafts(int count)
        {
            AddStep($"place {count} flags", () =>
            {
                Assert.That(reviews.StartPlacing(), Is.True);

                for (int i = 0; i < count; i++)
                    reviews.AddDraft(ReviewTestSetup.CreateDraft());
            });
        }

        private void assertBlocker(osu.Framework.Localisation.LocalisableString reason, ReviewPlacingRemedy remedy)
        {
            AddAssert($"blocked: {reason}", () => reviews.PlacingBlocker, () => Is.EqualTo(reason.ToString()));
            AddAssert($"remedy {remedy}", () => reviews.PlacingRemedy, () => Is.EqualTo(remedy));
        }

        private static APIMapReviewFlag flagIn(APIMapReview review, long id) => review.Flags.Single(f => f.Id == id);

        protected override void Dispose(bool isDisposing)
        {
            session?.Dispose();
            storage?.Dispose();
            base.Dispose(isDisposing);
        }

        /// <summary>
        /// Stands in for the editor: one stamped difficulty, an unsaved-changes switch, and counts of the reloads
        /// and exits the session asked for.
        /// </summary>
        private class EditorStandIn : IEditorReviewHost
        {
            public readonly BeatmapInfo Beatmap = new BeatmapInfo();

            public int Reloads { get; private set; }

            public int Exits { get; private set; }

            public EditorStandIn()
            {
                ReviewTestSetup.Stamp(Beatmap);
            }

            /// <summary>
            /// Another difficulty of <paramref name="set"/>, as a difficulty switch opens it.
            /// </summary>
            public EditorStandIn(BeatmapSetInfo set, long beatmapId, string md5)
            {
                Beatmap.BeatmapSet = set;
                ReviewTestSetup.Stamp(Beatmap, set.OnlineID, beatmapId, md5);
            }

            public BeatmapInfo ReviewBeatmap => Beatmap;

            public BeatmapSetInfo ReviewBeatmapSet => Beatmap.BeatmapSet!;

            public bool HasUnsavedChanges { get; set; }

            public void DiscardAndReload(Action onConfirmed)
            {
                Reloads++;
                HasUnsavedChanges = false;
                onConfirmed();
            }

            public void PromptToSaveThenExit(Action onExited)
            {
                Exits++;
                onExited();
            }
        }
    }
}
