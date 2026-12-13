// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using System.Net;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The editor's review button and the tray it opens, driven as a reviewer and as the owner: the tray is hosted by
    /// the editor itself (the game has no outer popover container to fall back on), the button keeps its place when
    /// the mode tabs hide, and each row and button does what it says through the review session.
    /// </summary>
    public partial class TestSceneEditorReviewTray : EditorTestScene
    {
        private ReviewTestSetup server = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [Resolved]
        private Storage storage { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>(),
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Review tray";

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Granularity = TimingGranularity.Line,
                Line = new LyricLine
                {
                    RawText = "hello world",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 3000,
                    Units = new[] { new TimedUnit { Text = "hello world", StartTime = 1000, EndTime = 3000 } },
                },
            });

            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        public override void SetUpSteps()
        {
            AddStep("serve reviews as a reviewer gets them", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                server = new ReviewTestSetup();
                server.Install(dummyApi);

                ReviewTestSetup.ClearUnsentFlags(storage);
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
        }

        [Test]
        public void TestTrayIsHostedByTheEditor()
        {
            AddAssert("the button's popover container is the editor's own", () =>
            {
                var container = button().FindClosestParent<PopoverContainer>();
                return container != null && Editor.ChildrenOfType<PopoverContainer>().Contains(container) && container.FindClosestParent<EditorScreen>() == null;
            });

            openTray();
            AddAssert("the tray is inside the editor", () => tray(), () => Is.Not.Null);
        }

        [Test]
        public void TestTabsAndButtonStayWhilePlacing()
        {
            Vector2 before = Vector2.Zero;

            AddStep("note where the button is", () => before = button().ScreenSpaceDrawQuad.TopRight);
            AddStep("start placing", () => ReviewSession.StartPlacing());
            AddAssert("tabs shown", () => Editor.ChildrenOfType<EditorScreenSwitcherControl>().Single().Alpha, () => Is.EqualTo(1));
            AddAssert("the button did not move", () => button().ScreenSpaceDrawQuad.TopRight, () => Is.EqualTo(before));
            AddAssert("the tabs take input", () =>
            {
                var tabs = Editor.ChildrenOfType<EditorScreenSwitcherControl>().Single();
                return tabs.PropagatePositionalInputSubTree && tabs.PropagateNonPositionalInputSubTree;
            });

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddAssert("the button still did not move", () => button().ScreenSpaceDrawQuad.TopRight, () => Is.EqualTo(before));
        }

        [Test]
        public void TestReviewerStartsSubmitsAndDeletes()
        {
            openTray();
            AddAssert("other people's review listed for this version", () => rowSections(), () => Is.EqualTo(new[] { (501L, ReviewTraySection.ThisVersion) }));
            AddAssert("no owner or moderator actions on it", () => row(501).Buttons, () => Is.Empty);

            clickTrayButton("start a review", EditorReviewStrings.StartReview);
            AddAssert("placing", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Placing));
            AddUntilStep("tray closed", () => tray(), () => Is.Null);

            openTray();
            AddUntilStep("nothing to submit yet", () => hasTrayButton(EditorReviewStrings.SubmitReview, enabled: false));
            AddStep("place a flag", () => ReviewSession.AddDraft(ReviewTestSetup.CreateDraft()));
            AddUntilStep("submit offered", () => hasTrayButton(EditorReviewStrings.SubmitReview, enabled: true));
            clickTrayButton("submit", EditorReviewStrings.SubmitReview);
            AddUntilStep("sent", () => ReviewSession.UnsentCount, () => Is.Zero);
            AddAssert("one submission", () => server.RequestsOf<SubmitMapReviewRequest>().Count(), () => Is.EqualTo(1));
            AddAssert("own review not listed among the others", () => rowSections().Select(r => r.id), () => Is.EqualTo(new[] { 501L }));

            clickTrayButton("delete my review", EditorReviewStrings.DeleteMyReview);
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DeleteReviewDialog);
            AddAssert("nothing deleted yet", () => server.RequestsOf<DeleteMapReviewRequest>(), () => Is.Empty);
            AddStep("confirm", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("own review deleted", () => server.RequestsOf<DeleteMapReviewRequest>().Select(r => r.ReviewId), () => Is.EqualTo(new[] { 800L }));

            clickTrayButton("stop reviewing", EditorReviewStrings.StopReviewing);
            AddAssert("unlocked", () => !ReviewSession.Locked.Value);
        }

        [Test]
        public void TestSelectingAReviewShowsItOnCompose()
        {
            AddStep("go to setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup shown", () => Editor.ChildrenOfType<SetupScreen>().Any(s => s.IsLoaded));

            openTray();
            AddStep("pick the review", () => row(501).TriggerClick());
            AddAssert("viewing it", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == 501);
            AddAssert("on compose", () => Editor.Mode.Value, () => Is.EqualTo(EditorScreenMode.Compose));
            AddUntilStep("tray closed", () => tray(), () => Is.Null);

            openTray();
            AddStep("pick it again", () => row(501).TriggerClick());
            AddAssert("no review shown", () => ReviewSession.Mode.Value == ReviewSessionMode.None && ReviewSession.Selected == null);
        }

        [Test]
        public void TestBlockersOfferTheirRemedy()
        {
            AddStep("leave an unsaved change", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single(), 0, 1600));

            openTray();
            AddAssert("says why", () => messages(), () => Does.Contain(EditorReviewStrings.NeedsMapAsUploaded.ToString()));
            AddAssert("no start", () => !hasTrayButton(EditorReviewStrings.StartReview));

            clickTrayButton("discard changes and review", EditorReviewStrings.DiscardChangesAndReview);
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DiscardUnsavedChangesDialog);
            AddStep("forget the changes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("placing on a fresh editor", () => Editor.ReadyForUse && ReviewSession.Mode.Value == ReviewSessionMode.Placing);

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddStep("upload a newer version", () => server.List.Beatmaps[0].Checksum = ReviewTestSetup.OTHER_MD5);

            openTray();
            AddUntilStep("says the copy is out of date", () => messages(), () => Does.Contain(EditorReviewStrings.OutOfDate.ToString()));
            AddAssert("and that updating replaces it", () => messages(), () => Does.Contain(EditorReviewStrings.UpdateMapReplacesChanges.ToString()));
            AddAssert("update offered", () => hasTrayButton(EditorReviewStrings.UpdateMap) && !hasTrayButton(EditorReviewStrings.StartReview));
        }

        [Test]
        public void TestNotReviewableListsReadOnlyAndKeepsUnsentFlags()
        {
            AddStep("place a flag and stop", () =>
            {
                ReviewSession.StartPlacing();
                ReviewSession.AddDraft(ReviewTestSetup.CreateDraft());
                ReviewSession.StopPlacing();
            });
            AddStep("the map leaves review", () => server.List.Reviewable = false);

            openTray();
            AddUntilStep("says so", () => messages(), () => Does.Contain(EditorReviewStrings.NotReviewable.ToString()));
            AddAssert("the unsent flag is kept", () => messages(), () => Does.Contain(EditorReviewStrings.UnsentKept.ToString()));
            AddAssert("nothing starts or sends", () => !hasTrayButton(EditorReviewStrings.StartReview) && !hasTrayButton(EditorReviewStrings.ContinueReview)
                                                       && !hasTrayButton(EditorReviewStrings.SubmitReview));
            AddAssert("reviews still listed", () => rowSections().Select(r => r.id), () => Is.EqualTo(new[] { 501L }));
            AddAssert("draft still held", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
        }

        [Test]
        public void TestOwnerHidesAndUnhides()
        {
            AddStep("serve the listing as the owner gets it", () =>
            {
                server.List = ReviewTestSetup.OwnerList();
                ReviewSession.Refresh();
            });
            AddUntilStep("the owner", () => ReviewSession.IsOwner);

            openTray();
            AddAssert("no review of their own to write", () => !hasTrayButton(EditorReviewStrings.StartReview) && !messages().Contains(EditorReviewStrings.YourReview.ToString()));
            AddAssert("both reviews listed", () => rowSections(), () => Is.EqualTo(new[] { (501L, ReviewTraySection.ThisVersion), (502L, ReviewTraySection.ThisVersion) }));
            AddAssert("hide on each, no delete without moderation", () => rowButtons(501).Concat(rowButtons(502)),
                () => Is.EqualTo(new[] { EditorReviewStrings.HideReview.ToString(), EditorReviewStrings.HideReview.ToString() }));

            AddStep("hide the first", () => row(501).Buttons.Single().TriggerClick());
            AddUntilStep("sent", () => server.RequestsOf<HideMapReviewRequest>().Select(r => (r.ReviewId, r.Hidden)), () => Is.EqualTo(new[] { (501L, true) }));
            AddUntilStep("only the second listed openly", () => rowSections(), () => Is.EqualTo(new[] { (502L, ReviewTraySection.ThisVersion) }));

            AddStep("expand hidden", () => tray()!.ChildrenOfType<ReviewTrayPopover.SectionToggle>().Single().TriggerClick());
            AddUntilStep("the first is under hidden", () => rowSections(), () => Is.EqualTo(new[] { (502L, ReviewTraySection.ThisVersion), (501L, ReviewTraySection.Hidden) }));
            AddAssert("with unhide", () => rowButtons(501), () => Is.EqualTo(new[] { EditorReviewStrings.UnhideReview.ToString() }));

            AddStep("unhide it", () => row(501).Buttons.Single().TriggerClick());
            AddUntilStep("back with the others", () => rowSections().OrderBy(r => r.id),
                () => Is.EqualTo(new[] { (501L, ReviewTraySection.ThisVersion), (502L, ReviewTraySection.ThisVersion) }));
        }

        [Test]
        public void TestModeratorDeletesOtherReviews()
        {
            AddStep("serve the listing to a moderator", () =>
            {
                server.List.CanModerate = true;
                ReviewSession.Refresh();
            });
            AddUntilStep("can moderate", () => ReviewSession.CanModerate);

            openTray();
            AddAssert("delete offered on the other review", () => rowButtons(501), () => Is.EqualTo(new[] { EditorReviewStrings.DeleteReview.ToString() }));

            AddStep("delete it", () => row(501).Buttons.Single().TriggerClick());
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DeleteReviewDialog);
            AddStep("confirm", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("deleted", () => server.RequestsOf<DeleteMapReviewRequest>().Select(r => r.ReviewId), () => Is.EqualTo(new[] { 501L }));
            AddUntilStep("gone from the tray", () => messages(), () => Does.Contain(EditorReviewStrings.NoReviewsYet.ToString()));
        }

        [Test]
        public void TestFlagsForAnOlderVersionAreReportedOnce()
        {
            AddStep("place a flag and stop", () =>
            {
                ReviewSession.StartPlacing();
                ReviewSession.AddDraft(ReviewTestSetup.CreateDraft());
                ReviewSession.StopPlacing();
            });
            AddStep("a new version is uploaded", () => server.List.VersionNo = ReviewTestSetup.ROUND + 1);

            openTray();
            AddUntilStep("says the flag was removed", () => messages(), () => Does.Contain(EditorReviewStrings.DiscardedDrafts(1).ToString()));
            AddAssert("nothing unsent", () => ReviewSession.UnsentCount, () => Is.Zero);

            closeTray();
            openTray();
            AddAssert("said only once", () => messages(), () => Does.Not.Contain(EditorReviewStrings.DiscardedDrafts(1).ToString()));
        }

        [Test]
        public void TestLoadingThenFailure()
        {
            const string refusal = @"The review service is down.";

            AddStep("hold the listing", () => server.HoldListings = true);

            openTray(waitForListing: false);
            AddUntilStep("says it is loading", () => messages(), () => Does.Contain(EditorReviewStrings.LoadingReviews.ToString()));
            AddAssert("nothing starts while loading", () => !hasTrayButton(EditorReviewStrings.StartReview));

            AddStep("the server refuses the listing", () =>
            {
                server.Refuse = r => r is GetMapReviewsRequest ? ReviewTestSetup.Refusal(HttpStatusCode.InternalServerError, refusal) : null;
                server.ReleaseHeld();
            });
            AddUntilStep("says why", () => messages(), () => Does.Contain(refusal));
            AddAssert("no longer loading", () => messages(), () => Does.Not.Contain(EditorReviewStrings.LoadingReviews.ToString()));
        }

        [Test]
        public void TestEarlierVersionsStartCollapsed()
        {
            AddStep("serve a review of an older version", () =>
            {
                var older = ReviewTestSetup.CreateReview(601, ReviewTestSetup.OTHER_REVIEWER_ID + 2, ReviewTestSetup.CreateFlag(9101));
                older.VersionNo = ReviewTestSetup.ROUND - 1;
                older.Current = false;
                server.List.Reviews.Add(older);
            });

            openTray();
            AddAssert("only this version's review shows", () => rowSections(), () => Is.EqualTo(new[] { (501L, ReviewTraySection.ThisVersion) }));

            AddStep("expand earlier versions", () => tray()!.ChildrenOfType<ReviewTrayPopover.SectionToggle>().Single().TriggerClick());
            AddUntilStep("the older review is under earlier versions", () => rowSections(),
                () => Is.EqualTo(new[] { (501L, ReviewTraySection.ThisVersion), (601L, ReviewTraySection.EarlierVersions) }));

            AddStep("collapse it again", () => tray()!.ChildrenOfType<ReviewTrayPopover.SectionToggle>().Single().TriggerClick());
            AddUntilStep("hidden again", () => rowSections(), () => Is.EqualTo(new[] { (501L, ReviewTraySection.ThisVersion) }));
        }

        [Test]
        public void TestSignedOutIsAskedToSignIn()
        {
            AddStep("sign out", () => dummyApi.Logout());

            openTray();
            AddUntilStep("asked to sign in", () => messages(), () => Does.Contain(EditorReviewStrings.SignInToSeeReviews.ToString()));
            AddAssert("nothing listed", () => rowSections(), () => Is.Empty);
        }

        private EditorReviewButton button() => Editor.ChildrenOfType<EditorReviewButton>().Single();

        private ReviewTrayPopover? tray() => Editor.ChildrenOfType<ReviewTrayPopover>().SingleOrDefault(t => t.State.Value == Visibility.Visible);

        private void openTray(bool waitForListing = true)
        {
            clickButton();

            if (waitForListing)
                AddUntilStep("tray open and the listing read", () => tray()?.IsLoaded == true && ReviewSession.FetchState.Value != ReviewFetchState.Loading && tray()!.UpToDate);
            else
                AddUntilStep("tray open", () => tray()?.IsLoaded == true && tray()!.UpToDate);
        }

        private void closeTray()
        {
            AddStep("close the tray", () => InputManager.Key(Key.Escape));
            AddUntilStep("tray closed", () => tray(), () => Is.Null);
        }

        private void clickButton()
        {
            AddStep("click the review button", () =>
            {
                InputManager.MoveMouseTo(button());
                InputManager.Click(MouseButton.Left);
            });
        }

        private IEnumerable<string> messages() => tray()?.Messages.Select(m => m.ToString()) ?? Enumerable.Empty<string>();

        private IEnumerable<RoundedButton> trayButtons() => tray()?.ChildrenOfType<RoundedButton>().Where(b => b.FindClosestParent<ReviewTrayRow>() == null) ?? Enumerable.Empty<RoundedButton>();

        private void clickTrayButton(string description, LocalisableString text)
        {
            AddUntilStep($"{text} offered", () => hasTrayButton(text));
            AddStep(description, () => trayButton(text).TriggerClick());
        }

        private bool hasTrayButton(LocalisableString text, bool? enabled = null) =>
            trayButtons().Any(b => b.Text.ToString() == text.ToString() && (enabled == null || b.Enabled.Value == enabled));

        private RoundedButton trayButton(LocalisableString text) => trayButtons().Single(b => b.Text.ToString() == text.ToString());

        private IEnumerable<(long id, ReviewTraySection section)> rowSections() =>
            tray()?.ChildrenOfType<ReviewTrayRow>().Select(r => (r.Review.Id, r.Section)).ToArray() ?? Enumerable.Empty<(long, ReviewTraySection)>();

        private ReviewTrayRow row(long id) => tray()!.ChildrenOfType<ReviewTrayRow>().Single(r => r.Review.Id == id);

        private IEnumerable<string> rowButtons(long id) => row(id).Buttons.Select(b => b.Text.ToString()).ToArray();
    }
}
