// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.Components.Timelines.Summary;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users;
using osuTK.Input;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// While a reviewer places flags on someone else's map the editor refuses every change to it, by hotkey and
    /// by menu alike, and hides the ruleset's bottom-bar action; the tabs stay, and the setup and timing screens open
    /// read-only without changing the map. Asking to drop unsaved changes in order to place comes back up on Compose,
    /// locked, even from Setup. Others see the player as reviewing the map for exactly as long as they place.
    /// </summary>
    public partial class TestSceneEditorReviewLock : EditorTestScene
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
            beatmap.BeatmapInfo.Metadata.Title = "Review lock";

            addLine(beatmap, 0, "hello world", 1000, 3000);
            addLine(beatmap, 1, "second line", 3000, 5000);

            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, string text, double start, double end)
        {
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Granularity = TimingGranularity.Line,
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = end,
                    Units = new[] { new TimedUnit { Text = text, StartTime = start, EndTime = end } },
                },
            });
        }

        public override void SetUpSteps()
        {
            // Installed before the editor loads: the session reads the listing as the first editor attaches, and the
            // File menu only offers Submit when an upload service is configured.
            AddStep("serve reviews as a reviewer gets them", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };
                dummyApi.Endpoints.BeatmapSubmissionServiceUrl = @"http://localhost/bss";

                server = new ReviewTestSetup();
                server.Install(dummyApi);
                ReviewTestSetup.ClearReviewFiles(storage);
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
        }

        [Test]
        public void TestLockRefusesEveryChange()
        {
            AddUntilStep("compose published its bottom-bar action", () => Editor.RulesetAction.Visible.Value && actionButton().Alpha == 1);

            AddStep("retime a word", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, lineAt(0), 0, 1600));
            AddStep("save", () => Editor.Save());
            AddAssert("clean, with something to undo", () => !Editor.HasUnsavedChanges && !menu(CommonStrings.Undo).Action.Disabled);
            AddAssert("save, export, timing and bookmarks are on", () => new[]
            {
                menu(WebCommonStrings.ButtonsSave), menu(EditorStrings.ExportForEditing), menu(TimingMenuItems.BPM_OFFSET),
                menu(EditorStrings.SetPreviewPointToCurrent), menu(EditorStrings.AddBookmark), menu(EditorStrings.SubmitBeatmap),
            }.All(i => !i.Action.Disabled));

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddAssert("locked", () => ReviewSession.Locked.Value);

            string before = string.Empty;
            int saves = 0;
            IScreen? screen = null;

            AddStep("note the map", () =>
            {
                before = snapshot();
                screen = Stack.CurrentScreen;
                Editor.Saved += () => saves++;
            });

            AddAssert("every changing menu item is off", () => refusedItems().Where(i => !i.Action.Disabled).Select(i => i.Text.Value.ToString()), () => Is.Empty);
            AddAssert("copy and paste act on the flags", () => menu("Copy flags") != null && menu("Paste flags") != null);

            AddStep("press every refused hotkey", () =>
            {
                foreach (var action in new[] { PlatformAction.Undo, PlatformAction.Redo, PlatformAction.Cut, PlatformAction.Save })
                    Editor.OnPressed(new KeyBindingPressEvent<PlatformAction>(new InputState(), action));

                foreach (var action in new[]
                         {
                             GlobalAction.EditorCloneSelection, GlobalAction.EditorPaste, GlobalAction.EditorPasteTimings, GlobalAction.EditorDiscardUnsavedChanges,
                             GlobalAction.EditorSubmitBeatmap,
                         })
                    Editor.OnPressed(new KeyBindingPressEvent<GlobalAction>(new InputState(), action));

                var bookmarks = Editor.ChildrenOfType<BookmarkController>().Single();
                bookmarks.OnPressed(new KeyBindingPressEvent<GlobalAction>(new InputState(), GlobalAction.EditorAddBookmark));
                bookmarks.OnPressed(new KeyBindingPressEvent<GlobalAction>(new InputState(), GlobalAction.EditorRemoveClosestBookmark));
            });
            AddStep("press ctrl+z on the keyboard", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.Z);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddStep("click every refused menu item anyway", () =>
            {
                foreach (var item in refusedItems())
                    item.Action.Value?.Invoke();
            });

            AddAssert("the map is unchanged", snapshot, () => Is.EqualTo(before));
            AddAssert("still clean", () => !Editor.HasUnsavedChanges);
            AddAssert("nothing saved", () => saves, () => Is.Zero);
            AddAssert("no dialog asked", () => DialogOverlay.CurrentDialog, () => Is.Null);
            AddAssert("still in the editor", () => Stack.CurrentScreen, () => Is.SameAs(screen));

            AddAssert("bottom-bar action hidden though still published", () => Editor.RulesetAction.Visible.Value && actionButton().Alpha == 0 && actionButton().Width == 0);

            // The setup and timing screens open read-only (the review layer takes their presses, the editor their keys),
            // and opening them changes nothing: no normalisation or defaulting of a field may mark the map unsaved.
            AddAssert("mode tabs shown", () => Editor.ChildrenOfType<EditorScreenSwitcherControl>().Single().Alpha, () => Is.EqualTo(1));
            AddStep("setup by its hotkey", () => Editor.OnPressed(new KeyBindingPressEvent<GlobalAction>(new InputState(), GlobalAction.EditorSetupMode)));
            AddUntilStep("setup shown", () => Editor.Mode.Value == EditorScreenMode.SongSetup && Editor.ChildrenOfType<SetupScreen>().Any(s => s.IsLoaded));
            AddStep("timing through the BPM / Offset item", () => menu(TimingMenuItems.BPM_OFFSET).Action.Value?.Invoke());
            AddUntilStep("timing shown", () => Editor.Mode.Value == EditorScreenMode.Timing && Editor.ReadyForUse);
            AddAssert("a reload would come back on timing", () => Editor.GetState().Mode, () => Is.EqualTo(EditorScreenMode.Timing));
            AddWaitStep("let both screens settle", 5);
            AddAssert("the map is still unchanged", snapshot, () => Is.EqualTo(before));
            AddAssert("and still clean", () => !Editor.HasUnsavedChanges);
            AddAssert("so placing can go on", () => ReviewSession.Locked.Value && ReviewSession.PlacingBlocker == null);
            AddStep("back to compose by its tab", () => Editor.ChildrenOfType<EditorScreenSwitcherControl>().Single().Current.Value = EditorScreenMode.Compose);
            AddUntilStep("compose shown", () => Editor.Mode.Value == EditorScreenMode.Compose && Editor.ReadyForUse);

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddAssert("tabs back", () => Editor.ChildrenOfType<EditorScreenSwitcherControl>().Single().Alpha, () => Is.EqualTo(1));
            AddAssert("bottom-bar action back", () => actionButton().Alpha, () => Is.EqualTo(1));
            AddAssert("undo on again", () => !menu(CommonStrings.Undo).Action.Disabled);
            AddStep("undo", () => Editor.Undo());
            AddUntilStep("the retime is undone", () => lineAt(0).Line.Units[0].StartTime, () => Is.EqualTo(1000));
        }

        [Test]
        public void TestDiscardChangesAndPlaceFromSetupLandsOnComposeLocked()
        {
            TestEditor? first = null;

            AddStep("go to setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup shown", () => Editor.ChildrenOfType<SetupScreen>().Any(s => s.IsLoaded));

            AddStep("leave an unsaved change", () => TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, lineAt(0), 0, 1600));
            AddAssert("which leaves the copy with unsaved changes", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.UnsavedChanges));

            AddStep("drop the changes and place", () =>
            {
                first = Editor;
                ReviewSession.DiscardChangesAndPlace();
            });
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DiscardUnsavedChangesDialog);
            AddStep("forget the changes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());

            AddUntilStep("a new editor is up", () => Editor != first && Editor.ReadyForUse);
            AddAssert("placing", () => ReviewSession.Mode.Value == ReviewSessionMode.Placing && ReviewSession.Locked.Value);
            AddAssert("on compose", () => Editor.Mode.Value, () => Is.EqualTo(EditorScreenMode.Compose));
            AddAssert("setup never built", () => !Editor.ChildrenOfType<SetupScreen>().Any());
            AddAssert("mode tabs shown", () => Editor.ChildrenOfType<EditorScreenSwitcherControl>().Single().Alpha, () => Is.EqualTo(1));
            AddUntilStep("compose published its action", () => Editor.RulesetAction.Visible.Value);
            AddAssert("bottom-bar action hidden", () => actionButton().Alpha, () => Is.Zero);
            AddAssert("the new editor shows reviewing", activity, () => Is.TypeOf<UserActivity.ReviewingBeatmap>());
        }

        [Test]
        public void TestActivityIsReviewingWhilePlacing()
        {
            AddAssert("modding someone else's map", activity, () => Is.TypeOf<UserActivity.ModdingBeatmap>());

            AddStep("view a review", () => ReviewSession.Select(501));
            AddAssert("viewing", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Viewing));
            AddAssert("still modding", activity, () => Is.TypeOf<UserActivity.ModdingBeatmap>());

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddAssert("reviewing", activity, () => Is.TypeOf<UserActivity.ReviewingBeatmap>());

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddAssert("modding again", activity, () => Is.TypeOf<UserActivity.ModdingBeatmap>());
        }

        private UserActivity? activity() => ((IOsuScreen)Editor).Activity.Value;

        private TypeBeatHitObject lineAt(int index) => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single(h => h.LineIndex == index);

        private RulesetActionButton actionButton() => Editor.ChildrenOfType<RulesetActionButton>().Single();

        /// <summary>
        /// Everything the map is made of that the refused actions could touch.
        /// </summary>
        private string snapshot()
        {
            var lines = EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>()
                                     .Select(h => $"{h.StartTime}:{h.Line.RawText}:{string.Join(",", h.Line.Units.Select(u => $"{u.StartTime}-{u.EndTime}"))}");

            return $"{string.Join("|", lines)}#{string.Join(",", EditorBeatmap.Bookmarks)}#{EditorBeatmap.PreviewTime.Value}";
        }

        private IEnumerable<MenuItem> allItems() => flatten(Editor.ChildrenOfType<EditorMenuBar>().Single().Items);

        private static IEnumerable<MenuItem> flatten(IEnumerable<MenuItem> items) => items.SelectMany(i => new[] { i }.Concat(flatten(i.Items)));

        private MenuItem menu(osu.Framework.Localisation.LocalisableString text) => menu(text.ToString());

        private MenuItem menu(string text) => allItems().Single(i => i.Text.Value.ToString() == text);

        /// <summary>
        /// Every menu item that changes the map, its file or its difficulties: the Edit menu but Copy (and Copy flags and
        /// Paste flags, which Copy and Paste are while placing), the File menu's create, delete, save, discard, export and
        /// submit, and the Timing menu's preview point and bookmark edits. (BPM / Offset only opens the timing screen, which
        /// is read-only while placing.)
        /// </summary>
        private IEnumerable<MenuItem> refusedItems()
        {
            string[] kept = { CommonStrings.Copy.ToString(), "Copy flags", "Paste flags" };
            var edit = menu(CommonStrings.MenuBarEdit).Items.OfType<EditorMenuItem>().Where(i => !kept.Contains(i.Text.Value.ToString()));

            return edit.Concat(menu(EditorStrings.CreateNewDifficulty).Items)
                       .Concat(new[]
                       {
                           menu(EditorStrings.DeleteDifficulty),
                           menu(WebCommonStrings.ButtonsSave),
                           menu(GlobalActionKeyBindingStrings.EditorDiscardUnsavedChanges),
                           menu(EditorStrings.ExportForEditing),
                           menu(EditorStrings.SubmitBeatmap),
                           menu(EditorStrings.SetPreviewPointToCurrent),
                           menu(EditorStrings.AddBookmark),
                           menu(EditorStrings.RemoveClosestBookmark),
                           menu(EditorStrings.ResetBookmarks),
                       });
        }
    }
}
