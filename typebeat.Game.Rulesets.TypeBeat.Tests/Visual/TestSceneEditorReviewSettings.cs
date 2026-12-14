// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Review flags on the fields of the setup and timing screens: while placing, those screens change nothing whatever is
    /// pressed, nothing on them keeps focus, and a click on a field opens a note on it; the flags show on their field's corner (five at most on
    /// one) and on the screen's tab; answered ones go until the tray brings them back; and the owner edits the screens as
    /// always, opening a flag from its icon.
    /// </summary>
    public partial class TestSceneEditorReviewSettings : EditorTestScene
    {
        private const string background_key = "setup/Resources/Background";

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
            beatmap.BeatmapInfo.Metadata.Title = "Review settings";
            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });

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
        public void TestPlacingOnSetupChangesNothingAndFlagsAField()
        {
            string before = string.Empty;
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            showScreen(EditorScreenMode.SongSetup);
            AddStep("note the map", () => before = snapshot());

            // Presses never give a field focus, but a field can take it by itself; it must not keep it while placing, or
            // what is typed would go into the map.
            AddStep("a text box on the screen takes focus", () =>
            {
                var box = field<FormTextBox>("Title").ChildrenOfType<TextBox>().Single();
                ((IFocusManager)InputManager).ChangeFocus(box);
            });
            AddAssert("the editor takes it straight back", () => InputManager.FocusedDrawable?.FindClosestParent<SetupScreen>(), () => Is.Null);

            AddStep("drag along the audio gain", () =>
            {
                var bar = gainSlider().ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(bar.BottomLeft + (bar.TopRight - bar.BottomLeft) * 0.1f);
                InputManager.PressButton(MouseButton.Left);
                InputManager.MoveMouseTo(bar.BottomLeft + (bar.TopRight - bar.BottomLeft) * 0.9f);
                InputManager.ReleaseButton(MouseButton.Left);
            });
            AddStep("double click the language dropdown", () =>
            {
                InputManager.MoveMouseTo(field<Drawable>("Language"));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });

            AddWaitStep("let any change land", 3);
            AddAssert("the map is unchanged", snapshot, () => Is.EqualTo(before));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);
            AddAssert("no dropdown opened", () => setup().ChildrenOfType<Menu>().All(m => m.State == MenuState.Closed));
            AddAssert("nothing flagged yet", () => ReviewSession.UnsentCount, () => Is.Zero);

            AddStep("click the background picker", () => click(background()));
            AddUntilStep("a flag opens on it", () => (popover = openPopover()!) != null);
            AddAssert("for the background", () => popover.Target.Anchor, () => Has.Property(nameof(APIMapReviewFlag.SettingScreen)).EqualTo(MapReviewWire.SCREEN_SETUP)
                                                                                  .And.Property(nameof(APIMapReviewFlag.SettingKey)).EqualTo(background_key)
                                                                                  .And.Property(nameof(APIMapReviewFlag.SettingLabel)).EqualTo("Resources: Background"));
            AddAssert("a note, with no other kind offered", () => popover.KindButton(ReviewFlagKind.Early).Parent?.IsPresent == false
                                                                    && popover.Kind.Value == ReviewFlagKind.Other
                                                                    && popover.DetailInput == ReviewDetailInput.Text);
            AddAssert("no file chooser opened", () => !Editor.ChildrenOfType<FormFileSelector.FileChooserPopover>().Any());

            AddStep("say what is wrong and add it", () =>
            {
                popover.DetailBox.Text = "There is no background, please add one.";
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("an unsent flag", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddAssert("a note on the background", () => ReviewSession.VisibleFlags.Single(f => f.IsDraft), () =>
                Has.Property(nameof(APIMapReviewFlag.Scope)).EqualTo(MapReviewWire.SCOPE_SETTING)
                   .And.Property(nameof(APIMapReviewFlag.Kind)).EqualTo(MapReviewWire.KIND_OTHER)
                   .And.Property(nameof(APIMapReviewFlag.SettingKey)).EqualTo(background_key)
                   .And.Property(nameof(APIMapReviewFlag.Text)).EqualTo("There is no background, please add one."));

            AddUntilStep("its icon is on the picker", () => layer().IconsOn(background_key).Count == 1 && layer().FieldOn(background_key) == background());
            AddAssert("in the picker's top right corner", () =>
            {
                var icon = layer().IconsOn(background_key).Single().ScreenSpaceDrawQuad.AABBFloat;
                var picker = background().ScreenSpaceDrawQuad.AABBFloat;
                return icon.Right <= picker.Right && icon.Top >= picker.Top && icon.Right > picker.Right - icon.Width * 2 && icon.Top < picker.Top + icon.Height;
            });
            AddAssert("and on the setup tab, not the timing one", () => layer().ShownOnTab(EditorScreenMode.SongSetup) == 1 && layer().ShownOnTab(EditorScreenMode.Timing) == 0);
            AddAssert("the map is still unchanged", snapshot, () => Is.EqualTo(before));
            AddAssert("still nothing unsaved", () => !Editor.HasUnsavedChanges);

            AddStep("click its icon", () => click(layer().IconsOn(background_key).Single()));
            AddUntilStep("the unsent flag opens", () => openPopover() is ReviewFlagPopover p && p.IsEditor && !p.Target.IsNew && p.RemoveButton.IsPresent);

            AddStep("click the section's heading", () => click(section<ResourcesSection>().ChildrenOfType<SectionHeader>().Single()));
            AddAssert("nothing opens there", () => openPopover(), () => Is.Null);

            AddStep("click the title box", () => click(field<FormTextBox>("Title")));
            AddUntilStep("a flag opens on the title", () => openPopover()?.Target.Anchor?.SettingKey, () => Is.EqualTo("setup/Metadata/Title"));
            AddAssert("and the box did not take focus", () => InputManager.FocusedDrawable?.FindClosestParent<SetupScreen>(), () => Is.Null);

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddUntilStep("the new flag's popover closes", () => openPopover(), () => Is.Null);
        }

        [Test]
        public void TestPlacingOnTimingChangesNothingAndFlagsAButton()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            showScreen(EditorScreenMode.Timing);

            AddStep("click Add at playhead", () => click(timingButton("Add at playhead")));
            AddUntilStep("a flag opens on the button", () => openPopover()?.Target.Anchor, () => Has.Property(nameof(APIMapReviewFlag.SettingScreen)).EqualTo(MapReviewWire.SCREEN_TIMING)
                                                                                                   .And.Property(nameof(APIMapReviewFlag.SettingKey)).EqualTo("timing/Add at playhead")
                                                                                                   .And.Property(nameof(APIMapReviewFlag.SettingLabel)).EqualTo("Add at playhead"));
            AddAssert("no timing section was added", () => EditorBeatmap.ControlPointInfo.TimingPoints.Count, () => Is.EqualTo(1));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestSixFlagsOnOneFieldShowFive()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("flag the background six times", () =>
            {
                for (int i = 0; i < 6; i++)
                    ReviewSession.AddDraft(ReviewTestSetup.CreateDraft(MapReviewWire.SCOPE_SETTING));
            });
            AddAssert("all six kept", () => ReviewSession.UnsentCount, () => Is.EqualTo(6));

            AddUntilStep("the setup tab shows five, from compose", () => layer().ShownOnTab(EditorScreenMode.SongSetup), () => Is.EqualTo(ReviewSettingsLayer.MAX_STACK));

            showScreen(EditorScreenMode.SongSetup);
            AddUntilStep("the picker shows five", () => layer().IconsOn(background_key).Count, () => Is.EqualTo(ReviewSettingsLayer.MAX_STACK));
            AddAssert("fanned out to the right, each over the one before", () =>
            {
                var icons = layer().IconsOn(background_key).Select(i => i.ScreenSpaceDrawQuad.AABBFloat).ToArray();
                return icons.Zip(icons.Skip(1)).All(p => p.Second.Left > p.First.Left && p.Second.Left < p.First.Right);
            });
            AddAssert("the tab's fan too", () =>
            {
                var icons = layer().TabIcons(EditorScreenMode.SongSetup).Select(i => i.ScreenSpaceDrawQuad.AABBFloat).ToArray();
                return icons.Zip(icons.Skip(1)).All(p => p.Second.Left > p.First.Left && p.Second.Left < p.First.Right);
            });
        }

        [Test]
        public void TestAnsweredFlagsGoUntilTheTrayBringsThemBack()
        {
            beOwnerWithSettingFlags();

            AddUntilStep("the tabs show the open ones", () => layer().ShownOnTab(EditorScreenMode.SongSetup) == 2 && layer().ShownOnTab(EditorScreenMode.Timing) == 1);

            showScreen(EditorScreenMode.SongSetup);
            AddUntilStep("the open flag is on the picker, the answered one is not", () => layer().IconsOn(background_key).Select(i => i.Key), () => Is.EqualTo(new[] { 9101L }));
            AddAssert("a flag on a field that is gone waits in the screen's top right corner", () =>
            {
                var icon = layer().ShownIconsFor(9104).Single().ScreenSpaceDrawQuad.Centre;
                var screen = setup().ScreenSpaceDrawQuad.AABBFloat;
                return layer().FieldOn("setup/Resources/Gone") == null && icon.X > screen.Centre.X && icon.Y < screen.Centre.Y;
            });

            AddStep("open the tray", () => click(Editor.ChildrenOfType<EditorReviewButton>().Single()));
            AddUntilStep("it offers to show answered flags", () => tray()?.ShowAnsweredToggle.IsPresent == true);
            AddStep("show answered flags", () => click(tray()!.ShowAnsweredToggle));
            AddUntilStep("the answered flag is back", () => layer().IconsOn(background_key).Select(i => i.Key), () => Is.EqualTo(new[] { 9101L, 9102L }));
            AddAssert("on the tab too", () => layer().ShownOnTab(EditorScreenMode.SongSetup), () => Is.EqualTo(3));
            AddStep("hide them again", () => click(tray()!.ShowAnsweredToggle));
            AddUntilStep("gone again", () => !ReviewSession.ShowAnswered.Value && layer().IconsOn(background_key).Count == 1);

            AddStep("close the tray", () => InputManager.Key(Key.Escape));
            AddUntilStep("tray closed", () => tray(), () => Is.Null);

            showScreen(EditorScreenMode.Timing);
            AddUntilStep("the timing flag is on the BPM box", () => layer().FieldOn("timing/BPM") is FormTextBox && layer().IconsOn("timing/BPM").Count == 1);
        }

        [Test]
        public void TestTheOwnerEditsAsUsualAndAnswersFromAnIcon()
        {
            ReviewFlagPopover popover = null!;

            beOwnerWithSettingFlags();
            showScreen(EditorScreenMode.SongSetup);
            AddUntilStep("the flag is on the picker", () => layer().IconsOn(background_key).Count, () => Is.EqualTo(1));

            AddStep("click the title box", () => click(field<FormTextBox>("Title")));
            AddUntilStep("it takes focus as always", () => InputManager.FocusedDrawable?.FindClosestParent<FormTextBox>(), () => Is.SameAs(field<FormTextBox>("Title")));
            AddAssert("and no flag opened", () => openPopover(), () => Is.Null);

            AddStep("click the flag", () => click(layer().IconsOn(background_key).Single()));
            AddUntilStep("it opens, offering Fixed", () => (popover = openPopover()!) != null && popover.FixedButton.IsPresent && popover.Target.Key == 9101);
            AddStep("fixed", () => popover.FixedButton.TriggerClick());
            AddUntilStep("sent as fixed", () => server.RequestsOf<ResolveMapReviewFlagRequest>().LastOrDefault()?.Status, () => Is.EqualTo(MapReviewWire.STATUS_FIXED));
            AddUntilStep("it leaves the picker and the tab", () => layer().IconsOn(background_key).Count == 0 && layer().ShownOnTab(EditorScreenMode.SongSetup) == 1);
            AddUntilStep("and its popover closes", () => openPopover(), () => Is.Null);
        }

        /// <summary>
        /// The owner's listing with, on the first review: an open and an answered flag on the background picker, one on
        /// the timing screen's BPM box, and one on a setup field that no longer exists. The first review is shown.
        /// </summary>
        private void beOwnerWithSettingFlags()
        {
            AddStep("be the owner, with setting flags", () =>
            {
                var list = ReviewTestSetup.OwnerList();

                list.Reviews[0].Flags.AddRange(new[]
                {
                    settingFlag(9101, MapReviewWire.SCREEN_SETUP, background_key, "Resources: Background"),
                    settingFlag(9102, MapReviewWire.SCREEN_SETUP, background_key, "Resources: Background", MapReviewWire.STATUS_FIXED),
                    settingFlag(9103, MapReviewWire.SCREEN_TIMING, "timing/BPM", "BPM"),
                    settingFlag(9104, MapReviewWire.SCREEN_SETUP, "setup/Resources/Gone", "Resources: Gone"),
                });

                server.List = list;
                ReviewSession.Refresh();
            });
            AddUntilStep("read as the owner", () => ReviewSession.IsOwner && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddStep("view the first review", () => ReviewSession.Select(501));
        }

        private static APIMapReviewFlag settingFlag(long id, string screen, string key, string label, string status = MapReviewWire.STATUS_OPEN)
        {
            var flag = ReviewTestSetup.CreateFlag(id, scope: MapReviewWire.SCOPE_SETTING, status: status);
            flag.SettingScreen = screen;
            flag.SettingKey = key;
            flag.SettingLabel = label;
            return flag;
        }

        private void showScreen(EditorScreenMode mode)
        {
            AddStep($"click the {mode} tab", () => click(Editor.ChildrenOfType<EditorScreenSwitcherControl>().Single().TabLabelFor(mode)!));
            AddUntilStep($"{mode} shown", () => Editor.Mode.Value == mode && Editor.ReadyForUse && (mode != EditorScreenMode.SongSetup || setup().ChildrenOfType<ResourcesSection>().Any()));
        }

        private void click(Drawable drawable)
        {
            InputManager.MoveMouseTo(drawable);
            InputManager.Click(MouseButton.Left);
        }

        private ReviewSettingsLayer layer() => Editor.ChildrenOfType<ReviewSettingsLayer>().Single();

        private ReviewFlagPopover? openPopover() => layer().PopoverAnchor.Popover is ReviewFlagPopover p && p.State.Value == Visibility.Visible ? p : null;

        private ReviewTrayPopover? tray() => Editor.ChildrenOfType<ReviewTrayPopover>().SingleOrDefault(t => t.State.Value == Visibility.Visible);

        private SetupScreen setup() => Editor.ChildrenOfType<SetupScreen>().Single();

        private T section<T>() where T : SetupSection => setup().ChildrenOfType<T>().Single();

        private T field<T>(string label) where T : Drawable => setup().ChildrenOfType<T>().First(f => ReviewSettingFields.IsCandidate(f) && ReviewSettingFields.LabelOf(f) == label);

        private Drawable background() => field<FormFileSelector>("Background");

        private SliderBar<double> gainSlider() => field<Drawable>("Audio gain").ChildrenOfType<SliderBar<double>>().First();

        private RoundedButton timingButton(string text) => Editor.ChildrenOfType<TimingScreen>().Single().ChildrenOfType<RoundedButton>().Single(b => b.Text.ToString() == text);

        /// <summary>
        /// Everything the setup and timing screens could change: the metadata, resources, timing and lines.
        /// </summary>
        private string snapshot()
        {
            var metadata = EditorBeatmap.Metadata;
            var lines = EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Select(h => $"{h.StartTime}:{h.Line.RawText}");

            return $"{metadata.Artist}|{metadata.Title}|{metadata.LanguageIDs}|{metadata.AudioGain}|{metadata.BackgroundFile}|{metadata.AudioFile}|{metadata.LyricFont}"
                   + $"#{string.Join(",", EditorBeatmap.ControlPointInfo.TimingPoints.Select(t => $"{t.Time}@{t.BeatLength}"))}#{string.Join("|", lines)}";
        }
    }
}
