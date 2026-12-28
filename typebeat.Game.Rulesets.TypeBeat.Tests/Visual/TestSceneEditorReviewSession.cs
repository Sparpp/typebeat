// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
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
        private FakeCopySource copies = null!;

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

        /// <summary>
        /// A review asked for by id (a notification about it was clicked) shows once the listing has it: the one the first editor
        /// reads when there is none yet, and a fresh one when an editor is already open, where the review may be newer than
        /// the listing in hand.
        /// </summary>
        [Test]
        public void TestAReviewAskedForShowsOnceTheListingHasIt()
        {
            AddStep("serve the listing as the owner gets it", () => server.List = ReviewTestSetup.OwnerList());
            AddStep("a session asked for the first review, before any editor", () =>
            {
                session?.Dispose();
                session = new EditorReviewSession(dummyApi, storage!, notifications, null, null);
                session.ShowReview(501);
            });
            AddAssert("nothing read yet", () => server.RequestsOf<GetMapReviewsRequest>(), () => Is.Empty);

            AddStep("the editor attaches", () => reviews.Attach(host));
            AddUntilStep("the review is showing", () => reviews.Mode.Value == ReviewSessionMode.Viewing && reviews.Selected?.Id == 501);
            AddAssert("the editor went to its first flag here", () => host.Shown.Single(), () => Is.EqualTo(reviews.VisibleFlags.Min(f => f.AnchorMs)).And.Not.Null);

            AddStep("another review comes in", () => server.List.Reviews.Add(ReviewTestSetup.CreateReview(777, ReviewTestSetup.OTHER_REVIEWER_ID,
                ReviewTestSetup.CreateFlag(9777, status: MapReviewWire.STATUS_FIXED))));
            AddStep("ask for it", () => reviews.ShowReview(777));
            AddUntilStep("it is showing", () => reviews.Selected?.Id, () => Is.EqualTo(777));
            AddAssert("with no open flag to go to", () => host.Shown.Last(), () => Is.Null);

            AddStep("ask for one that is gone", () => reviews.ShowReview(778));
            AddUntilStep("read again", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddAssert("the last one still shows", () => reviews.Selected?.Id, () => Is.EqualTo(777));
            refresh();
            AddAssert("the editor was taken nowhere", () => host.Shown, () => Has.Count.EqualTo(2));

            AddStep("ask for one that is gone, with its answered flags", () => reviews.ShowReview(778, withAnswered: true));
            AddUntilStep("read again", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddAssert("answered flags still hidden", () => !reviews.ShowAnswered.Value);

            AddStep("ask for the answered one with them", () => reviews.ShowReview(777, withAnswered: true));
            AddUntilStep("its fixed flag is on show", () => reviews.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9777 }));
            AddAssert("the editor went to it", () => host.Shown.Last(), () => Is.EqualTo(reviews.VisibleFlags.Single().AnchorMs).And.Not.Null);
        }

        [Test]
        public void TestAReviewAskedForSwitchesToTheDifficultyItsFlagsAreOn()
        {
            const long gone_id = 7199;

            BeatmapInfo other = null!;

            AddStep("a set of two difficulties", () => other = new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5).Beatmap);
            AddStep("serve three reviews", () =>
            {
                server.List = ReviewTestSetup.OwnerList();
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(601, ReviewTestSetup.OTHER_REVIEWER_ID, flagAt(9601, ReviewTestSetup.OTHER_BEATMAP_ID, 1700), flagAt(9602, ReviewTestSetup.OTHER_BEATMAP_ID, 400),
                    ReviewTestSetup.CreateFlag(9603, scope: MapReviewWire.SCOPE_SET)));
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(602, ReviewTestSetup.OTHER_REVIEWER_ID, flagAt(9604, gone_id, 300)));
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(603, ReviewTestSetup.OTHER_REVIEWER_ID, flagAt(9605, ReviewTestSetup.OTHER_BEATMAP_ID, 500, MapReviewWire.STATUS_FIXED)));
            });
            startSession();

            ask(601);
            AddAssert("the editor went to the first of its flags, on the other difficulty", () => host.SwitchesToFlags, () => Is.EqualTo(new[] { (other, (double?)400) }));

            ask(501);
            AddAssert("one with a flag here shows it here", () => (host.SwitchesToFlags.Count, host.Shown.Last() != null), () => Is.EqualTo((1, true)));

            ask(602);
            AddAssert("nowhere to go for one on a difficulty that is not in the library", () => (host.SwitchesToFlags.Count, host.Shown.Last()), () => Is.EqualTo((1, (double?)null)));

            ask(603);
            AddAssert("nor for answered flags, which are hidden", () => (host.SwitchesToFlags.Count, host.Shown.Last()), () => Is.EqualTo((1, (double?)null)));
            ask(603, withAnswered: true);
            AddAssert("unless asked for with them", () => host.SwitchesToFlags.Last(), () => Is.EqualTo((other, (double?)500)));

            static APIMapReviewFlag flagAt(long id, long beatmapId, double time, string status = MapReviewWire.STATUS_OPEN)
            {
                var flag = ReviewTestSetup.CreateFlag(id, beatmapId: beatmapId, status: status);
                flag.AnchorMs = time;
                return flag;
            }

            void ask(long review, bool withAnswered = false)
            {
                AddStep($"ask for {review}", () => reviews.ShowReview(review, withAnswered));
                AddUntilStep("it is showing", () => reviews.Selected?.Id == review && reviews.FetchState.Value == ReviewFetchState.Loaded);
            }
        }

        [Test]
        public void TestEachBlockerAndHowTheCopyCompares()
        {
            startSession();

            AddAssert("the copy is the upload", () => reviews.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Same));

            AddStep("leave unsaved changes", () => host.HasUnsavedChanges = true);
            AddAssert("they are no blocker", () => reviews.PlacingBlocker, () => Is.Null);
            AddAssert("the copy has unsaved changes", () => reviews.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.UnsavedChanges));
            AddAssert("placing right here refused", () => !reviews.StartPlacing() && !reviews.Locked.Value);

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
            AddAssert("a saved change is no blocker", () => reviews.PlacingBlocker, () => Is.Null);
            AddAssert("the copy is changed", () => reviews.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Changed));
            AddAssert("placing right here refused", () => !reviews.StartPlacing());
            AddStep("update my copy", () => reviews.UpdateMapAndExit());
            AddAssert("left the editor through its save prompt", () => host.Exits, () => Is.EqualTo(1));
            AddStep("discard the changes", () => reviews.DiscardLocalChanges());
            AddAssert("left the editor without asking", () => host.ExitsWithoutSaving, () => Is.EqualTo(1));
            AddStep("match the upload again", () => host.Beatmap.MD5Hash = ReviewTestSetup.MD5);

            AddStep("upload a second difficulty", () => server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5)));
            refresh();
            AddAssert("missing it makes the copy outdated", () => reviews.LocalCopyResult, () => Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated)));
            AddAssert("placing right here refused", () => !reviews.StartPlacing());
            AddStep("have it locally", () => host.Beatmap.BeatmapSet!.Beatmaps.Add(new BeatmapInfo
            {
                OnlineID = (int)ReviewTestSetup.OTHER_BEATMAP_ID,
                MD5Hash = ReviewTestSetup.OTHER_MD5.ToUpperInvariant(),
            }));
            AddAssert("the same again", () => reviews.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Same));
            AddAssert("nothing blocks placing", () => reviews.PlacingBlocker, () => Is.Null);

            AddStep("take this difficulty out of the map", () => server.List.Beatmaps.RemoveAll(b => b.Id == ReviewTestSetup.BEATMAP_ID));
            refresh();
            AddAssert("no blocker", () => reviews.PlacingBlocker, () => Is.Null);
            AddAssert("but no placing on it", () => !reviews.StartPlacing());
            AddStep("put it back", () => server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap()));

            AddStep("rank the map", () => server.List.Reviewable = false);
            refresh();
            assertBlocker(EditorReviewStrings.NotReviewable);
            AddStep("back to pending", () => server.List.Reviewable = true);
            refresh();
            AddAssert("nothing blocks placing", () => reviews.PlacingBlocker, () => Is.Null);

            AddStep("place a flag", () =>
            {
                reviews.StartPlacing();
                reviews.AddDraft(ReviewTestSetup.CreateDraft());
                reviews.StopPlacing();
            });
            AddStep("go offline", () => dummyApi.SetState(APIState.Offline));
            assertBlocker(EditorReviewStrings.SignInToReview);
            AddStep("submit offline", () => reviews.Submit());
            AddStep("withdraw offline", () => reviews.Withdraw(9001));
            AddAssert("no write was sent", () => server.Requests.All(r => r is GetMapReviewsRequest));
            AddStep("come back", () => dummyApi.SetState(APIState.Online));
            AddUntilStep("nothing blocks placing", () => reviews.PlacingBlocker, () => Is.Null);

            AddStep("open a difficulty that was never uploaded", () => host.Beatmap.OnlineID = -1);
            AddAssert("no placing on it", () => !reviews.StartPlacing());
            AddStep("back to the uploaded one", () => host.Beatmap.OnlineID = (int)ReviewTestSetup.BEATMAP_ID);

            AddStep("hold the next listing", () => server.HoldListings = true);
            AddStep("refresh", () => reviews.Refresh());
            AddAssert("loading", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loading));
            assertBlocker(EditorReviewStrings.StillLoading);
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
            assertBlocker(EditorReviewStrings.ReviewsUnavailable);

            AddStep("a set that was never uploaded", () =>
            {
                server.Refuse = null;
                host.Beatmap.BeatmapSet!.OnlineID = -1;
            });
            startSession();
            AddAssert("unavailable", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Unavailable));
            assertBlocker(EditorReviewStrings.SetNotUploaded);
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
        public void TestEachDifficultyUndoesOnlyItsOwnFlags()
        {
            EditorStandIn other = null!;
            long here = 0, there = 0;

            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
                other = new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5);
            });
            startSession();

            AddStep("place a flag here", () =>
            {
                reviews.StartPlacing();
                here = reviews.AddDraft(ReviewTestSetup.CreateDraft());
            });
            AddStep("switch to the other difficulty", () => reviews.Attach(other));
            AddAssert("nothing to undo there yet", () => !reviews.CanUndoDrafts.Value && !reviews.CanRedoDrafts.Value);
            AddStep("place a flag there", () => there = reviews.AddDraft(ReviewTestSetup.CreateDraft()));

            AddAssert("undo takes back the flag there", () => reviews.UndoDraftChange() && reviews.UnsentCount == 1);
            AddAssert("and nothing more", () => !reviews.UndoDraftChange() && !reviews.CanUndoDrafts.Value && reviews.CanRedoDrafts.Value);
            AddAssert("the flag here is kept", () => reviews.UnsentCount, () => Is.EqualTo(1));

            AddStep("switch back", () => reviews.Attach(host));
            AddAssert("its own history is as it was left", () => reviews.CanUndoDrafts.Value && !reviews.CanRedoDrafts.Value);
            AddAssert("undo takes back the flag here", () => reviews.UndoDraftChange() && reviews.UnsentCount == 0);
            AddAssert("redo puts it back", () => reviews.RedoDraftChange() && reviews.VisibleFlags.Single(f => f.IsDraft).Key == here);

            AddStep("switch to the other difficulty", () => reviews.Attach(other));
            AddAssert("redo puts the flag there back", () => reviews.RedoDraftChange() && reviews.VisibleFlags.Single(f => f.IsDraft).Key == there);
            AddAssert("both kept", () => reviews.UnsentCount, () => Is.EqualTo(2));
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
        public void TestDifficultySwitchAfterAFailedListingKeepsPlacing()
        {
            EditorStandIn other = null!;

            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
                other = new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5);
            });
            startSession();
            placeDrafts(1);

            // One failed request is not a lost connection yet: nothing reads the listing again by itself.
            AddStep("a listing fails", () =>
            {
                server.Refuse = r => r is GetMapReviewsRequest ? new WebException(@"timed out", WebExceptionStatus.Timeout) : null;
                reviews.Refresh();
            });
            AddUntilStep("failed", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Failed));

            int posted = 0;
            AddStep("switch difficulty", () =>
            {
                posted = notifications.Posted.Count;
                server.Refuse = null;
                reviews.Detach(host);
                reviews.Attach(other);
            });
            AddUntilStep("read again", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddAssert("still placing, locked", () => reviews.Mode.Value == ReviewSessionMode.Placing && reviews.Locked.Value && reviews.UnsentCount == 1);
            AddAssert("no error", () => notifications.Posted.Count, () => Is.EqualTo(posted));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestDifficultySwitchWhileReconnectingKeepsPlacing(bool onReviewCopy)
        {
            EditorStandIn current = null!;
            EditorStandIn other = null!;

            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
                other = new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5);
            });
            startSession();

            if (onReviewCopy)
            {
                enterCopy(c => current = c, withUnsavedEdits: false);
                AddStep("take the copy's other difficulty", () => other = new EditorStandIn(copies.Copy!.ForOnlineId(ReviewTestSetup.OTHER_BEATMAP_ID)!.BeatmapInfo));
            }
            else
            {
                placeDrafts(1);
                AddStep("note the editor", () => current = host);
            }

            foreach (var state in new[] { APIState.Failing, APIState.Connecting })
            {
                int posted = 0;

                AddStep($"the connection is {state}", () =>
                {
                    dummyApi.SetState(state);
                    posted = notifications.Posted.Count;
                });
                AddStep("switch difficulty", () =>
                {
                    reviews.Detach(current);
                    reviews.Attach(other);
                    (current, other) = (other, current);
                });
                AddAssert("still placing, locked", () => reviews.Mode.Value == ReviewSessionMode.Placing && reviews.Locked.Value && !reviews.ReturningToOwnCopy);
                AddAssert("no error", () => notifications.Posted.Count, () => Is.EqualTo(posted));
            }

            // Only a review under way goes on without a connection.
            AddStep("stop placing", () => reviews.StopPlacing());

            if (!onReviewCopy)
                AddAssert("none can start", () => !reviews.StartPlacing());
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

        /// <summary>
        /// Moving a sent flag withdraws it and keeps its copy unsent. When the withdrawal's answer never arrives, the listing
        /// says whether it was done: the flag is left exactly once.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestAMovedFlagIsLeftOnceWhenTheAnswerIsLost(bool withdrawn)
        {
            haveOwnSentFlag();

            AddStep("the connection drops during the withdrawal", () => server.Refuse = request =>
            {
                if (request is WithdrawMapReviewFlagRequest withdraw && withdrawn)
                    server.List.Reviews.ForEach(r => r.Flags.RemoveAll(f => f.Id == withdraw.FlagId));

                // The listing can't be read either until the connection is back.
                return new WebException(@"timed out", WebExceptionStatus.Timeout);
            });
            AddStep("move the flag", () => reviews.MoveSent(9100, ReviewTestSetup.CreateDraft()));
            AddUntilStep("both failed", () => !reviews.IsBusy.Value && reviews.FetchState.Value == ReviewFetchState.Failed);
            AddAssert("the copy is kept meanwhile", () => reviews.UnsentCount, () => Is.EqualTo(1));

            AddStep("the connection is back", () => server.Refuse = null);
            refresh();
            AddAssert(withdrawn ? "the copy is left" : "the copy is gone, the flag is still sent", () => reviews.UnsentCount, () => Is.EqualTo(withdrawn ? 1 : 0));
            AddAssert("and the draft file says the same", () => new ReviewDraftStore(storage!).Load(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID)?.Flags.Count ?? 0,
                () => Is.EqualTo(withdrawn ? 1 : 0));

            refresh();
            AddAssert("nor does another listing change it", () => reviews.UnsentCount, () => Is.EqualTo(withdrawn ? 1 : 0));
        }

        [Test]
        public void TestAMovedFlagStaysSentWhenTheWithdrawalIsRefused()
        {
            haveOwnSentFlag();

            AddStep("the server refuses", () => server.Refuse = r => r is WithdrawMapReviewFlagRequest ? ReviewTestSetup.Refusal(HttpStatusCode.TooManyRequests, @"Too fast.") : null);
            AddStep("move the flag", () => reviews.MoveSent(9100, ReviewTestSetup.CreateDraft()));
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);
            AddAssert("no copy is left", () => reviews.UnsentCount, () => Is.Zero);
            AddAssert("nothing was read again for it", () => server.RequestsOf<GetMapReviewsRequest>().Count(), () => Is.EqualTo(1));
        }

        private void haveOwnSentFlag()
        {
            AddStep("have a sent flag", () => server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9100))));
            startSession();
            AddAssert("placing starts", () => reviews.StartPlacing());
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

        [Test]
        public void TestStartReviewsOnTheOwnCopyWhenItIsTheUpload()
        {
            startSession();

            AddAssert("starts right here", () => reviews.StartReview(), () => Is.EqualTo(ReviewStartOutcome.Placing));
            AddAssert("placing, nothing switched or fetched", () => reviews.Locked.Value && host.Switches.Count == 0 && copies.Requests.Count == 0);
            AddAssert("not on the review copy", () => !reviews.OnReviewCopy);
            AddStep("stop placing", () => reviews.StopPlacing());
            AddAssert("unlocked", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);
        }

        [Test]
        public void TestUnsavedEditsAreHeldWhileReviewingTheOwnCopy()
        {

            startSession();

            AddStep("leave unsaved changes", () =>
            {
                host.HasUnsavedChanges = true;
                host.Edits = @"my edits";
            });
            AddAssert("starting reloads this difficulty", () => reviews.StartReview(), () => Is.EqualTo(ReviewStartOutcome.Switching));
            AddAssert("as saved, without asking", () => host.Switches.Single(), () => Is.SameAs(host.Beatmap));
            AddAssert("no review copy needed", () => copies.Requests, () => Is.Empty);
            AddAssert("the edits are held on disk", () => storage!.Exists(heldFile()));
            AddAssert("not placing before the next editor", () => reviews.Mode.Value, () => Is.EqualTo(ReviewSessionMode.None));

            AddStep("the reloaded editor attaches", () => reviews.Attach(host));
            AddAssert("it comes up placing", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);
            AddAssert("with the edits still held", () => host.Applied, () => Is.Empty);

            AddStep("stop placing", () => reviews.StopPlacing());
            AddAssert("unlocked", () => !reviews.Locked.Value);
            AddAssert("the edits are put back", () => host.Applied.Single(), () => Is.EqualTo(@"my edits"));
            AddAssert("and no longer held", () => !storage!.Exists(heldFile()));
            AddAssert("said nothing about it", () => notifications.Posted, () => Is.Empty);
        }

        [Test]
        public void TestSavedEditsAreReviewedOnTheCopy()
        {
            EditorStandIn onCopy = null!;
            long key = 0;

            startSession();

            AddStep("save a change and leave another unsaved", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.HasUnsavedChanges = true;
                host.Edits = @"unsaved on top";
            });
            AddAssert("the copy is changed", () => reviews.LocalCopyResult, () => Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: ReviewChangesBase.Current)));
            AddAssert("starting fetches the upload", () => reviews.StartReview(), () => Is.EqualTo(ReviewStartOutcome.Fetching));
            AddAssert("of the listing", () => copies.Requests.Single().VersionNo, () => Is.EqualTo(ReviewTestSetup.ROUND));
            AddAssert("the editor stays until it is ready", () => host.Switches, () => Is.Empty);

            ReviewCopy copy = null!;
            AddStep("the copy is ready", () => copy = copies.Ready(server.List));
            AddAssert("the editor switches to its difficulty", () => copy.Holds(host.Switches.Single()) && host.Switches.Single().OnlineID == ReviewTestSetup.BEATMAP_ID);
            AddAssert("the unsaved edits are held", () => storage!.Exists(heldFile()));
            AddAssert("the own copy is untouched", () => host.Beatmap.MD5Hash, () => Is.EqualTo(ReviewTestSetup.OTHER_MD5));

            AddStep("the copy's editor attaches", () =>
            {
                reviews.Detach(host);
                reviews.Attach(onCopy = new EditorStandIn(host.Switches.Single()));
            });
            AddAssert("placing on the copy", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing && reviews.OnReviewCopy);
            AddAssert("of this round", () => reviews.ReviewCopyVersion, () => Is.EqualTo(ReviewTestSetup.ROUND));

            AddStep("place a flag", () => key = reviews.AddDraft(ReviewTestSetup.CreateDraft()));
            AddAssert("stamped with the upload's difficulty and checksum", () =>
            {
                var draft = reviews.VisibleFlags.Single(f => f.Key == key);
                return draft.BeatmapId == ReviewTestSetup.BEATMAP_ID && draft.BeatmapMd5 == ReviewTestSetup.MD5;
            });
            AddAssert("kept in the usual draft file", () => storage!.Exists(ReviewDraftStore.PathFor(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID)));

            AddStep("stop placing", () => reviews.StopPlacing());
            AddAssert("still placing until the own copy is back", () => reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing && reviews.ReturningToOwnCopy);
            AddAssert("no flag can be placed meanwhile", () => reviews.AddDraft(ReviewTestSetup.CreateDraft()), () => Is.Zero);
            AddAssert("the copy's editor goes back to the own difficulty", () => onCopy.Switches.Single(), () => Is.SameAs(host.Beatmap));
            AddStep("stopping again asks nothing more", () => reviews.StopPlacing());
            AddAssert("one switch", () => onCopy.Switches.Count, () => Is.EqualTo(1));

            AddStep("the own editor attaches", () =>
            {
                reviews.Detach(onCopy);
                reviews.Attach(host);
            });
            AddAssert("unlocked", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None && !reviews.ReturningToOwnCopy);
            AddAssert("the unsaved edits are put back", () => host.Applied.Single(), () => Is.EqualTo(@"unsaved on top"));
            AddAssert("and no longer held", () => !storage!.Exists(heldFile()));
            AddAssert("the flag is still unsent", () => reviews.UnsentCount, () => Is.EqualTo(1));
        }

        [Test]
        public void TestAnOutdatedCopyIsReviewedOnTheCopy()
        {
            startSession();

            AddStep("the player has the previous upload, unedited", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.Beatmap.Hash = @"aaaa";
                server.List.OsuHistory = new List<APIMapReviewOsuVersion>
                {
                    new APIMapReviewOsuVersion { VersionNo = ReviewTestSetup.ROUND, Sha256 = @"bbbb" },
                    new APIMapReviewOsuVersion { VersionNo = ReviewTestSetup.ROUND - 1, Sha256 = @"AAAA" },
                };
            });
            refresh();
            AddAssert("outdated, of the version before", () => reviews.LocalCopyResult, () => Is.EqualTo(new ReviewLocalCopyResult(ReviewLocalCopy.Outdated, ReviewTestSetup.ROUND - 1)));
            AddAssert("starting fetches the upload", () => reviews.StartReview(), () => Is.EqualTo(ReviewStartOutcome.Fetching));
            AddStep("the copy is ready", () => copies.Ready(server.List));
            AddAssert("the editor switches to it", () => copies.Copy!.Holds(host.Switches.Single()));
        }

        [Test]
        public void TestACopyNewerThanTheListingReadsItAgainOnce()
        {
            startSession();

            AddStep("save a change", () => host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5);
            AddStep("start", () => reviews.StartReview());

            int listings = 0;
            AddStep("a newer upload's copy arrives", () =>
            {
                listings = server.RequestsOf<GetMapReviewsRequest>().Count();
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = @"11111111111111111111111111111111";
                copies.Ready(server.List);
            });
            AddUntilStep("the listing is read again", () => server.RequestsOf<GetMapReviewsRequest>().Count() > listings && reviews.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("and the copy asked for again, on it", () => copies.Requests.Last().VersionNo, () => Is.EqualTo(ReviewTestSetup.ROUND + 1));
            AddStep("it is ready", () => copies.Ready(server.List));
            AddAssert("the editor switches to it", () => copies.Copy!.Holds(host.Switches.Single()));
        }

        [Test]
        public void TestCancellingTheFetchSwitchesNothing()
        {
            startSession();

            AddStep("save a change", () => host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5);
            AddStep("start", () => reviews.StartReview());
            AddAssert("fetching", () => reviews.CopyState.Value.Phase, () => Is.EqualTo(ReviewCopyPhase.Fetching));
            AddStep("cancel", () => reviews.CancelReviewCopy());
            AddAssert("the source was stopped", () => copies.Cancels, () => Is.EqualTo(1));
            AddStep("a copy arrives anyway", () => copies.Ready(server.List));
            AddAssert("nothing switched", () => host.Switches, () => Is.Empty);
        }

        [Test]
        public void TestAnAccountChangeOnTheCopyGoesBack()
        {
            EditorStandIn onCopy = null!;

            startSession();
            enterCopy(c => onCopy = c);

            AddStep("sign in as someone else", () => dummyApi.LocalUser.Value = new APIUser { Id = other_user_id, Username = @"someone else" });
            AddUntilStep("the copy's editor goes back to the own difficulty", () => onCopy.Switches.SingleOrDefault(), () => Is.SameAs(host.Beatmap));
            AddAssert("still locked meanwhile", () => reviews.Locked.Value);
            AddAssert("nothing of the first player's in memory", () => reviews.UnsentCount, () => Is.Zero);

            AddStep("the own editor attaches", () =>
            {
                reviews.Detach(onCopy);
                reviews.Attach(host);
            });
            AddAssert("unlocked", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);
            AddAssert("the held edits are back", () => host.Applied.Single(), () => Is.EqualTo(@"edited"));
        }

        [Test]
        public void TestANewerUploadOnTheCopyGoesBack()
        {
            EditorStandIn onCopy = null!;

            startSession();
            enterCopy(c => onCopy = c);

            AddStep("a newer version is uploaded", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = @"11111111111111111111111111111111";
            });
            refresh();
            AddAssert("the copy's editor goes back to the own difficulty", () => onCopy.Switches.Single(), () => Is.SameAs(host.Beatmap));
            AddAssert("said why", () => notifications.Posted.Last() is SimpleErrorNotification error
                                        && error.Text.ToString() == EditorReviewStrings.NewerUploadWhileReviewing.ToString());
            AddAssert("still locked meanwhile", () => reviews.Locked.Value);

            AddStep("the own editor attaches", () =>
            {
                reviews.Detach(onCopy);
                reviews.Attach(host);
            });
            AddAssert("unlocked", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);
            AddAssert("the copy is outdated by the new upload", () => reviews.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Changed));
        }

        [Test]
        public void TestPickingAnotherReviewOnTheCopyShowsItOnTheOwnCopy()
        {
            EditorStandIn onCopy = null!;

            startSession();
            enterCopy(c => onCopy = c);

            AddStep("pick the other reviewer's review", () => reviews.Select(501));
            AddAssert("going back, still placing", () => reviews.ReturningToOwnCopy && reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.Placing);
            AddAssert("to the own difficulty", () => onCopy.Switches.Single(), () => Is.SameAs(host.Beatmap));

            AddStep("the own editor attaches", () =>
            {
                reviews.Detach(onCopy);
                reviews.Attach(host);
            });
            AddAssert("viewing it there, unlocked", () => reviews.Mode.Value == ReviewSessionMode.Viewing && reviews.Selected?.Id == 501 && !reviews.Locked.Value);
            AddAssert("with the held edits back", () => host.Applied.Single(), () => Is.EqualTo(@"edited"));
        }

        [Test]
        public void TestAReviewAskedForOnTheCopyShowsItsFlagsOnTheOwnCopy()
        {
            EditorStandIn onCopy = null!;

            AddStep("another review was answered", () => server.List.Reviews.Add(ReviewTestSetup.CreateReview(777, ReviewTestSetup.OTHER_REVIEWER_ID,
                ReviewTestSetup.CreateFlag(9777, status: MapReviewWire.STATUS_WONT_FIX))));
            startSession();
            enterCopy(c => onCopy = c);

            AddStep("ask for it with its answered flags", () => reviews.ShowReview(777, withAnswered: true));
            AddUntilStep("going back", () => onCopy.Switches.Count, () => Is.EqualTo(1));
            attachOwn();
            AddAssert("viewing it there", () => reviews.Mode.Value == ReviewSessionMode.Viewing && reviews.Selected?.Id == 777);
            AddAssert("its answered flag is on show", () => reviews.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9777 }));
            AddAssert("and the editor went to it", () => host.Shown, () => Is.EqualTo(new double?[] { reviews.VisibleFlags.Single().AnchorMs }));

            // One the player picks instead goes nowhere, as picking never does.
            AddStep("hide answered flags again", () => reviews.ShowAnswered.Value = false);
            enterCopy(c => onCopy = c);
            AddStep("ask for the answered one", () => reviews.ShowReview(777, withAnswered: true));
            AddUntilStep("going back", () => onCopy.Switches.Count, () => Is.EqualTo(1));
            AddStep("pick the open one before the own editor is there", () => reviews.Select(501));
            attachOwn();
            AddAssert("the picked one shows", () => reviews.Selected?.Id == 501 && !reviews.ShowAnswered.Value);
            AddAssert("the editor was taken nowhere", () => host.Shown, () => Has.Count.EqualTo(1));

            void attachOwn() => AddStep("the own editor attaches", () =>
            {
                reviews.Detach(onCopy);
                reviews.Attach(host);
            });
        }

        [Test]
        public void TestSwitchingDifficultyOnTheCopyKeepsPlacing()
        {
            EditorStandIn onCopy = null!;
            EditorStandIn other = null!;

            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
                new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5);
            });
            startSession();
            enterCopy(c => onCopy = c, withUnsavedEdits: false);

            AddStep("switch to the copy's other difficulty", () =>
            {
                reviews.Detach(onCopy);
                reviews.Attach(other = new EditorStandIn(copies.Copy!.ForOnlineId(ReviewTestSetup.OTHER_BEATMAP_ID)!.BeatmapInfo));
            });
            AddAssert("still placing on the copy", () => reviews.Locked.Value && reviews.OnReviewCopy);
            AddAssert("and not sent back", () => other.Switches, () => Is.Empty);
            AddStep("stop", () => reviews.StopPlacing());
            AddAssert("back to the own difficulty of that id", () => other.Switches.Single(),
                () => Is.SameAs(host.Beatmap.BeatmapSet!.Beatmaps.Single(b => b.OnlineID == ReviewTestSetup.OTHER_BEATMAP_ID)));
        }

        [Test]
        public void TestStoppingOnAnotherDifficultyGoesBackToTheHeldEdits()
        {
            EditorStandIn onCopy = null!;
            EditorStandIn other = null!;

            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
                new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5);
            });
            startSession();
            enterCopy(c => onCopy = c);

            AddStep("switch to the copy's other difficulty", () =>
            {
                reviews.Detach(onCopy);
                reviews.Attach(other = new EditorStandIn(copies.Copy!.ForOnlineId(ReviewTestSetup.OTHER_BEATMAP_ID)!.BeatmapInfo));
            });
            AddStep("stop", () => reviews.StopPlacing());
            AddAssert("back to the difficulty the edits were held from", () => other.Switches.Single(), () => Is.SameAs(host.Beatmap));

            AddStep("the own editor attaches", () =>
            {
                reviews.Detach(other);
                reviews.Attach(host);
            });
            AddAssert("unlocked", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);
            AddAssert("the held edits are back", () => host.Applied.Single(), () => Is.EqualTo(@"edited"));
            AddAssert("and no longer held", () => !storage!.Exists(heldFile()));
        }

        [Test]
        public void TestStoppingOnTheOwnCopyGoesBackToTheDifficultyTheEditsWereHeldFrom()
        {
            EditorStandIn local = null!;
            EditorStandIn back = null!;

            startSession();

            AddStep("open a difficulty that was never uploaded, with unsaved changes", () =>
            {
                local = new EditorStandIn(host.Beatmap.BeatmapSet!, -1, ReviewTestSetup.OTHER_MD5)
                {
                    HasUnsavedChanges = true,
                    Edits = @"on the local difficulty",
                };

                reviews.Detach(host);
                reviews.Attach(local);
            });
            AddAssert("starting reloads the uploaded difficulty", () => reviews.StartReview(), () => Is.EqualTo(ReviewStartOutcome.Switching));
            AddAssert("which carries the flags", () => local.Switches.Single(), () => Is.SameAs(host.Beatmap));

            AddStep("its editor attaches", () =>
            {
                reviews.Detach(local);
                reviews.Attach(host);
            });
            AddAssert("placing on the own copy", () => reviews.Locked.Value && !reviews.OnReviewCopy);

            AddStep("stop", () => reviews.StopPlacing());
            AddAssert("nothing put back on the wrong difficulty", () => host.Applied, () => Is.Empty);
            AddAssert("back to the difficulty the edits were held from", () => host.Switches.Single(), () => Is.SameAs(local.Beatmap));

            AddStep("its editor attaches", () =>
            {
                reviews.Detach(host);
                reviews.Attach(back = new EditorStandIn(local.Beatmap));
            });
            AddAssert("unlocked", () => !reviews.Locked.Value && reviews.Mode.Value == ReviewSessionMode.None);
            AddAssert("the held edits are back", () => back.Applied.Single(), () => Is.EqualTo(@"on the local difficulty"));
            AddAssert("and no longer held", () => !storage!.Exists(ReviewHeldEditsStore.PathFor(local.Beatmap.ID)));
        }

        [Test]
        public void TestLeavingWhileTheSwitchWaitsLetsTheHeldEditsGo()
        {
            startSession();

            AddStep("save a change and leave one unsaved", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.HasUnsavedChanges = true;
            });
            AddStep("start a review", () => reviews.StartReview());
            AddStep("the copy is ready", () => copies.Ready(server.List));
            AddAssert("the editor is asked to switch, its edits held", () => host.Switches.Count == 1 && storage!.Exists(heldFile()));

            // The switch waits for an open save prompt, and the player's answer is to leave (saving or not): that answer is
            // about these very changes.
            AddStep("the editor leaves instead", () => reviews.LeavingEditor(host.Beatmap));
            AddAssert("nothing held to come back next time", () => !storage!.Exists(heldFile()) && reviews.HeldEditsFor(host.Beatmap.ID) == null);
            AddAssert("not told they are kept", () => notifications.Texts, () => Does.Not.Contain(EditorReviewStrings.HeldEditsKept.ToString()));
        }

        [Test]
        public void TestASwitchToTheCopyOvertakenByAnotherLetsTheHeldEditsGo()
        {
            EditorStandIn hard = null!;

            AddStep("a second difficulty", () => hard = new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
            startSession();

            AddStep("save a change and leave one unsaved", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.HasUnsavedChanges = true;
            });
            AddStep("start a review", () => reviews.StartReview());
            AddStep("the copy is ready", () => copies.Ready(server.List));
            AddAssert("the editor is asked to switch, its edits held", () => host.Switches.Count == 1 && storage!.Exists(heldFile()));

            // The switch waits for the save prompt of a difficulty the player picked meanwhile; they answer it, and that switch
            // goes ahead instead.
            AddStep("the other difficulty's editor attaches", () =>
            {
                reviews.Detach(host);
                reviews.Attach(hard);
            });
            AddAssert("not placing", () => !reviews.Locked.Value && reviews.Mode.Value != ReviewSessionMode.Placing);
            AddAssert("nothing held", () => !storage!.Exists(heldFile()) && reviews.HeldEditsFor(host.Beatmap.ID) == null);

            AddStep("back to the first difficulty", () =>
            {
                reviews.Detach(hard);
                reviews.Attach(host = new EditorStandIn(host.Beatmap));
            });
            AddAssert("nothing put back", () => host.Applied, () => Is.Empty);
        }

        [Test]
        public void TestPickingAReviewWhileTheCopyIsFetchedStartsNothing()
        {
            startSession();

            AddStep("save a change", () => host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5);
            AddAssert("starting fetches the upload", () => reviews.StartReview(), () => Is.EqualTo(ReviewStartOutcome.Fetching));
            AddStep("pick the other reviewer's review", () => reviews.Select(501));
            AddAssert("the fetch was stopped", () => copies.Cancels, () => Is.EqualTo(1));
            AddStep("a copy arrives anyway", () => copies.Ready(server.List));
            AddAssert("nothing switched", () => host.Switches, () => Is.Empty);
            AddAssert("still viewing the review, unlocked", () => reviews.Mode.Value == ReviewSessionMode.Viewing && reviews.Selected?.Id == 501 && !reviews.Locked.Value);
        }

        [Test]
        public void TestAFailedRefreshForgetsTheReviewItWouldHaveStarted()
        {
            int requests = 0;

            startSession();

            AddStep("save a change", () => host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5);
            AddStep("start", () => reviews.StartReview());
            AddStep("the listing can't be read", () => server.Refuse = r => r is GetMapReviewsRequest ? ReviewTestSetup.Refusal(HttpStatusCode.ServiceUnavailable, @"down") : null);
            AddStep("a newer upload's copy arrives", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = @"11111111111111111111111111111111";
                copies.Ready(server.List);
            });
            AddUntilStep("reading the listing again failed", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Failed));

            AddStep("the server is back", () =>
            {
                server.Refuse = null;
                requests = copies.Requests.Count;
            });
            refresh();
            AddAssert("no review was started unasked", () => copies.Requests.Count, () => Is.EqualTo(requests));
            AddAssert("nothing switched", () => host.Switches, () => Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestAReviewWhoseListingFailedDoesNotTakeOverLater(bool signedOut)
        {
            startSession();
            AddAssert("placing starts", () => reviews.StartPlacing());

            if (signedOut)
                AddStep("the connection is down", () => dummyApi.SetState(APIState.Offline));
            else
                AddStep("the listing can't be read", () => server.Refuse = r => r is GetMapReviewsRequest ? ReviewTestSetup.Refusal(HttpStatusCode.ServiceUnavailable, @"down") : null);

            AddStep("ask for a review", () => reviews.ShowReview(501));
            AddUntilStep("not read", () => reviews.FetchState.Value, () => Is.EqualTo(signedOut ? ReviewFetchState.Unavailable : ReviewFetchState.Failed));

            AddStep("the server is back", () =>
            {
                server.Refuse = null;
                dummyApi.SetState(APIState.Online);
            });
            refresh();
            AddAssert("still placing", () => reviews.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Placing));
            AddAssert("the editor was taken nowhere", () => host.Shown, () => Is.Empty);

            AddStep("ask for it again", () => reviews.ShowReview(501));
            AddUntilStep("it shows", () => reviews.Mode.Value == ReviewSessionMode.Viewing && reviews.Selected?.Id == 501);
        }

        [Test]
        public void TestAnEditorOpenedForAReviewShowsItOnceTheFirstListingIsRead()
        {
            AddStep("the listing can't be read", () => server.Refuse = r => r is GetMapReviewsRequest ? ReviewTestSetup.Refusal(HttpStatusCode.ServiceUnavailable, @"down") : null);
            AddStep("an editor opens for a review", () =>
            {
                session = new EditorReviewSession(dummyApi, storage!, notifications, null, null);
                session.ShowReview(501);
                session.Attach(host);
            });
            AddUntilStep("not read", () => reviews.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Failed));
            AddStep("the server is back", () => server.Refuse = null);
            refresh();
            AddAssert("the review is showing", () => reviews.Mode.Value == ReviewSessionMode.Viewing && reviews.Selected?.Id == 501);
        }

        [Test]
        public void TestLeavingFromTheCopyShowsTheOwnCopy()
        {
            EditorStandIn onCopy = null!;

            startSession();
            enterCopy(c => onCopy = c);

            BeatmapInfo? shown = null;
            AddStep("leave the editor", () => shown = reviews.LeavingEditor(onCopy.Beatmap));
            AddAssert("the own difficulty is shown next", () => shown, () => Is.SameAs(host.Beatmap));
            AddAssert("told the edits are kept", () => notifications.Texts.Last(), () => Is.EqualTo(EditorReviewStrings.HeldEditsKept.ToString()));
            AddAssert("leaving from the own copy keeps it", () => reviews.LeavingEditor(host.Beatmap), () => Is.Null);
        }

        [Test]
        public void TestHeldEditsComeBackOnTheNextVisit()
        {
            startSession();
            enterCopy(_ => { });

            AddStep("leave the editor from the copy", () => session!.Dispose());

            AddStep("come back to the own difficulty", () => host = new EditorStandIn(host.Beatmap));
            startSession();
            AddAssert("the held edits are put back", () => host.Applied.Single(), () => Is.EqualTo(@"edited"));
            AddAssert("and said so", () => notifications.Texts.Last(), () => Is.EqualTo(EditorReviewStrings.HeldEditsRestored.ToString()));
            AddAssert("no longer held", () => !storage!.Exists(ReviewHeldEditsStore.PathFor(host.Beatmap.ID)));
        }

        [Test]
        public void TestHeldEditsOnAFileSavedSinceComeBackWithAWarning()
        {
            startSession();
            enterCopy(_ => { });

            AddStep("leave the editor from the copy", () => session!.Dispose());
            AddStep("the difficulty is saved differently meanwhile", () =>
            {
                host = new EditorStandIn(host.Beatmap);
                host.Beatmap.MD5Hash = @"22222222222222222222222222222222";
            });
            startSession();
            AddAssert("put back all the same", () => host.Applied.Single(), () => Is.EqualTo(@"edited"));
            AddAssert("said to check them", () => notifications.Texts.Last(), () => Is.EqualTo(EditorReviewStrings.HeldEditsRestoredChanged.ToString()));
            AddAssert("no longer held", () => !storage!.Exists(ReviewHeldEditsStore.PathFor(host.Beatmap.ID)));
        }

        [Test]
        public void TestUpdatingTheCopyDropsTheHeldEdits()
        {
            BeatmapInfo other = null!;

            AddStep("a second difficulty with edits held from an earlier visit", () =>
            {
                other = new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5).Beatmap;
                other.DifficultyName = @"Hard";
                new ReviewHeldEditsStore(storage!).Save(new ReviewHeldEdits(other.ID, ReviewTestSetup.OTHER_MD5, @"held on hard"));
            });
            startSession();
            AddAssert("named as held", () => reviews.DifficultiesWithUnsavedEdits(), () => Is.EqualTo(new[] { @"Hard" }));

            AddStep("update my copy", () => reviews.UpdateMapAndExit());
            AddAssert("the editor was left", () => host.Exits, () => Is.EqualTo(1));
            AddAssert("the held edits went with the copy they were made on", () => !storage!.Exists(ReviewHeldEditsStore.PathFor(other.ID)));
            AddAssert("none named any more", () => reviews.DifficultiesWithUnsavedEdits(), () => Is.Empty);
        }

        [Test]
        public void TestTheCopySourceIsSweptAndForgotten()
        {
            FakeCopySource first = null!;

            startSession();
            AddAssert("swept as the session starts", () => copies.Sweeps, () => Is.EqualTo(1));
            AddStep("leave with nothing unsent", () =>
            {
                first = copies;
                session!.Dispose();
            });
            AddAssert("the copy is forgotten and let go", () => first.Forgotten.SequenceEqual(new[] { ReviewTestSetup.SET_ID }) && first.Disposed);

            startSession();
            placeDrafts(1);
            AddStep("leave with a flag unsent", () =>
            {
                first = copies;
                session!.Dispose();
            });
            AddAssert("the copy is kept for the next visit", () => first.Forgotten.Count == 0 && first.Disposed);
        }

        [Test]
        public void TestConvertedDraftsNameALiveDifficultyWithItsChecksum()
        {
            ReviewConvertedDrafts? added = null;

            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5));
                new EditorStandIn(host.Beatmap.BeatmapSet!, ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5);
            });
            startSession();

            AddStep("add converted flags, without placing", () => added = reviews.AddConvertedDrafts(new[]
            {
                converted(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.OTHER_MD5.ToUpperInvariant()),
                converted(ReviewTestSetup.OTHER_BEATMAP_ID, ReviewTestSetup.MD5),
                converted(null, null, MapReviewWire.SCOPE_SET),
                converted(ReviewTestSetup.BEATMAP_ID, ReviewTestSetup.MD5, MapReviewWire.SCOPE_SET),
            }));
            AddAssert("the other difficulty's flag and the set's are kept, the wrong checksum and the set flag naming a difficulty refused",
                () => added, () => Is.EqualTo(new ReviewConvertedDrafts(2, 0, 2, 0)));
            AddAssert("not placing", () => reviews.Mode.Value, () => Is.EqualTo(ReviewSessionMode.None));

            AddAssert("kept as converted drafts, with the difficulty they name", () =>
            {
                var flags = storedDrafts();

                return flags.Count == 2
                       && flags.All(f => f["converted"]!.Value<bool>() && f["local_id"]!.Value<long>() < 0 && f["id"]!.Value<long>() == 0)
                       && flags[0]["local_id"]!.Value<long>() != flags[1]["local_id"]!.Value<long>()
                       && flags[0]["beatmap_id"]!.Value<long>() == ReviewTestSetup.OTHER_BEATMAP_ID
                       && flags[0]["beatmap_md5"]!.Value<string>() == ReviewTestSetup.OTHER_MD5
                       && flags[1]["beatmap_id"]!.Type == JTokenType.Null && flags[1]["beatmap_md5"]!.Type == JTokenType.Null;
            });

            AddStep("start placing", () => reviews.StartPlacing());
            AddAssert("the set's shows on this difficulty, the other difficulty's does not", () => reviews.VisibleFlags.Select(f => f.Scope),
                () => Is.EqualTo(new[] { MapReviewWire.SCOPE_SET }));
            AddAssert("nothing was sent", () => server.Requests.All(r => r is GetMapReviewsRequest));
        }

        [Test]
        public void TestConvertingAgainReplacesOnlyTheConvertedDraftsLeftAsTheyWere()
        {
            long first = 0, second = 0, placed = 0, inFlight = 0;

            startSession();

            AddStep("convert two flags", () =>
            {
                reviews.AddConvertedDrafts(new[] { converted(), converted() });

                var keys = storedDrafts().Select(f => f["local_id"]!.Value<long>()).ToArray();
                first = keys[0];
                second = keys[1];
            });
            AddStep("place one by hand and edit the first converted one", () =>
            {
                reviews.StartPlacing();
                placed = reviews.AddDraft(ReviewTestSetup.CreateDraft());

                var edited = converted();
                edited.Kind = MapReviewWire.KIND_LATE;
                edited.Converted = true;
                reviews.UpdateDraft(first, edited);
            });
            AddAssert("the edited one is the player's own now", () => storedDrafts().Single(f => f["local_id"]!.Value<long>() == first)["converted"]!.Value<bool>(),
                () => Is.False);

            ReviewConvertedDrafts? again = null;
            AddStep("convert again", () => again = reviews.AddConvertedDrafts(new[] { converted() }));
            AddAssert("only the untouched converted flag was replaced", () => again, () => Is.EqualTo(new ReviewConvertedDrafts(1, 1, 0, 0)));
            AddAssert("the edited and the placed ones are kept", () => storedDrafts().Select(f => f["local_id"]!.Value<long>()),
                () => Does.Contain(first).And.Contain(placed).And.Not.Contain(second));
            AddAssert("three unsent", () => reviews.UnsentCount, () => Is.EqualTo(3));

            AddStep("convert what the placed one already says, and one more", () =>
                again = reviews.AddConvertedDrafts(new[] { converted(targetMs: ReviewTestSetup.CreateDraft().TargetMs), converted() }));
            AddAssert("the first is left out, the untouched converted flag replaced", () => again, () => Is.EqualTo(new ReviewConvertedDrafts(1, 1, 0, 0, 1)));
            AddAssert("still three unsent", () => reviews.UnsentCount, () => Is.EqualTo(3));

            AddStep("hold writes and submit", () =>
            {
                inFlight = storedDrafts().Single(f => f["converted"]!.Value<bool>())["local_id"]!.Value<long>();
                server.HoldWrites = true;
                reviews.Submit();
            });
            AddStep("convert while it is in flight", () => again = reviews.AddConvertedDrafts(new[] { converted() }));
            AddAssert("the converted flag being sent is not replaced", () => again, () => Is.EqualTo(new ReviewConvertedDrafts(1, 0, 0, 0)));
            AddStep("answer", () => server.ReleaseHeld());
            AddUntilStep("write finished", () => !reviews.IsBusy.Value);
            AddAssert("only the newest converted flag is unsent", () =>
            {
                var left = storedDrafts().Single();
                return left["converted"]!.Value<bool>() && left["local_id"]!.Value<long>() != inFlight;
            });
            AddAssert("the sent ones went without the mark", () =>
                ((JArray)JObject.Parse(server.RequestsOf<SubmitMapReviewRequest>().Single().Body)["flags"]!).All(f => f["converted"] == null));
        }

        [Test]
        public void TestConvertedDraftsKeepToTheRoomAndSendNothing()
        {
            const int sent = EditorReviewSession.MAX_LIVE_FLAGS_PER_REVIEW - 2;

            AddStep("serve their review with room for two more flags", () => server.List.Reviews.Insert(0, ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID,
                Enumerable.Range(0, sent).Select(i => ReviewTestSetup.CreateFlag(30000 + i)).ToArray())));
            startSession();

            ReviewConvertedDrafts? added = null;
            AddStep("convert three flags", () => added = reviews.AddConvertedDrafts(new[] { converted(), converted(), converted() }));
            AddAssert("two kept, one without room", () => added, () => Is.EqualTo(new ReviewConvertedDrafts(2, 0, 0, 1)));
            AddAssert("no room left", () => reviews.DraftRoom, () => Is.Zero);

            AddStep("convert three again", () => added = reviews.AddConvertedDrafts(new[] { converted(), converted(), converted() }));
            AddAssert("the room is measured after the earlier ones go", () => added, () => Is.EqualTo(new ReviewConvertedDrafts(2, 2, 0, 1)));
            AddAssert("two unsent", () => reviews.UnsentCount, () => Is.EqualTo(2));
            AddAssert("nothing was sent", () => server.Requests.All(r => r is GetMapReviewsRequest));
        }

        [Test]
        public void TestConvertIsRefusedForTheOwnerAndAMapThatCannotBeReviewed()
        {
            AddStep("serve the listing as the owner gets it", () => server.List = ReviewTestSetup.OwnerList());
            startSession();
            AddStep("leave changes and give the editor a converter", () =>
            {
                host.HasUnsavedChanges = true;
                host.Converter = new FakeConverter();
            });

            AddAssert("converting refused", () => !reviews.ConvertLocalChanges() && !reviews.IsConverting);
            AddAssert("said why", () => notifications.Posted.Last() is SimpleErrorNotification error && error.Text.ToString() == EditorReviewStrings.OwnMap.ToString());
            AddAssert("no converted flag taken", () => reviews.AddConvertedDrafts(new[] { converted() }), () => Is.Null);

            AddStep("serve the map to a reviewer, ranked", () =>
            {
                server.List = ReviewTestSetup.ReviewerList();
                server.List.Reviewable = false;
            });
            refresh();
            AddAssert("converting refused", () => !reviews.ConvertLocalChanges() && !reviews.IsConverting);
            AddAssert("said why", () => notifications.Posted.Last() is SimpleErrorNotification error && error.Text.ToString() == EditorReviewStrings.NotReviewable.ToString());
            AddAssert("no converted flag taken", () => reviews.AddConvertedDrafts(new[] { converted() }), () => Is.Null);
            AddAssert("nothing unsent, nothing fetched", () => reviews.UnsentCount == 0 && copies.Requests.Count == 0);
        }

        [Test]
        public void TestConvertingSaysWhatCameOfItAndStartsTheReview()
        {
            var converter = new FakeConverter();

            startSession();

            AddStep("save a change, leave another unsaved", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.HasUnsavedChanges = true;
                host.Edits = @"my edits";
                host.Converter = converter;
                converter.Result = new ReviewChangeResult(new[] { converted(), converted(null, null, MapReviewWire.SCOPE_SET) }, 42);
            });
            AddAssert("converting starts", () => reviews.ConvertLocalChanges() && reviews.IsConverting);
            AddAssert("on the upload, which is fetched first", () => copies.Requests.Single().VersionNo, () => Is.EqualTo(ReviewTestSetup.ROUND));
            AddAssert("asking again starts nothing more", () => reviews.ConvertLocalChanges() && copies.Requests.Count == 1);

            AddStep("the copy is ready", () => copies.Ready(server.List));
            AddUntilStep("converted", () => !reviews.IsConverting);
            AddAssert("the converter had the upload and the unsaved edits, with all the room", () =>
            {
                var input = converter.Input!;
                var difficulty = input.Difficulties.Single();

                return input.Room == EditorReviewSession.MAX_LIVE_FLAGS_PER_REVIEW && difficulty.OnlineId == ReviewTestSetup.BEATMAP_ID && difficulty.Md5 == ReviewTestSetup.MD5
                       && difficulty.UploadedText == string.Empty && difficulty.LocalText == @"my edits";
            });
            AddAssert("both kept, unsent", () => reviews.UnsentCount, () => Is.EqualTo(2));
            AddAssert("said how many, and how many were left out", () => notifications.Texts.Last(),
                () => Is.EqualTo(@"2 flags created from your changes, max flag limit reached, 42 changes left out"));

            AddAssert("the review starts, on the copy", () => copies.Requests.Count, () => Is.EqualTo(2));
            AddStep("the copy is ready", () => copies.Ready(server.List));
            AddStep("the copy's editor attaches", () =>
            {
                var onCopy = new EditorStandIn(host.Switches.Single());
                reviews.Detach(host);
                reviews.Attach(onCopy);
            });
            AddAssert("placing", () => reviews.Locked.Value && reviews.OnReviewCopy);
            AddAssert("with the converted flags shown", () => reviews.VisibleFlags.Count(f => f.IsDraft), () => Is.EqualTo(2));
            AddAssert("nothing was sent", () => server.Requests.All(r => r is GetMapReviewsRequest));
        }

        [Test]
        public void TestConvertingNothingSaysSoAndStartsNothing()
        {
            startSession();

            AddStep("save a change, leave another unsaved", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.HasUnsavedChanges = true;
                host.Converter = new FakeConverter();
            });
            AddStep("convert", () => reviews.ConvertLocalChanges());
            AddStep("the copy is ready", () => copies.Ready(server.List));
            AddUntilStep("converted", () => !reviews.IsConverting);
            AddAssert("said there was nothing", () => notifications.Texts.Last(), () => Is.EqualTo(EditorReviewStrings.NothingToConvert.ToString()));
            AddAssert("no review started", () => copies.Requests.Count == 1 && reviews.Mode.Value == ReviewSessionMode.None);
        }

        [Test]
        public void TestAConversionOvertakenByANewUploadIsDropped()
        {
            var converter = new FakeConverter();

            startSession();

            AddStep("save a change, leave another unsaved", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.HasUnsavedChanges = true;
                host.Converter = converter;
                converter.Result = new ReviewChangeResult(new[] { converted() }, 0);
            });
            AddStep("convert", () => reviews.ConvertLocalChanges());
            AddStep("a newer version is uploaded", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = @"11111111111111111111111111111111";
            });
            refresh();
            AddStep("its copy arrives", () => copies.Ready(server.List));
            AddAssert("no longer converting", () => !reviews.IsConverting);
            AddAssert("nothing converted", () => converter.Input == null && reviews.UnsentCount == 0);
            AddAssert("said why", () => notifications.Posted.Last() is SimpleErrorNotification error
                                        && error.Text.ToString() == EditorReviewStrings.MapChangedWhileConverting.ToString());
        }

        /// <summary>
        /// A converted flag as <see cref="IReviewChangeConverter"/> gives one: a must-fix draft stamped with its difficulty. A word
        /// flag asks for a target time of its own (or <paramref name="targetMs"/>), so it never says the same as another flag, which
        /// a conversion would leave out.
        /// </summary>
        private static APIMapReviewFlag converted(long? beatmapId = ReviewTestSetup.BEATMAP_ID, string? md5 = ReviewTestSetup.MD5, string scope = MapReviewWire.SCOPE_WORD,
                                                  double? targetMs = null)
        {
            var flag = ReviewTestSetup.CreateDraft(scope);
            flag.BeatmapId = beatmapId;
            flag.BeatmapMd5 = md5;

            if (scope == MapReviewWire.SCOPE_WORD)
                flag.TargetMs = targetMs ?? 1100 + Interlocked.Increment(ref convertedTargets);

            return flag;
        }

        private static int convertedTargets;

        /// <summary>
        /// The player's unsent flags as the draft file has them.
        /// </summary>
        private List<JObject> storedDrafts()
        {
            using (var stream = storage!.GetStream(ReviewDraftStore.PathFor(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID)))
            using (var reader = new StreamReader(stream))
                return ((JArray)JObject.Parse(reader.ReadToEnd())["flags"]!).Cast<JObject>().ToList();
        }

        /// <summary>
        /// Saves a change (and leaves one unsaved, <see cref="EditorStandIn.Edits"/>, unless told not to), starts a review, lets
        /// the copy arrive and attaches an editor on it.
        /// </summary>
        private void enterCopy(Action<EditorStandIn> attached, bool withUnsavedEdits = true)
        {
            AddStep(withUnsavedEdits ? "save a change and leave one unsaved" : "save a change", () =>
            {
                host.Beatmap.MD5Hash = ReviewTestSetup.OTHER_MD5;
                host.HasUnsavedChanges = withUnsavedEdits;
            });
            AddStep("start a review", () => reviews.StartReview());
            AddStep("the copy is ready", () => copies.Ready(server.List));
            AddStep("the copy's editor attaches", () =>
            {
                var onCopy = new EditorStandIn(host.Switches.Last());
                reviews.Detach(host);
                reviews.Attach(onCopy);
                attached(onCopy);
            });
            AddAssert("placing on the copy", () => reviews.Locked.Value && reviews.OnReviewCopy);
        }

        private string heldFile() => ReviewHeldEditsStore.PathFor(host.Beatmap.ID);

        private void startSession()
        {
            AddStep("start a session", () =>
            {
                session?.Dispose();
                copies = new FakeCopySource();
                session = new EditorReviewSession(dummyApi, storage!, notifications, null, null, copies);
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

        private void assertBlocker(osu.Framework.Localisation.LocalisableString reason)
        {
            AddAssert($"blocked: {reason}", () => reviews.PlacingBlocker, () => Is.EqualTo(reason.ToString()));
        }

        private static APIMapReviewFlag flagIn(APIMapReview review, long id) => review.Flags.Single(f => f.Id == id);

        protected override void Dispose(bool isDisposing)
        {
            session?.Dispose();
            storage?.Dispose();
            base.Dispose(isDisposing);
        }

        /// <summary>
        /// Stands in for the editor: one stamped difficulty, an unsaved-changes switch with the state it encodes, and what the
        /// session asked of it (reloads, exits, switches, and the held edits it put back).
        /// </summary>
        private class EditorStandIn : IEditorReviewHost
        {
            public readonly BeatmapInfo Beatmap;

            public int Reloads { get; private set; }

            public int Exits { get; private set; }

            public int ExitsWithoutSaving { get; private set; }

            /// <summary>
            /// What <see cref="EncodeCurrentState"/> gives while there are unsaved changes.
            /// </summary>
            public string Edits = @"edited";

            public readonly List<BeatmapInfo> Switches = new List<BeatmapInfo>();

            public readonly List<string> Applied = new List<string>();

            public EditorStandIn()
            {
                Beatmap = new BeatmapInfo();
                ReviewTestSetup.Stamp(Beatmap);
            }

            /// <summary>
            /// Another difficulty of <paramref name="set"/>, as a difficulty switch opens it.
            /// </summary>
            public EditorStandIn(BeatmapSetInfo set, long beatmapId, string md5)
            {
                Beatmap = new BeatmapInfo { BeatmapSet = set };
                ReviewTestSetup.Stamp(Beatmap, set.OnlineID, beatmapId, md5);
            }

            /// <summary>
            /// An editor opened on <paramref name="beatmap"/> as it is (a review copy's difficulty, or the same difficulty again).
            /// </summary>
            public EditorStandIn(BeatmapInfo beatmap)
            {
                Beatmap = beatmap;
            }

            public BeatmapInfo ReviewBeatmap => Beatmap;

            public BeatmapSetInfo ReviewBeatmapSet => Beatmap.BeatmapSet!;

            public BeatmapInfo? ReviewComparedBeatmap { get; set; }

            public bool HasUnsavedChanges { get; set; }

            public void CommitPendingText()
            {
            }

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

            public void ExitWithoutSaving(Action onExited)
            {
                ExitsWithoutSaving++;
                HasUnsavedChanges = false;
                onExited();
            }

            public string? EncodeCurrentState() => HasUnsavedChanges ? Edits : null;

            /// <summary>The times the session took the editor to (null for none).</summary>
            public readonly List<double?> Shown = new List<double?>();

            public void ShowFlags(double? time) => Shown.Add(time);

            /// <summary>The difficulties the session took the editor to for their flags, and the times.</summary>
            public readonly List<(BeatmapInfo, double?)> SwitchesToFlags = new List<(BeatmapInfo, double?)>();

            public void SwitchToFlags(BeatmapInfo target, double? time) => SwitchesToFlags.Add((target, time));

            public void ApplyUnsavedState(string encoded)
            {
                Applied.Add(encoded);
                HasUnsavedChanges = true;
            }

            public void SwitchWithoutSaving(BeatmapInfo target)
            {
                Switches.Add(target);
                HasUnsavedChanges = false;
            }

            /// <summary>
            /// What <see cref="CreateReviewChangeConverter"/> gives.
            /// </summary>
            public IReviewChangeConverter? Converter;

            public IReviewChangeConverter? CreateReviewChangeConverter() => Converter;
        }

        /// <summary>
        /// Stands in for the ruleset's converter: gives <see cref="Result"/>, and keeps what it was asked.
        /// </summary>
        private class FakeConverter : IReviewChangeConverter
        {
            public ReviewChangeResult Result = ReviewChangeResult.None;

            /// <summary>
            /// What the last conversion compared. Written off the update thread, read once the session has the answer.
            /// </summary>
            public volatile ReviewChangeInput? Input;

            public ReviewChangeResult Convert(ReviewChangeInput input, CancellationToken cancellationToken = default)
            {
                Input = input;
                return Result;
            }

            public IReadOnlyList<VersionChange> Compare(IReadOnlyList<ReviewChangeDifficulty> difficulties, CancellationToken cancellationToken = default) => Array.Empty<VersionChange>();

            public double? TimeOf(APIMapReviewFlag flag, IBeatmap openMap) => null;

            /// <summary>What a search for the same mistake finds, and what the last one was given. Written off the update thread.</summary>
            public ReviewRepeats? Repeats;

            public volatile IReadOnlyList<ReviewChangeDifficulty>? Searched;
            public volatile IReadOnlyList<APIMapReviewFlag>? SearchedSaid;

            public ReviewRepeats? FindRepeats(APIMapReviewFlag flag, IReadOnlyList<ReviewChangeDifficulty> difficulties, IReadOnlyList<APIMapReviewFlag> said, CancellationToken cancellationToken = default)
            {
                SearchedSaid = said;
                Searched = difficulties;
                return Repeats;
            }

            public IReadOnlyList<VersionPreviewLine> LinesOf(string chart) => Array.Empty<VersionPreviewLine>();
        }

        /// <summary>
        /// Stands in for the review copy source: records what it is asked, and hands over a copy when the test says it is ready.
        /// </summary>
        private class FakeCopySource : IReviewCopySource
        {
            public readonly Bindable<ReviewCopyState> StateBindable = new Bindable<ReviewCopyState>(ReviewCopyState.IDLE);

            public IBindable<ReviewCopyState> State => StateBindable;

            public ReviewCopy? Copy { get; private set; }

            public readonly List<APIMapReviewList> Requests = new List<APIMapReviewList>();

            public readonly List<long> Forgotten = new List<long>();

            public int Sweeps;
            public int Cancels;
            public bool Disposed;

            private Action<ReviewCopy>? pending;

            public void Ensure(APIMapReviewList listing, Action<ReviewCopy>? onReady = null)
            {
                Requests.Add(listing);
                pending = onReady;
                StateBindable.Value = ReviewCopyState.Fetching();
            }

            /// <summary>
            /// The copy of <paramref name="listing"/>'s upload is made, and the newest request hears of it.
            /// </summary>
            public ReviewCopy Ready(APIMapReviewList listing)
            {
                var copy = CopyOf(listing);

                Copy = copy;
                StateBindable.Value = ReviewCopyState.IDLE;

                var ready = pending;
                pending = null;
                ready?.Invoke(copy);

                return copy;
            }

            public void Cancel()
            {
                // Unlike the real source, this one can still deliver after a cancel, so the session's own check is what is tested.
                Cancels++;
                StateBindable.Value = ReviewCopyState.IDLE;
            }

            public void Forget(long setId) => Forgotten.Add(setId);

            public void SweepStale() => Sweeps++;

            public void Dispose() => Disposed = true;

            /// <summary>
            /// A review copy of <paramref name="listing"/>'s upload, as the builder would make it: its difficulties carry the
            /// upload's ids and checksums, in a set of their own.
            /// </summary>
            public static ReviewCopy CopyOf(APIMapReviewList listing)
            {
                var set = new BeatmapSetInfo { OnlineID = (int)listing.SetId, Protected = true };
                var difficulties = new List<ReviewCopyDifficulty>();

                foreach (var live in listing.Beatmaps)
                {
                    var beatmap = new BeatmapInfo
                    {
                        BeatmapSet = set,
                        OnlineID = (int)live.Id,
                        MD5Hash = live.Checksum,
                        DifficultyName = live.Version,
                    };

                    set.Beatmaps.Add(beatmap);
                    difficulties.Add(new ReviewCopyDifficulty(beatmap, live.Id, $@"{live.Version}.osu", live.Checksum, string.Empty, Array.Empty<byte>()));
                }

                return new ReviewCopy(listing.SetId, listing.VersionNo, set, difficulties, Array.Empty<ReviewCopyFileRecord>());
            }
        }
    }
}
