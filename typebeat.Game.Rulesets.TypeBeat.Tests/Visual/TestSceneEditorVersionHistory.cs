// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The version history in the editor: who gets it, what it lists and compares, and both ways of going back with all
    /// that can come between.
    /// </summary>
    public partial class TestSceneEditorVersionHistory : EditorTestScene
    {
        private const int extra_id = 5513;

        private static string file(string name) => $"Synth Rider - Neon Nights (mapper) [{name}].osu";

        // v1: Normal, Hard. v2: Normal other words, Hard and the notes gone, Extra new.
        private static readonly string normal1 = Chart(NORMAL_ID, @"Normal", @"hello");
        private static readonly string hard1 = Chart(HARD_ID, @"Hard", @"goodbye");
        private static readonly string normal2 = Chart(NORMAL_ID, @"Normal", @"farewell", @"moon");
        private static readonly string extra2 = Chart(extra_id, @"Extra", @"extra");

        private static readonly (string Name, byte[] Content)[][] versions =
        {
            Media().Concat(new[] { (file("Normal"), Bytes(normal1)), (file("Hard"), Bytes(hard1)), (@"notes.txt", Bytes(@"only here")) }).ToArray(),
            Media().Concat(new[] { (file("Normal"), Bytes(normal2)), (file("Extra"), Bytes(extra2)) }).ToArray(),
        };

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private bool imported;
        private bool owner = true;
        private bool moderator;
        private int openOn = (int)NORMAL_ID;
        private ReviewTestSetup server = null!;
        private readonly List<DownloadBeatmapSetVersionFileRequest> held = new List<DownloadBeatmapSetVersionFileRequest>();
        private bool holdDownloads;
        private bool refuseDownloads;
        private bool otherAudio;
        private bool renamed;

        protected override bool IsolateSavingFromDatabase => false;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        [Cached(typeof(INotificationOverlay))]
        private readonly ReviewTestSetup.RecordingNotifications notifications = new ReviewTestSetup.RecordingNotifications();

        private byte[] content(int no, string name, byte[] bytes) => otherAudio && no == 1 && name == AUDIO ? bytes.Append((byte)0).ToArray()
            : renamed && no == 1 && name == file("Hard") ? Bytes(Chart(extra_id, @"Hard", @"goodbye"))
            : bytes;

        public override void SetUpSteps()
        {
            string test = TestContext.CurrentContext.Test.MethodName ?? string.Empty;
            AddStep("serve the map and its versions", () =>
            {
                owner = !test.Contains("Reviewer") && !test.Contains("OtherPlayer");
                moderator = test.Contains("Reviewer");
                refuseDownloads = false;
                otherAudio = test.Contains("Audio");
                renamed = test.Contains("Renamed");
                notifications.Posted.Clear();
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"mapper" };
                server = new ReviewTestSetup { List = listing() };
                server.Install(dummyApi, answer);
                ReviewTestSetup.ClearReviewFiles(storage);
                imported = false;
                held.Clear();
                holdDownloads = false;
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
        }

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            if (!imported)
            {
                importOwnCopy();
                imported = true;
            }

            return beatmaps.GetWorkingBeatmap(own(openOn));
        }

        private VersionHistoryPanel panel => Editor.ChildrenOfType<VersionHistoryPanel>().Single();

        private EditorMenuItem menuItem => Editor.ChildrenOfType<EditorMenuBar>().Single().Items.SelectMany(i => i.Items).OfType<EditorMenuItem>().Single(i => i.Text.Value.ToString() == VersionHistoryStrings.MenuItem.ToString());

        private void openPanel()
        {
            AddUntilStep("the entry is there", () => menuItem.Visible.Value);
            AddStep("open the history", () => menuItem.Action.Value!());
            AddUntilStep("listed and compared", () => panel.Rows.Count == 2 && panel.Sections.Count > 0);
        }

        [Test]
        public void TestListAndCompare()
        {
            openPanel();
            AddAssert("both versions, the newest first", () => panel.Rows.Select(r => r.Version.VersionNo), () => Is.EqualTo(new[] { 2, 1 }));
            AddAssert("what became of each difficulty", () => panel.Sections.Select(s => (s.OnlineId, s.State)).Where(s => s.OnlineId != null), () => Is.EquivalentTo(new (long?, VersionSectionState)[]
            {
                (NORMAL_ID, VersionSectionState.Changed),
                (HARD_ID, VersionSectionState.Removed),
                (extra_id, VersionSectionState.Added),
            }));
            AddAssert("the new words are said", () => panel.Sections.Single(s => s.OnlineId == NORMAL_ID).Changes.Any(c => c.Text.ToString().Contains("farewell moon")));
            AddAssert("go back is offered to the owner", () => panel.GoBack.Value != null);
            AddStep("pick v1", () => panel.Picked.Value = panel.Rows[1].Version);
            AddUntilStep("nothing earlier", () => panel.Message.ToString() == VersionHistoryStrings.NothingEarlier.ToString());
            AddStep("close it", () => panel.Hide());
        }

        [Test]
        public void TestRenamedDifficulty()
        {
            openPanel();
            AddUntilStep("the list says it was renamed", () => panel.Rows[0].Summary.Value.ToString(), () => Is.EqualTo("Hard renamed to Extra, Normal, other"));
            AddUntilStep("and shows it", () => panel.ChildrenOfType<VersionHistoryPanel.DrawableVersion>().First(r => r.IsPresent && r.Current.Value.Version.VersionNo == 2)
                                                    .ChildrenOfType<SpriteText>().Any(t => t.Text.ToString() == "Hard renamed to Extra, Normal, other"));
        }

        [Test]
        public void TestDifficultyRemovedAndAnotherAdded()
        {
            openPanel();
            AddWaitStep("settle", 5);
            AddAssert("the list says both", () => panel.Rows[0].Summary.Value.ToString(), () => Is.EqualTo("Normal, Extra added, Hard removed, other"));
        }

        [Test]
        public void TestEscapeClosesThePanelFirst()
        {
            openPanel();
            AddStep("press Escape", () => InputManager.Key(Key.Escape));
            AddAssert("the panel is closed", () => panel.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddAssert("still in the editor", () => Editor.IsCurrentScreen());
            AddStep("press Escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("the editor is left", () => Stack.CurrentScreen is not Screens.Edit.Editor and not EditorLoader);
        }

        [Test]
        public void TestThisDifficulty()
        {
            string before = string.Empty;
            string after = string.Empty;

            AddStep("other tags and a font, saved", () =>
            {
                EditorBeatmap.BeginChange();
                EditorBeatmap.Metadata.Tags = "my tags";
                EditorBeatmap.Metadata.Source = "a game";
                EditorBeatmap.EndChange();
                Assert.That(Editor.Save(), Is.True);
            });
            openPanel();
            AddStep("a word retimed, not saved", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 150));
            AddStep("note it", () => before = state());

            goBackDialog();
            AddStep("this difficulty", () => DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().First().TriggerClick());
            AddUntilStep("the words of v1", () => line().Line.RawText, () => Is.EqualTo("hello world"));
            AddAssert("with its timing", () => line().Line.Units[0].StartTime, () => Is.EqualTo(100));
            AddAssert("the song details stay", () => (EditorBeatmap.Metadata.Tags, EditorBeatmap.Metadata.Source, EditorBeatmap.BeatmapInfo.DifficultyName), () => Is.EqualTo(("my tags", "a game", "Normal")));
            AddAssert("unsaved", () => Editor.HasUnsavedChanges);
            AddStep("note it", () => after = state());

            AddStep("undo once", () => Editor.Undo());
            AddAssert("as before", state, () => Is.EqualTo(before));
            AddStep("redo", () => Editor.Redo());
            AddAssert("as after", state, () => Is.EqualTo(after));

            AddStep("ask for it again", () => panel.GoBack.Value!(panel.Rows[1].Version));
            AddUntilStep("the dialog has it", () => DialogOverlay.CurrentDialog is GoBackDialog d && d.ChildrenOfType<PopupDialogOkButton>().First().Enabled.Value);
            AddStep("this difficulty", () => DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().First().TriggerClick());
            AddWaitStep("nothing happens", 5);
            AddAssert("nothing changed", state, () => Is.EqualTo(after));

            AddStep("save", () => Assert.That(Editor.Save(), Is.True));
            AddAssert("not marked as gone back", () => database.Run(r => r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single(s => s.OnlineID == (int)SET_ID).KeepsOnlineIds), () => Is.False);
            AddAssert("the same ids", ids, () => Is.EqualTo("5511 Normal, 5513 Extra"));
        }

        [Test]
        public void TestWholeSet()
        {
            TestEditor first = null!;

            openPanel();
            AddStep("a change, not saved", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 150));
            goBackDialog();
            AddStep("the whole set", () =>
            {
                first = Editor;
                DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().ElementAt(1).TriggerClick();
            });
            AddUntilStep("asked once more", () => DialogOverlay.CurrentDialog is GoBackSetDialog);
            AddStep("yes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("another editor", () => Editor != first && Editor.ReadyForUse && Editor.IsCurrentScreen());
            AddAssert("on the same difficulty", () => (EditorBeatmap.BeatmapInfo.OnlineID, EditorBeatmap.BeatmapInfo.DifficultyName), () => Is.EqualTo(((int)NORMAL_ID, "Normal")));
            AddAssert("of v1", () => line().Line.RawText, () => Is.EqualTo("hello world"));
            AddAssert("nothing unsaved", () => Editor.HasUnsavedChanges, () => Is.False);
            AddAssert("the ids of v1", ids, () => Is.EqualTo("5511 Normal, 5512 Hard"));
            AddAssert("the editor's own copy too", () => string.Join(", ", EditorBeatmap.BeatmapInfo.BeatmapSet!.Beatmaps.OrderBy(b => b.OnlineID).Select(b => $"{b.OnlineID} {b.DifficultyName}")), () => Is.EqualTo("5511 Normal, 5512 Hard"));
            AddAssert("marked", flagged, () => Is.True);

            AddStep("edit and save", () =>
            {
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(), @"hello there");
                Assert.That(Editor.Save(), Is.True);
            });
            AddAssert("still marked", flagged, () => Is.True);
            AddAssert("the ids of v1 still", ids, () => Is.EqualTo("5511 Normal, 5512 Hard"));
            AddAssert("in the file", () => Regex.Match(read(NORMAL_ID), @"(?m)^BeatmapID:(\d+)").Groups[1].Value, () => Is.EqualTo("5511"));

            AddStep("to the other difficulty", () =>
            {
                first = Editor;
                Editor.SwitchToDifficulty(own((int)HARD_ID));
            });
            AddUntilStep("its editor is up", () => Editor != first && Editor.ReadyForUse && Editor.IsCurrentScreen());
            AddAssert("on Hard", () => (EditorBeatmap.BeatmapInfo.OnlineID, line().Line.RawText), () => Is.EqualTo(((int)HARD_ID, "goodbye world")));
            openPanel();

            AddStep("leave", () => Editor.Exit());
            AddUntilStep("gone", () => Stack.CurrentScreen is not Screens.Edit.Editor and not EditorLoader);
            AddAssert("the map that went back is the current one", () => (Beatmap.Value.BeatmapInfo.OnlineID, Beatmap.Value.BeatmapSetInfo.OnlineID), () => Is.EqualTo(((int)HARD_ID, (int)SET_ID)));
        }

        [Test]
        public void TestWholeSetWithoutThisDifficulty()
        {
            TestEditor first = null!;

            AddStep("to Extra, which v1 does not have", () =>
            {
                first = Editor;
                Editor.SwitchToDifficulty(own(extra_id));
            });
            AddUntilStep("its editor is up", () => Editor != first && Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.OnlineID == extra_id);
            openPanel();
            AddStep("go back to v1", () => panel.GoBack.Value!(panel.Rows[1].Version));
            AddUntilStep("said so", () => DialogOverlay.CurrentDialog is GoBackDialog d && d.BodyText.ToString() == VersionHistoryStrings.DifficultyMissing(1).ToString());
            AddAssert("not offered", () => DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().First().Enabled.Value, () => Is.False);
            AddStep("the whole set", () =>
            {
                first = Editor;
                DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().ElementAt(1).TriggerClick();
            });
            AddUntilStep("asked once more", () => DialogOverlay.CurrentDialog is GoBackSetDialog);
            AddStep("yes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("another editor", () => Editor != first && Editor.ReadyForUse && Editor.IsCurrentScreen());
            AddAssert("on a difficulty of v1", () => EditorBeatmap.BeatmapInfo.OnlineID, () => Is.AnyOf((int)NORMAL_ID, (int)HARD_ID));
            AddAssert("the ids of v1", ids, () => Is.EqualTo("5511 Normal, 5512 Hard"));
        }

        [Test]
        public void TestCancelWhileDownloading()
        {
            TestEditor first = null!;
            string before = string.Empty;

            openPanel();
            AddStep("a change, not saved", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line(), 0, 150));
            AddStep("note it", () => before = state());
            goBackDialog();
            AddStep("the whole set, with the server slow", () =>
            {
                first = Editor;
                holdDownloads = true;
                DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().ElementAt(1).TriggerClick();
            });
            AddUntilStep("asked once more", () => DialogOverlay.CurrentDialog is GoBackSetDialog);
            AddStep("yes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("downloading", () => Stack.CurrentScreen is GoBackScreen && held.Count > 0);
            AddStep("escape", () => ((Screen)Stack.CurrentScreen).Exit());
            AddUntilStep("back in the same editor", () => Editor == first && Editor.IsCurrentScreen());
            AddAssert("with the unsaved change", state, () => Is.EqualTo(before));
            AddAssert("still unsaved", () => Editor.HasUnsavedChanges);
            AddAssert("the ids as they were", ids, () => Is.EqualTo("5511 Normal, 5513 Extra"));
            AddAssert("not marked", flagged, () => Is.False);
        }

        private void ok(int index) => DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().ElementAt(index).TriggerClick();

        [Test]
        public void TestReviewerSeesButCannotGoBack()
        {
            openPanel();
            AddAssert("no going back", () => panel.GoBack.Value == null);
            AddAssert("no button on a row", () => panel.ChildrenOfType<RoundedButton>().Where(b => panel.Rows.Any(r => b.Text.ToString() == VersionHistoryStrings.GoBackTo(r.Version.VersionNo).ToString())).All(b => b.Alpha == 0));
            AddStep("away from it", () => EditorClock.Seek(3000));
            AddStep("click the change of the open difficulty", () => panel.ChildrenOfType<VersionHistoryPanel.DrawableChange>().Single(c => c.Current.Value.Section.OnlineId == (int)NORMAL_ID && c.Current.Value.Change != null).ChildrenOfType<OsuHoverContainer>().Single().TriggerClick());
            AddUntilStep("the playhead is on the line", () => EditorClock.CurrentTime, () => Is.EqualTo(100).Within(1));
            AddStep("review", () => ReviewSession.StartReview());
            AddUntilStep("placing flags", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Placing));
            AddWaitStep("a moment", 5);
            AddAssert("the panel stays", () => panel.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddAssert("still no going back", () => panel.GoBack.Value == null);
        }

        [Test]
        public void TestOtherPlayerHasNoEntry()
        {
            AddWaitStep("a moment", 5);
            AddAssert("no entry", () => menuItem.Visible.Value, () => Is.False);
            AddAssert("not asked for either", () => panel.Rows.Count, () => Is.Zero);
        }

        [Test]
        public void TestSignOutWithTheDialogOpen()
        {
            string before = string.Empty;
            openPanel();
            AddStep("note it", () => before = state());
            goBackDialog();
            AddStep("signed out", () => dummyApi.Logout());
            AddWaitStep("a moment", 10);
            AddStep("this difficulty, if the dialog is still there", () =>
            {
                if (DialogOverlay.CurrentDialog is GoBackDialog) ok(0);
            });
            AddWaitStep("a moment", 5);
            AddAssert("nothing changed", state, () => Is.EqualTo(before));
            AddAssert("the panel is closed", () => panel.State.Value, () => Is.EqualTo(Visibility.Hidden));
        }

        [Test]
        public void TestAudioChanged()
        {
            openPanel();
            goBackDialog();
            AddStep("this difficulty", () => ok(0));
            AddUntilStep("asked about the audio", () => DialogOverlay.CurrentDialog is AudioChangedDialog);
            AddStep("cancel", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());
            AddAssert("nothing changed", () => line().Line.RawText, () => Is.EqualTo("farewell moon"));
            goBackDialog();
            AddStep("this difficulty", () => ok(0));
            AddUntilStep("asked about the audio", () => DialogOverlay.CurrentDialog is AudioChangedDialog);
            AddStep("whole set instead", () => ok(0));
            AddUntilStep("asked once more", () => DialogOverlay.CurrentDialog is GoBackSetDialog);
            AddStep("cancel", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogCancelButton>());
            goBackDialog();
            AddStep("this difficulty", () => ok(0));
            AddUntilStep("asked about the audio", () => DialogOverlay.CurrentDialog is AudioChangedDialog);
            AddStep("this difficulty anyway", () => ok(1));
            AddUntilStep("the words of v1", () => line().Line.RawText, () => Is.EqualTo("hello world"));
            AddStep("undo", () => Editor.Undo());
            AddAssert("as before", () => line().Line.RawText, () => Is.EqualTo("farewell moon"));
        }

        [Test]
        public void TestDownloadFails()
        {
            string before = string.Empty;

            AddStep("the server serves no files", () =>
            {
                before = state();
                refuseDownloads = true;
            });
            AddUntilStep("the entry is there", () => menuItem.Visible.Value);
            AddStep("open the history", () => menuItem.Action.Value!());
            AddUntilStep("listed, not compared", () => panel.Rows.Count == 2 && panel.Message.ToString() == VersionHistoryStrings.LoadFailed.ToString());
            AddStep("go back to v1", () => panel.GoBack.Value!(panel.Rows[1].Version));
            AddUntilStep("told that it failed", () => notifications.Texts, () => Is.EqualTo(new[] { VersionHistoryStrings.GoBackFailed(1).ToString() }));
            AddUntilStep("the dialog is gone", () => DialogOverlay.CurrentDialog == null || DialogOverlay.CurrentDialog.State.Value == Visibility.Hidden);
            AddAssert("nothing changed", state, () => Is.EqualTo(before));

            AddStep("the server is back", () => refuseDownloads = false);
            AddStep("try again", () => panel.ChildrenOfType<RoundedButton>().Single(b => b.Text.ToString() == EditorReviewStrings.TryAgain.ToString()).TriggerClick());
            AddUntilStep("compared", () => panel.Sections.Count > 0);
        }

        [Test]
        public void TestLeaveWithTheDialogOpen()
        {
            openPanel();
            goBackDialog();
            AddStep("leave", () => Editor.Exit());
            AddUntilStep("gone", () => Stack.CurrentScreen is not Screens.Edit.Editor and not EditorLoader);
            AddUntilStep("the dialog too", () => DialogOverlay.CurrentDialog == null || DialogOverlay.CurrentDialog.State.Value == Visibility.Hidden);
        }

        private void goBackDialog()
        {
            AddStep("go back to v1", () => panel.GoBack.Value!(panel.Rows[1].Version));
            AddUntilStep("the dialog has it", () => DialogOverlay.CurrentDialog is GoBackDialog d && d.ChildrenOfType<PopupDialogOkButton>().First().Enabled.Value);
        }

        private string state() => ((IEditorReviewHost)Editor).EncodeCurrentState()!;

        private TypeBeatHitObject line() => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single();

        private string ids() => database.Run(r => string.Join(", ", r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single(s => s.OnlineID == (int)SET_ID).Beatmaps.ToList()
                                                                     .OrderBy(b => b.OnlineID).Select(b => $"{b.OnlineID} {b.DifficultyName}")));

        private bool flagged() => database.Run(r => r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single(s => s.OnlineID == (int)SET_ID).KeepsOnlineIds);

        private BeatmapInfo own(int onlineId) => beatmaps.QueryBeatmap(b => b.OnlineID == onlineId)!;

        private string read(long onlineId)
        {
            using var stream = storage.GetStorageForDirectory(@"files").GetStream(own((int)onlineId).File!.File.GetStoragePath());
            return Encoding.UTF8.GetString(stream.ReadAllBytesToArray());
        }

        private void importOwnCopy()
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-version-history-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            string package = Package(Path.Combine(directory, @"own.osz"), versions[1]);
            var set = new BeatmapImporter(storage, database).Import(new ImportTask(package)).GetResultSafely();
            Assert.That(set, Is.Not.Null);

            database.Write(r =>
            {
                var s = r.Find<BeatmapSetInfo>(set!.ID)!;
                s.OnlineID = (int)SET_ID;

                foreach (var beatmap in s.Beatmaps)
                {
                    beatmap.OnlineID = beatmap.DifficultyName == @"Extra" ? extra_id : (int)NORMAL_ID;
                    beatmap.OnlineMD5Hash = beatmap.MD5Hash;
                    beatmap.Status = BeatmapOnlineStatus.Pending;
                }

                s.Status = BeatmapOnlineStatus.Pending;
            });
        }

        private APIMapReviewList listing() => new APIMapReviewList
        {
            SetId = SET_ID,
            OwnerId = owner ? DummyAPIAccess.DUMMY_USER_ID : ReviewTestSetup.OWNER_ID,
            CanModerate = moderator,
            Reviewable = true,
            VersionNo = 2,
            Beatmaps =
            {
                new APIMapReviewBeatmap { Id = NORMAL_ID, Version = @"Normal", Checksum = MD5(normal2) },
                new APIMapReviewBeatmap { Id = extra_id, Version = @"Extra", Checksum = MD5(extra2) },
            },
        };

        private bool answer(APIRequest request)
        {
            switch (request)
            {
                case GetBeatmapSetVersionsRequest list:
                    Assert.That(list.SetId, Is.EqualTo(SET_ID));
                    list.TriggerSuccess(new APIBeatmapSetVersions
                    {
                        Versions = Enumerable.Range(1, versions.Length).Reverse().Select(no => new APIBeatmapSetVersion
                        {
                            VersionNo = no,
                            CreatedAt = DateTimeOffset.Now.AddDays(no - 10),
                            Uploader = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"mapper" },
                            Files = versions[no - 1].Select(f => (f.Name, Content: content(no, f.Name, f.Content))).Select(f => new APIMapReviewCopyFile { Filename = f.Name, Sha256 = SHA256(f.Content), Size = f.Content.Length }).ToList(),
                        }).ToList(),
                    });
                    return true;

                case DownloadBeatmapSetVersionFileRequest download:
                    if (holdDownloads)
                    {
                        lock (held) held.Add(download);
                        return true;
                    }

                    if (refuseDownloads)
                    {
                        download.TriggerFailure(new WebException("the server is down"));
                        return true;
                    }

                    var match = versions[download.VersionNo - 1].Select(f => (f.Name, Content: content(download.VersionNo, f.Name, f.Content))).FirstOrDefault(f => SHA256(f.Content) == download.Sha256);

                    if (match.Name == null)
                    {
                        download.TriggerFailure(new APIException("not found", null, HttpStatusCode.NotFound));
                        return true;
                    }

                    string path = Path.GetTempFileName();
                    File.WriteAllBytes(path, match.Content);
                    typeof(APIDownloadRequest).GetMethod("TriggerSuccess", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(string) })!.Invoke(download, new object[] { path });
                    return true;
            }

            return false;
        }
    }
}
