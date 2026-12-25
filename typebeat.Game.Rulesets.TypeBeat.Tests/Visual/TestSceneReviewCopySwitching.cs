// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.GameplayTest;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A reviewer with a saved edit and an unsaved one reviews an upload on the hidden review copy, in the real editor with
    /// saving reaching the database (backlog 557, G-A): the editor goes to the copy locked, fetched through the review copy
    /// routes, while the reviewer's own file stays as saved; a difficulty switch and a test play stay on the copy and locked;
    /// stopping comes back to the reviewer's own difficulty with the unsaved edit back as one undoable change; leaving from
    /// the copy leaves the reviewer's own copy current, and the held edit comes back when the editor opens again.
    /// </summary>
    public partial class TestSceneReviewCopySwitching : EditorTestScene
    {
        private static readonly string normal = Chart(NORMAL_ID, @"Normal", @"hello");
        private static readonly string hard = Chart(HARD_ID, @"Hard", @"goodbye");

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private static readonly Guid goneDifficulty = Guid.NewGuid();

        private ReviewTestSetup server = null!;
        private bool imported;
        private int copyReads;
        private int fileReads;
        private bool holdCopy;
        private volatile Action? heldCopy;
        private int setsBefore;

        protected override bool IsolateSavingFromDatabase => false;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        public override void SetUpSteps()
        {
            AddStep("serve the map's reviews and its review copy", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                server = new ReviewTestSetup { List = listing() };
                server.Install(dummyApi, answerCopyRoutes);
                ReviewTestSetup.ClearReviewFiles(storage);

                // Edits once held for a difficulty that is gone (an update gave it a new id), which the session sweeps away.
                new ReviewHeldEditsStore(storage).Save(new ReviewHeldEdits(goneDifficulty, MD5(normal), @"held long ago"));

                imported = false;
                copyReads = 0;
                fileReads = 0;
                holdCopy = false;
                heldCopy = null;
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddStep("count the sets", () => setsBefore = database.Run(r => r.All<BeatmapSetInfo>().Count()));
        }

        /// <summary>
        /// The reviewer's own copy: the upload, imported, opened on its normal difficulty.
        /// </summary>
        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            if (!imported)
            {
                importOwnCopy();
                imported = true;
            }

            return beatmaps.GetWorkingBeatmap(own(NORMAL_ID));
        }

        [Test]
        public void TestReviewingOnTheCopyLeavesTheOwnCopyAlone()
        {
            string savedMd5 = string.Empty;
            Guid ownNormal = Guid.Empty;

            AddAssert("the own copy is the upload", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Same));

            saveAnEditAndLeaveAnother();
            AddStep("note the saved file", () =>
            {
                ownNormal = own(NORMAL_ID).ID;
                savedMd5 = md5OnDisk(NORMAL_ID);
            });
            AddAssert("which is no longer the upload", () => savedMd5, () => Is.Not.EqualTo(MD5(normal)));
            AddAssert("the own copy is changed", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Changed));

            AddStep("start a review", () => ReviewSession.StartReview());
            AddUntilStep("the editor is on the review copy", () => Editor.ReadyForUse && ReviewSession.OnReviewCopy);
            AddAssert("fetched through the review copy routes, with nothing to download", () => (copyReads, fileReads), () => Is.EqualTo((1, 0)));
            AddAssert("placing, locked", () => ReviewSession.Mode.Value == ReviewSessionMode.Placing && ReviewSession.Locked.Value);
            AddAssert("on the upload's map", () => line().Line.RawText == @"hello world" && line().Line.Units[0].StartTime == 100);
            AddAssert("with the upload's identity", () => (EditorBeatmap.BeatmapInfo.OnlineID, EditorBeatmap.BeatmapInfo.MD5Hash), () => Is.EqualTo(((int)NORMAL_ID, MD5(normal))));
            AddAssert("the own file is as saved", () => (md5OnDisk(NORMAL_ID), own(NORMAL_ID).MD5Hash), () => Is.EqualTo((savedMd5, savedMd5)));
            AddAssert("nothing was added to realm", () => database.Run(r => r.All<BeatmapSetInfo>().Count()), () => Is.EqualTo(setsBefore));

            // Every screen on the copy, which realm has never seen: none may reach for its row.
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup is up", () => Editor.ChildrenOfType<SetupScreen>().Any(s => s.IsLoaded));
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("timing is up", () => Editor.ChildrenOfType<TimingScreen>().Any(s => s.IsLoaded));
            AddStep("back to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddUntilStep("compose is up", () => Editor.ReadyForUse && Editor.ChildrenOfType<LyricComposeScreen>().Any(s => s.IsLoaded));
            AddAssert("still placing on the copy, nothing changed", () => ReviewSession.Locked.Value && ReviewSession.OnReviewCopy && !Editor.HasUnsavedChanges);

            AddStep("switch to the copy's other difficulty", () => Editor.SwitchToDifficulty(copyDifficulty(HARD_ID)));
            AddUntilStep("its editor is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.OnlineID == HARD_ID);
            AddAssert("still placing on the copy", () => ReviewSession.Locked.Value && ReviewSession.OnReviewCopy);
            AddAssert("with its lyrics", () => line().Line.RawText, () => Is.EqualTo(@"goodbye world"));

            AddStep("test play", () => Editor.TestGameplay());
            AddUntilStep("the player is up", () => editorPlayer() != null);
            AddUntilStep("the test play runs out and comes back", () => editorPlayer() == null && Editor.IsCurrentScreen());
            AddAssert("still placing on the copy", () => ReviewSession.Locked.Value && ReviewSession.OnReviewCopy);

            AddStep("back to the copy's normal difficulty", () => Editor.SwitchToDifficulty(copyDifficulty(NORMAL_ID)));
            AddUntilStep("its editor is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.OnlineID == NORMAL_ID);

            AddStep("stop reviewing", () => ReviewSession.StopPlacing());
            AddUntilStep("back on the own difficulty", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.ID == ownNormal);
            AddAssert("unlocked", () => !ReviewSession.Locked.Value && ReviewSession.Mode.Value == ReviewSessionMode.None);
            AddAssert("the unsaved change is back on the saved map", () => line().Line.RawText == @"hello there" && line().Line.Units[0].StartTime == 150);
            AddAssert("unsaved", () => Editor.HasUnsavedChanges);

            AddStep("undo once", () => Editor.Undo());
            AddAssert("back to the map as saved", () => line().Line.RawText == @"hello world" && line().Line.Units[0].StartTime == 150 && !Editor.HasUnsavedChanges);
            AddAssert("the own file still as saved", () => md5OnDisk(NORMAL_ID), () => Is.EqualTo(savedMd5));
        }

        [Test]
        public void TestAReviewAskedForOnTheCopyTakesTheOwnEditorToItsFlag()
        {
            const double flagged = 200;

            AddStep("another review was answered", () =>
            {
                var flag = ReviewTestSetup.CreateFlag(9001, beatmapId: NORMAL_ID, status: MapReviewWire.STATUS_FIXED);
                flag.AnchorMs = flagged;
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(501, ReviewTestSetup.OTHER_REVIEWER_ID, flag));
            });

            saveAnEditAndLeaveAnother();
            AddStep("start a review", () => ReviewSession.StartReview());
            AddUntilStep("the editor is on the review copy", () => Editor.ReadyForUse && ReviewSession.OnReviewCopy);

            AddAssert("its notification is clicked", () => Editor.ShowReview((int)SET_ID, 501, withAnswered: true));
            AddUntilStep("back on the own copy", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && !ReviewSession.OnReviewCopy && ReviewSession.Mode.Value == ReviewSessionMode.Viewing);
            AddAssert("its flag is on show", () => ReviewSession.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9001 }));
            AddUntilStep("the editor is at it", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(flagged).Within(1));
            AddAssert("with the unsaved change back", () => line().Line.RawText == @"hello there" && Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestAReviewAskedForOpensTheDifficultyItsFlagIsOn()
        {
            const double flagged = 200;

            AddStep("another review flagged Hard", () =>
            {
                var flag = ReviewTestSetup.CreateFlag(9001, beatmapId: HARD_ID);
                flag.AnchorMs = flagged;
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(501, ReviewTestSetup.OTHER_REVIEWER_ID, flag));
            });
            AddAssert("on Normal, in Setup", () =>
            {
                Editor.Mode.Value = EditorScreenMode.SongSetup;
                return EditorBeatmap.BeatmapInfo.OnlineID == NORMAL_ID;
            });

            AddAssert("its notification is clicked", () => Editor.ShowReview((int)SET_ID, 501));
            AddUntilStep("the editor is on Hard", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.OnlineID == HARD_ID);
            AddAssert("its flag is on show", () => ReviewSession.VisibleFlags.Select(f => f.Id), () => Is.EqualTo(new long[] { 9001 }));
            AddUntilStep("the editor is at it", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(flagged).Within(1));
            AddAssert("on Compose", () => Editor.Mode.Value, () => Is.EqualTo(EditorScreenMode.Compose));
        }

        [Test]
        public void TestLeavingFromTheCopyAndComingBack()
        {
            Guid ownNormal = Guid.Empty;

            saveAnEditAndLeaveAnother();
            AddStep("note the own difficulty", () => ownNormal = own(NORMAL_ID).ID);

            AddStep("start a review", () => ReviewSession.StartReview());
            AddUntilStep("the editor is on the review copy", () => Editor.ReadyForUse && ReviewSession.OnReviewCopy);

            AddStep("leave the editor", () => Editor.Exit());
            AddUntilStep("the editor is gone", () => Stack.CurrentScreen is not Screens.Edit.Editor and not EditorLoader);
            AddAssert("the own copy is current", () => Beatmap.Value.BeatmapInfo.ID, () => Is.EqualTo(ownNormal));
            AddAssert("an imported map", () => !Beatmap.Value.BeatmapSetInfo.Protected && Beatmap.Value.BeatmapInfo.MD5Hash == own(NORMAL_ID).MD5Hash);
            AddAssert("the unsaved change is held on disk", () => storage.Exists(ReviewHeldEditsStore.PathFor(ownNormal)));

            AddStep("open the editor again", LoadEditor);
            AddUntilStep("it is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen());
            AddAssert("on the own difficulty", () => EditorBeatmap.BeatmapInfo.ID, () => Is.EqualTo(ownNormal));
            AddAssert("with the unsaved change back", () => line().Line.RawText == @"hello there" && Editor.HasUnsavedChanges);
            AddAssert("no longer held", () => !storage.Exists(ReviewHeldEditsStore.PathFor(ownNormal)));
        }

        [Test]
        public void TestHeldEditsOfADifficultyThatIsGoneAreSweptAway()
        {
            AddUntilStep("swept as the session started", () => !storage.Exists(ReviewHeldEditsStore.PathFor(goneDifficulty)));
        }

        [Test]
        public void TestEveryHeldEditComesBack()
        {
            Guid ownNormal = Guid.Empty;
            string held = string.Empty;

            AddStep("note the own difficulty", () => ownNormal = own(NORMAL_ID).ID);
            AddStep("change the tags, the source, the lyric font and a line, without saving", () =>
            {
                EditorBeatmap.BeginChange();
                EditorBeatmap.Metadata.Tags = @"my own tags";
                EditorBeatmap.Metadata.Source = @"a game";
                EditorBeatmap.Metadata.LyricFont = @"Noto Serif";
                EditorBeatmap.EndChange();

                TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(), @"hello there");
            });
            AddAssert("only unsaved changes", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.UnsavedChanges));

            AddStep("start a review", () => ReviewSession.StartReview());
            AddUntilStep("placing on the own difficulty, reloaded as saved", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && ReviewSession.Locked.Value
                                                                                && !ReviewSession.OnReviewCopy && EditorBeatmap.BeatmapInfo.ID == ownNormal);
            AddAssert("the map is as saved meanwhile", () => (EditorBeatmap.Metadata.Tags, EditorBeatmap.Metadata.Source, EditorBeatmap.Metadata.LyricFont, line().Line.RawText),
                () => Is.EqualTo((string.Empty, string.Empty, string.Empty, @"hello world")));
            AddStep("note what is held", () => held = ReviewSession.HeldEditsFor(ownNormal)!.State);

            AddStep("stop reviewing", () => ReviewSession.StopPlacing());
            AddAssert("unlocked", () => !ReviewSession.Locked.Value);
            AddAssert("every change is back", () => (EditorBeatmap.Metadata.Tags, EditorBeatmap.Metadata.Source, EditorBeatmap.Metadata.LyricFont, line().Line.RawText),
                () => Is.EqualTo((@"my own tags", @"a game", @"Noto Serif", @"hello there")));
            AddAssert("exactly as held", () => ((IEditorReviewHost)Editor).EncodeCurrentState(), () => Is.EqualTo(held));
            AddAssert("unsaved", () => Editor.HasUnsavedChanges);

            AddStep("undo once", () => Editor.Undo());
            AddAssert("back to the map as saved", () => (EditorBeatmap.Metadata.Tags, line().Line.RawText, Editor.HasUnsavedChanges),
                () => Is.EqualTo((string.Empty, @"hello world", false)));
        }

        [Test]
        public void TestTextBeingTypedWhenTheCopyArrivesComesBack()
        {
            Guid ownNormal = Guid.Empty;

            AddStep("retime a word and save", () =>
            {
                TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 150);
                Assert.That(Editor.Save(), Is.True);
                ownNormal = own(NORMAL_ID).ID;
            });
            AddUntilStep("the line is listed", () => Editor.ChildrenOfType<LineListPanel.LineRow>().Count() == 1);

            // The copy is fetched while the reviewer goes on typing.
            AddStep("start a review", () =>
            {
                holdCopy = true;
                ReviewSession.StartReview();
            });
            AddUntilStep("the copy is asked for", () => heldCopy != null);
            AddStep("click the line's box", () =>
            {
                InputManager.MoveMouseTo(lineBox());
                InputManager.Click(MouseButton.Left);
            });
            AddStep("type into it", () => lineBox().Text = @"hello there");
            AddAssert("not in the map yet", () => lineBox().HasFocus && line().Line.RawText == @"hello world" && !Editor.HasUnsavedChanges);
            AddStep("the copy arrives", () => heldCopy!());
            AddUntilStep("the editor is on the review copy", () => Editor.ReadyForUse && ReviewSession.OnReviewCopy);

            AddStep("stop reviewing", () => ReviewSession.StopPlacing());
            AddUntilStep("back on the own difficulty", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.ID == ownNormal);
            AddAssert("with what was typed, unsaved", () => (line().Line.RawText, Editor.HasUnsavedChanges), () => Is.EqualTo((@"hello there", true)));
        }

        [Test]
        public void TestHeldEditsOnAFileChangedSinceComeBackAsOneChange()
        {
            Guid ownNormal = Guid.Empty;

            saveAnEditAndLeaveAnother();
            AddStep("note the own difficulty", () => ownNormal = own(NORMAL_ID).ID);

            AddStep("start a review", () => ReviewSession.StartReview());
            AddUntilStep("the editor is on the review copy", () => Editor.ReadyForUse && ReviewSession.OnReviewCopy);
            AddStep("leave the editor", () => Editor.Exit());
            AddUntilStep("the editor is gone", () => Stack.CurrentScreen is not Screens.Edit.Editor and not EditorLoader);

            AddStep("another difficulty's metadata sync rewrites the own file", () =>
            {
                var info = own(NORMAL_ID);
                var working = beatmaps.GetWorkingBeatmap(info);

                info.Metadata.Tags = @"synced";
                beatmaps.Save(info, working.GetPlayableBeatmap(info.Ruleset), working.GetSkin(), working.Storyboard);
            });

            AddStep("open the editor again", LoadEditor);
            AddUntilStep("it is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen());
            AddAssert("on the own difficulty", () => EditorBeatmap.BeatmapInfo.ID, () => Is.EqualTo(ownNormal));
            AddAssert("with the unsaved change back all the same", () => line().Line.RawText == @"hello there" && Editor.HasUnsavedChanges);
            AddAssert("no longer held", () => !storage.Exists(ReviewHeldEditsStore.PathFor(ownNormal)));

            AddStep("undo once", () => Editor.Undo());
            AddAssert("back to the file as it is now", () => (line().Line.RawText, EditorBeatmap.Metadata.Tags, Editor.HasUnsavedChanges),
                () => Is.EqualTo((@"hello world", @"synced", false)));
        }

        [Test]
        public void TestASwitchWaitsForAnOpenSavePrompt()
        {
            TestEditor first = null!;

            AddStep("change the line's text without saving", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(), @"hello there"));
            AddStep("try to leave", () => Editor.Exit());
            AddUntilStep("asked whether to save", () => DialogOverlay.CurrentDialog is PromptForSaveDialog);

            AddStep("a switch is asked for meanwhile", () =>
            {
                first = Editor;
                ((IEditorReviewHost)Editor).SwitchWithoutSaving(own(HARD_ID));
            });
            AddWaitStep("let it try", 5);
            AddAssert("the editor stays, its change still unsaved", () => Editor == first && first.IsCurrentScreen() && first.HasUnsavedChanges);
            AddAssert("still asking", () => DialogOverlay.CurrentDialog is PromptForSaveDialog);

            AddStep("keep editing", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());
            AddUntilStep("the switch goes ahead once the prompt is answered", () => Editor != first && Editor.ReadyForUse && Editor.IsCurrentScreen()
                                                                                && EditorBeatmap.BeatmapInfo.OnlineID == HARD_ID);
        }

        [Test]
        public void TestChangesLetGoAtTheSavePromptDoNotComeBack()
        {
            Guid ownNormal = Guid.Empty;

            saveAnEditAndLeaveAnother();
            AddStep("note the own difficulty", () => ownNormal = own(NORMAL_ID).ID);

            AddStep("try to leave", () => Editor.Exit());
            AddUntilStep("asked whether to save", () => DialogOverlay.CurrentDialog is PromptForSaveDialog);

            // The review copy arrives while the prompt is up: the change is held for the switch, which waits for the answer.
            AddStep("a review is started meanwhile", () => ReviewSession.StartReview());
            AddUntilStep("the copy is in and the change held", () => storage.Exists(ReviewHeldEditsStore.PathFor(ownNormal)));
            AddAssert("the editor stays, still asking", () => Editor.IsCurrentScreen() && DialogOverlay.CurrentDialog is PromptForSaveDialog);

            AddStep("leave without saving", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("the editor is gone", () => Stack.CurrentScreen is not Screens.Edit.Editor and not EditorLoader);
            AddAssert("the change is not held", () => !storage.Exists(ReviewHeldEditsStore.PathFor(ownNormal)));

            AddStep("open the editor again", LoadEditor);
            AddUntilStep("it is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen());
            AddAssert("on the own difficulty as saved, nothing put back", () => (EditorBeatmap.BeatmapInfo.ID, line().Line.RawText, Editor.HasUnsavedChanges),
                () => Is.EqualTo((ownNormal, @"hello world", false)));
        }

        private void saveAnEditAndLeaveAnother()
        {
            AddStep("retime a word and save", () =>
            {
                TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 150);
                Assert.That(Editor.Save(), Is.True);
            });
            AddStep("change the line's text without saving", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(), @"hello there"));
            AddAssert("unsaved", () => Editor.HasUnsavedChanges);
        }

        private TypeBeatHitObject line() => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single();

        private OsuTextBox lineBox() => Editor.ChildrenOfType<LineListPanel.LineRow>().Single().TextBox;

        private EditorPlayer? editorPlayer() => Stack.ChildrenOfType<EditorPlayer>().SingleOrDefault();

        /// <summary>
        /// One of the review copy's difficulties, while the editor is on it.
        /// </summary>
        private BeatmapInfo copyDifficulty(long onlineId) => Beatmap.Value.BeatmapSetInfo.Beatmaps.Single(b => b.OnlineID == onlineId);

        /// <summary>
        /// The reviewer's own difficulty, as realm has it now.
        /// </summary>
        private BeatmapInfo own(long onlineId) => beatmaps.QueryBeatmap(b => b.OnlineID == onlineId)!;

        /// <summary>
        /// The md5 of the reviewer's own <c>.osu</c> file as it is in the file store.
        /// </summary>
        private string md5OnDisk(long onlineId)
        {
            var beatmap = own(onlineId);

            using (var stream = storage.GetStorageForDirectory(@"files").GetStream(beatmap.File!.File.GetStoragePath()))
                return stream.ComputeMD5Hash();
        }

        private void importOwnCopy()
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-review-copy-switching-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                string package = Package(Path.Combine(directory, @"own.osz"), Media().Concat(new[] { (NORMAL_FILE, Bytes(normal)), (HARD_FILE, Bytes(hard)) }));

                // An importer of its own on the game's storage and realm: the beatmap manager's would also look the map up
                // online, which a test must not.
                var imported = new BeatmapImporter(storage, database).Import(new ImportTask(package)).GetResultSafely();

                Assert.That(imported, Is.Not.Null, "the reviewer's own copy did not import");

                // As a downloaded map has them, whatever the import's online lookup made of them.
                database.Write(r =>
                {
                    var set = r.Find<BeatmapSetInfo>(imported!.ID)!;
                    set.OnlineID = (int)SET_ID;

                    foreach (var beatmap in set.Beatmaps)
                    {
                        beatmap.OnlineID = (int)(beatmap.DifficultyName == @"Hard" ? HARD_ID : NORMAL_ID);
                        beatmap.OnlineMD5Hash = beatmap.MD5Hash;
                    }
                });
            }
            finally
            {
                try { Directory.Delete(directory, true); } catch { }
            }
        }

        private static APIMapReviewList listing() => new APIMapReviewList
        {
            SetId = SET_ID,
            OwnerId = ReviewTestSetup.OWNER_ID,
            Reviewable = true,
            VersionNo = 2,
            Beatmaps =
            {
                new APIMapReviewBeatmap { Id = NORMAL_ID, Version = @"Normal", Checksum = MD5(normal) },
                new APIMapReviewBeatmap { Id = HARD_ID, Version = @"Hard", Checksum = MD5(hard) },
            },
            // A server new enough to send it has the review copy routes.
            OsuHistory =
            [
                new APIMapReviewOsuVersion { VersionNo = 2, Sha256 = SHA256(Bytes(normal)) },
                new APIMapReviewOsuVersion { VersionNo = 2, Sha256 = SHA256(Bytes(hard)) },
            ],
        };

        /// <summary>
        /// The review copy routes: the upload's file list with its charts inline. Its audio and background are the reviewer's
        /// already, so no single file should be asked for.
        /// </summary>
        private bool answerCopyRoutes(APIRequest request)
        {
            switch (request)
            {
                case GetMapReviewCopyRequest copyRequest:
                    Interlocked.Increment(ref copyReads);

                    var files = Media().Concat(new[] { (NORMAL_FILE, Bytes(normal)), (HARD_FILE, Bytes(hard)) }).ToList();

                    void answer() => copyRequest.TriggerSuccess(new APIMapReviewCopy
                    {
                        VersionNo = 2,
                        Files = files.Select(f => new APIMapReviewCopyFile { Filename = f.Item1, Sha256 = SHA256(f.Item2), Size = f.Item2.Length }).ToList(),
                        Charts = files.Where(f => f.Item1.EndsWith(@".osu", StringComparison.Ordinal))
                                      .Select(f => new APIMapReviewCopyChart { Sha256 = SHA256(f.Item2), Content = f.Item2 }).ToList(),
                    });

                    if (holdCopy)
                        heldCopy = answer;
                    else
                        answer();

                    return true;

                case DownloadMapReviewFileRequest fileRequest:
                    Interlocked.Increment(ref fileReads);
                    fileRequest.TriggerFailure(new APIException(@"not found", null, HttpStatusCode.NotFound));
                    return true;
            }

            return false;
        }
    }
}
