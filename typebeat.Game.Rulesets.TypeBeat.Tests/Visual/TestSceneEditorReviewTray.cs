// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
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
using osu.Framework.Screens;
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
using typebeat.Game.Screens.Select;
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
        private const long own_review_id = 700;
        private const long own_older_review_id = 701;

        /// <summary>
        /// What the local player's own reviews are called in the tray: <see cref="ReviewTestSetup.CreateReview"/> names its author after their id.
        /// </summary>
        private static readonly string ownName = EditorReviewStrings.OwnReviewAuthor($@"player {DummyAPIAccess.DUMMY_USER_ID}").ToString();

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

                ReviewTestSetup.ClearReviewFiles(storage);
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
        }

        [Test]
        public void TestReviewerStartsSubmitsAndDeletes()
        {
            openTray();
            AddAssert("other people's review listed for this version", () => rowSections(), () => Is.EqualTo(new[] { (501L, ReviewTraySection.ThisVersion) }));
            AddAssert("no owner or moderator actions on it", () => rowButtons(501), () => Is.EqualTo(new[] { EditorReviewStrings.ShowFlags.ToString() }));
            AddAssert("nor a cross", () => row(501).HideButton, () => Is.Null);
            AddAssert("the copy is the upload: only start, nothing to convert", () => trayButtons().Select(b => b.Text.ToString()),
                () => Is.EqualTo(new[] { EditorReviewStrings.StartReview.ToString() }));

            clickTrayButton("start a review", EditorReviewStrings.StartReview);
            AddAssert("placing", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Placing));
            AddUntilStep("tray closed", () => tray(), () => Is.Null);

            openTray();
            AddUntilStep("nothing to submit yet", () => hasTrayButton(EditorReviewStrings.SubmitReview, enabled: false));
            AddAssert("nothing to convert while placing", () => !hasTrayButton(EditorReviewStrings.ConvertLocalChanges));
            AddStep("place a flag", () => ReviewSession.AddDraft(ReviewTestSetup.CreateDraft()));
            AddUntilStep("submit offered", () => hasTrayButton(EditorReviewStrings.SubmitReview, enabled: true));
            AddAssert("says one is unsent", () => messages(), () => Does.Contain(EditorReviewStrings.UnsentCount(1).ToString()));
            clickTrayButton("submit", EditorReviewStrings.SubmitReview);
            AddUntilStep("sent", () => ReviewSession.UnsentCount, () => Is.Zero);
            AddAssert("one submission", () => server.RequestsOf<SubmitMapReviewRequest>().Count(), () => Is.EqualTo(1));
            AddUntilStep("own review listed with the others", () => rowSections(),
                () => Is.EqualTo(new[] { (800L, ReviewTraySection.ThisVersion), (501L, ReviewTraySection.ThisVersion) }));
            AddAssert("marked as theirs", () => row(800).Author.ToString(), () => Is.EqualTo(ownName));
            AddAssert("and shown, since they place on it", () => row(800).Selected);
            AddAssert("no unsent line once all is sent", () => messages(), () => Does.Not.Contain(EditorReviewStrings.UnsentCount(1).ToString()));
            AddAssert("no actions on their own row, whose flags show while placing", () => row(800).Buttons, () => Is.Empty);

            clickTrayButton("delete my review", EditorReviewStrings.DeleteMyReview);
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DeleteReviewDialog);
            AddAssert("nothing deleted yet", () => server.RequestsOf<DeleteMapReviewRequest>(), () => Is.Empty);
            AddStep("confirm", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("own review deleted", () => server.RequestsOf<DeleteMapReviewRequest>().Select(r => r.ReviewId), () => Is.EqualTo(new[] { 800L }));
            AddUntilStep("and gone from the list", () => rowSections().Select(r => r.id), () => Is.EqualTo(new[] { 501L }));

            clickTrayButton("stop reviewing", EditorReviewStrings.StopReviewing);
            AddAssert("unlocked", () => !ReviewSession.Locked.Value);
        }

        [Test]
        public void TestSelectingAReviewShowsItOnCompose()
        {
            AddStep("go to setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup shown", () => Editor.ChildrenOfType<SetupScreen>().Any(s => s.IsLoaded));

            openTray();
            AddStep("click the review", () =>
            {
                InputManager.MoveMouseTo(row(501));
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("viewing it", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == 501);
            AddAssert("on compose", () => Editor.Mode.Value, () => Is.EqualTo(EditorScreenMode.Compose));
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any(s => s.IsLoaded));
            AddUntilStep("the tray stays open, marking it", () => tray()?.UpToDate == true && row(501).Selected);

            AddStep("pick it again", () => row(501).TriggerClick());
            AddAssert("no review shown", () => ReviewSession.Mode.Value == ReviewSessionMode.None && ReviewSession.Selected == null);
        }

        [Test]
        public void TestTheButtonShowsAndHidesFlags()
        {
            double firstFlag() => server.List.Reviews.Single(r => r.Id == 501).Flags.Min(f => f.AnchorMs)!.Value;

            AddStep("start away from the flags", () => EditorClock.Seek(firstFlag() + 1000));

            openTray();
            clickFlagsButton(EditorReviewStrings.ShowFlags);
            AddAssert("viewing it", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == 501);
            AddUntilStep("at its first flag", () => EditorClock.CurrentTime, () => Is.EqualTo(firstFlag()).Within(1));

            clickFlagsButton(EditorReviewStrings.HideFlags);
            AddAssert("no review shown", () => ReviewSession.Mode.Value == ReviewSessionMode.None && ReviewSession.Selected == null);
            AddUntilStep("offers to show them again", () => rowButtons(501), () => Is.EqualTo(new[] { EditorReviewStrings.ShowFlags.ToString() }));

            void clickFlagsButton(LocalisableString text)
            {
                AddUntilStep($"{text} on the row", () => tray()?.UpToDate == true && rowButtons(501).SequenceEqual(new[] { text.ToString() }));
                AddStep("click it", () =>
                {
                    InputManager.MoveMouseTo(row(501).Buttons.Single());
                    InputManager.Click(MouseButton.Left);
                });
            }
        }

        [Test]
        public void TestReviewerSeesTheirReviewAmongTheOthers()
        {
            AddStep("the player has reviewed this version and an older one", () =>
            {
                var older = ReviewTestSetup.CreateReview(own_older_review_id, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9202));
                older.VersionNo = ReviewTestSetup.ROUND - 1;
                older.Current = false;

                server.List.Reviews.Insert(0, ReviewTestSetup.CreateReview(own_review_id, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9201)));
                server.List.Reviews.Add(older);
            });

            openTray();
            AddAssert("theirs is a row beside the other reviewer's", () => rowSections(),
                () => Is.EqualTo(new[] { (own_review_id, ReviewTraySection.ThisVersion), (501L, ReviewTraySection.ThisVersion) }));
            AddAssert("marked as theirs", () => row(own_review_id).Author.ToString(), () => Is.EqualTo(ownName));
            AddAssert("the other is not", () => row(501).Author.ToString(), () => Is.EqualTo($@"player {ReviewTestSetup.OTHER_REVIEWER_ID}"));
            AddAssert("their block offers to continue or delete", () => hasTrayButton(EditorReviewStrings.ContinueReview) && hasTrayButton(EditorReviewStrings.DeleteMyReview));
            AddAssert("and repeats nothing the row says", () => messages(),
                () => Is.EqualTo(new[] { EditorReviewStrings.YourReview.ToString(), EditorReviewStrings.ThisVersion.ToString() }));

            AddStep("expand earlier versions", () => tray()!.ChildrenOfType<ReviewTrayPopover.SectionToggle>().Single().TriggerClick());
            AddUntilStep("their older review is under earlier versions", () => rowSections(), () => Is.EqualTo(new[]
            {
                (own_review_id, ReviewTraySection.ThisVersion), (501L, ReviewTraySection.ThisVersion), (own_older_review_id, ReviewTraySection.EarlierVersions)
            }));
            AddAssert("marked as theirs too", () => row(own_older_review_id).Author.ToString(), () => Is.EqualTo(ownName));

            AddStep("open the other reviewer's review", () => row(501).TriggerClick());
            AddAssert("viewing it", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == 501);
            AddUntilStep("the tray stays open with earlier versions still expanded", () => tray()?.UpToDate == true && rowSections().Contains((own_older_review_id, ReviewTraySection.EarlierVersions)));

            AddStep("open their older one", () => row(own_older_review_id).TriggerClick());
            AddAssert("viewing it", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == own_older_review_id);
            AddUntilStep("the tray is still open", () => tray()?.UpToDate == true && row(own_older_review_id).Selected);

            AddStep("open their own", () => row(own_review_id).TriggerClick());
            AddAssert("viewing it, read-only", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == own_review_id
                                                     && !ReviewSession.Locked.Value);
        }

        [Test]
        public void TestPickingOwnReviewWhilePlacingKeepsPlacing()
        {
            AddStep("the player has reviewed this version", () =>
                server.List.Reviews.Insert(0, ReviewTestSetup.CreateReview(own_review_id, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9201))));

            openTray();
            clickTrayButton("continue", EditorReviewStrings.ContinueReview);
            AddAssert("placing", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Placing));
            AddUntilStep("tray closed", () => tray(), () => Is.Null);

            openTray();
            AddAssert("their review shows as the one shown", () => row(own_review_id).Selected && !row(501).Selected);
            AddStep("pick their own review", () => row(own_review_id).TriggerClick());
            AddUntilStep("tray closed", () => tray(), () => Is.Null);
            AddAssert("still placing on it", () => ReviewSession.Mode.Value == ReviewSessionMode.Placing && ReviewSession.Selected?.Id == own_review_id
                                                    && ReviewSession.Locked.Value);

            openTray();
            AddStep("pick the other reviewer's review", () => row(501).TriggerClick());
            AddAssert("viewing it instead", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == 501
                                                  && !ReviewSession.Locked.Value);
        }

        [Test]
        public void TestOwnerSeesTheSameListWithoutTheBlock()
        {
            var listed = new[] { (501L, ReviewTraySection.ThisVersion), (502L, ReviewTraySection.ThisVersion) };

            AddStep("serve someone else's map with two reviews", () => server.List = ReviewTestSetup.OwnerList(ReviewTestSetup.OWNER_ID));

            openTray();
            AddAssert("a reviewer sees both", () => rowSections(), () => Is.EqualTo(listed));
            AddAssert("without hide", () => row(501).HideButton == null && row(502).HideButton == null);
            AddAssert("under their own block", () => hasTrayButton(EditorReviewStrings.StartReview));
            AddAssert("with its heading", () => messages(), () => Does.Contain(EditorReviewStrings.YourReview.ToString()));

            closeTray();
            AddStep("the same map, now theirs", () => server.List.OwnerId = DummyAPIAccess.DUMMY_USER_ID);

            openTray();
            AddUntilStep("the owner", () => ReviewSession.IsOwner);
            AddAssert("the owner sees the same rows", () => rowSections(), () => Is.EqualTo(listed));
            AddAssert("with hide", () => row(501).HideButton != null && row(502).HideButton != null);
            AddAssert("and no block to start or continue one", () => trayButtons(), () => Is.Empty);
            AddAssert("nor its heading", () => messages(), () => Does.Not.Contain(EditorReviewStrings.YourReview.ToString()));

            AddStep("open a review", () => row(502).TriggerClick());
            AddAssert("viewing it", () => ReviewSession.Mode.Value == ReviewSessionMode.Viewing && ReviewSession.Selected?.Id == 502);
        }

        [Test]
        public void TestUnsavedChangesOfferStartAndDiscard()
        {
            AddStep("leave an unsaved change", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 1600));

            openTray();
            AddAssert("says the copy differs", () => messages(), () => Does.Contain(EditorReviewStrings.LocalCopyDiffers.ToString()));
            AddAssert("start, convert, then discard", () => trayButtons().Select(b => b.Text.ToString()), () => Is.EqualTo(startConvertDiscard));

            clickTrayButton("discard changes", EditorReviewStrings.DiscardChanges);
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DiscardUnsavedChangesDialog);
            AddStep("forget the changes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("placing on a fresh editor", () => Editor.ReadyForUse && ReviewSession.Mode.Value == ReviewSessionMode.Placing);
            AddAssert("without the change", () => line().Line.Units[0].StartTime, () => Is.EqualTo(1000));

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddAssert("nothing comes back", () => line().Line.Units[0].StartTime == 1000 && !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestStartingWithUnsavedChangesHoldsThemUntilStopping()
        {
            TestEditor first = null!;

            // A text change: it survives the encoding the undo history (and so the held edits) keeps, as a word's time on
            // this line-timed map would not.
            AddStep("leave an unsaved change", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(), "hello there"));

            openTray();
            AddStep("note the editor", () => first = Editor);
            clickTrayButton("start a review", EditorReviewStrings.StartReview);
            AddUntilStep("placing on a fresh editor", () => Editor != first && Editor.ReadyForUse && ReviewSession.Mode.Value == ReviewSessionMode.Placing);
            AddAssert("without asking", () => DialogOverlay.CurrentDialog, () => Is.Null);
            AddAssert("the map as uploaded", () => line().Line.RawText == "hello world" && !Editor.HasUnsavedChanges);

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddAssert("the change is back, unsaved", () => line().Line.RawText == "hello there" && Editor.HasUnsavedChanges);
            AddStep("undo once", () => Editor.Undo());
            AddAssert("back to the map as saved", () => line().Line.RawText == "hello world" && !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestConvertWaitsForASubmissionInFlight()
        {
            AddStep("leave an unsaved change", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(), "hello there"));

            openTray();
            clickTrayButton("start a review", EditorReviewStrings.StartReview);
            AddUntilStep("placing", () => Editor.ReadyForUse && ReviewSession.Mode.Value == ReviewSessionMode.Placing);
            AddUntilStep("tray closed", () => tray(), () => Is.Null);

            AddStep("place a flag", () => ReviewSession.AddDraft(ReviewTestSetup.CreateDraft()));
            AddStep("send it, its answer held", () =>
            {
                server.HoldWrites = true;
                ReviewSession.Submit();
            });
            AddAssert("sending", () => ReviewSession.IsBusy.Value);
            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddUntilStep("the change is back", () => line().Line.RawText == "hello there" && Editor.HasUnsavedChanges);

            // Its answer is what moves the flag into the sent review, so converting now could write it again.
            openTray();
            AddAssert("convert offered, but not while sending", () => hasTrayButton(EditorReviewStrings.ConvertLocalChanges, enabled: false));

            AddStep("answer", () => server.ReleaseHeld());
            AddUntilStep("sent", () => !ReviewSession.IsBusy.Value && ReviewSession.UnsentCount == 0);
            AddUntilStep("convert offered again", () => hasTrayButton(EditorReviewStrings.ConvertLocalChanges, enabled: true));
        }

        [Test]
        public void TestSavedChangesFetchTheUploadAndAskBeforeDiscarding()
        {
            const string refusal = @"The download is not available.";

            AddStep("save a change", () => EditorBeatmap.BeatmapInfo.MD5Hash = ReviewTestSetup.OTHER_MD5);

            openTray();
            AddAssert("says the copy differs", () => messages(), () => Does.Contain(EditorReviewStrings.LocalCopyDiffers.ToString()));
            AddAssert("start, convert, then discard", () => trayButtons().Select(b => b.Text.ToString()), () => Is.EqualTo(startConvertDiscard));
            AddAssert("an edit of the current upload converts without asking", () => messages(),
                () => Does.Not.Contain(EditorReviewStrings.ChangesFromOlderVersion(ReviewTestSetup.ROUND).ToString()));

            // The dummy server never answers the package download, so it stays in flight.
            clickTrayButton("start a review", EditorReviewStrings.StartReview);
            AddUntilStep("says the upload is being fetched", () => messages(), () => Does.Contain(EditorReviewStrings.FetchingUploadedMap.ToString()));
            AddAssert("the tray stays open, with cancel", () => tray() != null && hasTrayButton(EditorReviewStrings.CancelFetch));
            AddAssert("nothing else meanwhile", () => !hasTrayButton(EditorReviewStrings.StartReview) && !hasTrayButton(EditorReviewStrings.DiscardChanges, enabled: true)
                                                      && !hasTrayButton(EditorReviewStrings.ConvertLocalChanges, enabled: true));
            clickTrayButton("cancel", EditorReviewStrings.CancelFetch);
            AddUntilStep("start offered again", () => hasTrayButton(EditorReviewStrings.StartReview));
            AddAssert("still on the own copy, not placing", () => ReviewSession.Mode.Value == ReviewSessionMode.None && !ReviewSession.OnReviewCopy);

            AddStep("the download fails", () => server.Install(dummyApi, request =>
            {
                if (request is not DownloadBeatmapSetRequest download)
                    return false;

                download.TriggerFailure(ReviewTestSetup.Refusal(HttpStatusCode.ServiceUnavailable, refusal));
                return true;
            }));
            clickTrayButton("start a review", EditorReviewStrings.StartReview);
            AddUntilStep("says why", () => messages(), () => Does.Contain(refusal));
            AddAssert("offers to try again", () => hasTrayButton(EditorReviewStrings.TryAgain));

            // Confirming leaves the editor and downloads the update through the game's downloader (the session's tests cover
            // that); here it is only asked and declined.
            clickTrayButton("discard changes", EditorReviewStrings.DiscardChanges);
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DiscardLocalChangesDialog);
            AddStep("decline", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());
            AddAssert("still in the editor, as it was", () => Editor.IsCurrentScreen() && ReviewSession.LocalCopy == ReviewLocalCopy.Changed);
        }

        [Test]
        public void TestAnOlderVersionOffersStartAndUpdate()
        {
            AddStep("upload a newer version", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = ReviewTestSetup.OTHER_MD5;
            });

            openTray();
            AddUntilStep("says the copy is the version before", () => messages(), () => Does.Contain(EditorReviewStrings.OlderVersion.ToString()));
            AddAssert("start, then update my copy, and nothing to discard or convert", () => trayButtons().Select(b => b.Text.ToString()),
                () => Is.EqualTo(new[] { EditorReviewStrings.StartReview.ToString(), EditorReviewStrings.UpdateMyCopy.ToString() }));
        }

        [Test]
        public void TestUpdatingAsksFirstWhenEditsAreHeld()
        {
            AddStep("upload a newer version", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = ReviewTestSetup.OTHER_MD5;
            });
            AddStep("edits held from an earlier review", () =>
            {
                EditorBeatmap.BeatmapInfo.DifficultyName = @"Normal";
                new ReviewHeldEditsStore(storage).Save(new ReviewHeldEdits(EditorBeatmap.BeatmapInfo.ID, ReviewTestSetup.MD5, @"held"));
            });

            openTray();
            clickTrayButton("update my copy", EditorReviewStrings.UpdateMyCopy);
            AddUntilStep("asked first, naming the difficulty", () => DialogOverlay.CurrentDialog is UpdateMyCopyDialog dialog
                                                                     && dialog.BodyText.ToString() == EditorReviewStrings.UpdateLosesHeldEdits(@"Normal").ToString());
            AddStep("decline", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());
            AddAssert("still in the editor, the edits still held", () => Editor.IsCurrentScreen() && storage.Exists(ReviewHeldEditsStore.PathFor(EditorBeatmap.BeatmapInfo.ID)));
        }

        [Test]
        public void TestUpdatingAsksFirstWhenThereAreUnsavedChanges()
        {
            AddStep("upload a newer version", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = ReviewTestSetup.OTHER_MD5;
            });
            AddStep("leave an unsaved change", () =>
            {
                EditorBeatmap.BeatmapInfo.DifficultyName = @"Normal";
                TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 1600);
            });

            openTray();
            clickTrayButton("update my copy", EditorReviewStrings.UpdateMyCopy);
            AddUntilStep("told the change is lost, not offered to save it", () => (DialogOverlay.CurrentDialog as UpdateMyCopyDialog)?.BodyText.ToString(),
                () => Is.EqualTo(EditorReviewStrings.UpdateLosesHeldEdits(@"Normal").ToString()));
            AddStep("decline", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());
            AddAssert("still in the editor with the change", () => Editor.IsCurrentScreen() && Editor.HasUnsavedChanges && line().Line.Units[0].StartTime == 1600);

            clickTrayButton("update my copy", EditorReviewStrings.UpdateMyCopy);
            AddUntilStep("asked again", () => DialogOverlay.CurrentDialog is UpdateMyCopyDialog);
            AddStep("update", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("the editor is left", () => Stack.CurrentScreen is not typebeat.Game.Screens.Edit.Editor);
            AddAssert("without another question", () => DialogOverlay.CurrentDialog is not PromptForSaveDialog);
        }

        [Test]
        public void TestUpdatingAsksFirstWhenTheMapHasChangesOfTheirOwn()
        {
            AddStep("upload a newer version", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = ReviewTestSetup.OTHER_MD5;
            });

            // As saving a difficulty charted on someone else's map leaves the set. The upload's own difficulty is unedited.
            AddStep("a difficulty of the player's own", () =>
            {
                var set = EditorBeatmap.BeatmapInfo.BeatmapSet!;
                set.Beatmaps.Add(new BeatmapInfo { BeatmapSet = set, DifficultyName = @"Mine", MD5Hash = @"22222222222222222222222222222222" });
                set.Status = BeatmapOnlineStatus.LocallyModified;
            });

            openTray();
            AddUntilStep("says the copy is the version before", () => messages(), () => Does.Contain(EditorReviewStrings.OlderVersion.ToString()));
            clickTrayButton("update my copy", EditorReviewStrings.UpdateMyCopy);
            AddUntilStep("asked as song select asks", () => DialogOverlay.CurrentDialog is UpdateLocalConfirmationDialog);
            AddStep("decline", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());
            AddAssert("still in the editor", () => Editor.IsCurrentScreen());

            clickTrayButton("update my copy", EditorReviewStrings.UpdateMyCopy);
            AddUntilStep("asked again", () => DialogOverlay.CurrentDialog is UpdateLocalConfirmationDialog);
            AddStep("update", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("the editor is left", () => Stack.CurrentScreen is not typebeat.Game.Screens.Edit.Editor);
        }

        [Test]
        public void TestUnsavedEditsOnAnOlderVersionConvertAfterAsking()
        {
            AddStep("upload a newer version", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = ReviewTestSetup.OTHER_MD5;
            });
            AddStep("leave an unsaved change", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 1600));

            openTray();
            AddUntilStep("says the copy is the version before", () => messages(), () => Does.Contain(EditorReviewStrings.OlderVersion.ToString()));
            AddAssert("warns the changes started there", () => messages(), () => Does.Contain(EditorReviewStrings.ChangesFromOlderVersion(ReviewTestSetup.ROUND).ToString()));
            AddAssert("start, convert, then update my copy", () => trayButtons().Select(b => b.Text.ToString()), () => Is.EqualTo(new[]
            {
                EditorReviewStrings.StartReview.ToString(), EditorReviewStrings.ConvertLocalChanges.ToString(), EditorReviewStrings.UpdateMyCopy.ToString()
            }));

            confirmConvertingOlderChanges(confirm: false);
            AddAssert("nothing converted", () => !ReviewSession.IsConverting && ReviewSession.CopyState.Value.Phase == ReviewCopyPhase.Idle);

            confirmConvertingOlderChanges(confirm: true);
            AddUntilStep("converting, the upload fetched first", () => ReviewSession.IsConverting && messages().Contains(EditorReviewStrings.FetchingUploadedMap.ToString()));
            AddAssert("nothing else meanwhile", () => !hasTrayButton(EditorReviewStrings.ConvertLocalChanges, enabled: true) && !hasTrayButton(EditorReviewStrings.UpdateMyCopy, enabled: true));

            clickTrayButton("cancel", EditorReviewStrings.CancelFetch);
            AddUntilStep("convert offered again", () => hasTrayButton(EditorReviewStrings.ConvertLocalChanges, enabled: true));
            AddAssert("no longer converting, nothing unsent", () => !ReviewSession.IsConverting && ReviewSession.UnsentCount == 0);
        }

        [Test]
        public void TestSavedChangesToAnOlderVersionAskBeforeConverting()
        {
            AddStep("upload a newer version, and save a change to the older one", () =>
            {
                server.List.VersionNo = ReviewTestSetup.ROUND + 1;
                server.List.Beatmaps[0].Checksum = ReviewTestSetup.OTHER_MD5;
                EditorBeatmap.BeatmapInfo.MD5Hash = @"22222222222222222222222222222222";
            });

            openTray();
            AddUntilStep("says the changes started from the version before", () => messages(),
                () => Does.Contain(EditorReviewStrings.ChangesFromOlderVersion(ReviewTestSetup.ROUND).ToString()));
            AddAssert("start, convert, then discard", () => trayButtons().Select(b => b.Text.ToString()), () => Is.EqualTo(startConvertDiscard));

            confirmConvertingOlderChanges(confirm: false);
            AddAssert("nothing converted", () => !ReviewSession.IsConverting && ReviewSession.CopyState.Value.Phase == ReviewCopyPhase.Idle);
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
            AddAssert("and counted", () => messages(), () => Does.Contain(EditorReviewStrings.UnsentCount(1).ToString()));
            AddAssert("nothing starts, converts or sends", () => !hasTrayButton(EditorReviewStrings.StartReview) && !hasTrayButton(EditorReviewStrings.ContinueReview)
                                                                 && !hasTrayButton(EditorReviewStrings.SubmitReview) && !hasTrayButton(EditorReviewStrings.ConvertLocalChanges));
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
            AddAssert("hide on each", () => row(501).HideButton != null && row(502).HideButton != null);
            AddAssert("no delete without moderation", () => rowButtons(501).Concat(rowButtons(502)), () => Is.EqualTo(new[] { EditorReviewStrings.ShowFlags.ToString(), EditorReviewStrings.ShowFlags.ToString() }));

            AddStep("hide the first", () =>
            {
                InputManager.MoveMouseTo(row(501).HideButton!);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("its flags stay off", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.None));
            AddUntilStep("sent", () => server.RequestsOf<HideMapReviewRequest>().Select(r => (r.ReviewId, r.Hidden)), () => Is.EqualTo(new[] { (501L, true) }));
            AddUntilStep("only the second listed openly", () => rowSections(), () => Is.EqualTo(new[] { (502L, ReviewTraySection.ThisVersion) }));

            AddStep("expand hidden", () => tray()!.ChildrenOfType<ReviewTrayPopover.SectionToggle>().Single().TriggerClick());
            AddUntilStep("the first is under hidden", () => rowSections(), () => Is.EqualTo(new[] { (502L, ReviewTraySection.ThisVersion), (501L, ReviewTraySection.Hidden) }));
            AddAssert("with unhide", () => rowButtons(501), () => Is.EqualTo(new[] { EditorReviewStrings.ShowFlags.ToString(), EditorReviewStrings.UnhideReview.ToString() }));

            AddStep("unhide it", () => row(501).Buttons.Last().TriggerClick());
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
            AddAssert("delete offered on the other review", () => rowButtons(501), () => Is.EqualTo(new[] { EditorReviewStrings.ShowFlags.ToString(), EditorReviewStrings.DeleteReview.ToString() }));

            AddStep("delete it", () => row(501).Buttons.Last().TriggerClick());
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
            // Any count: one that is never cleared comes back higher.
            AddAssert("said only once", () => messages().Where(m => m.EndsWith("removed", StringComparison.Ordinal)), () => Is.Empty);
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
        public void TestSignedOutIsAskedToSignIn()
        {
            AddStep("sign out", () => dummyApi.Logout());

            openTray();
            AddUntilStep("asked to sign in", () => messages(), () => Does.Contain(EditorReviewStrings.SignInToSeeReviews.ToString()));
            AddAssert("nothing listed", () => rowSections(), () => Is.Empty);
        }

        private static readonly string[] startConvertDiscard =
        {
            EditorReviewStrings.StartReview.ToString(), EditorReviewStrings.ConvertLocalChanges.ToString(), EditorReviewStrings.DiscardChanges.ToString()
        };

        /// <summary>
        /// Clicks "Convert local changes to review", which asks first since the changes started from an older version, and answers.
        /// </summary>
        private void confirmConvertingOlderChanges(bool confirm)
        {
            clickTrayButton("convert", EditorReviewStrings.ConvertLocalChanges);
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is ConvertOlderChangesDialog);
            AddAssert("nothing converting yet", () => !ReviewSession.IsConverting);

            if (confirm)
                AddStep("convert anyway", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            else
                AddStep("decline", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());

            AddUntilStep("dialog gone", () => DialogOverlay.CurrentDialog, () => Is.Null);
        }

        private EditorReviewButton button() => Editor.ChildrenOfType<EditorReviewButton>().Single();

        private TypeBeatHitObject line() => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single();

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
