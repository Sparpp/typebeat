// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Configuration.Presets;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.FirstRunSetup;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Play.Preview;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 586: the first-run setup's gameplay preset step. Opening it changes no setting; the highlight shows the
    /// selected preset when it is Minimal or Functional and neither otherwise, so a returning player with settings of
    /// their own sees nothing picked; clicking a preview selects that preset at once.
    /// </summary>
    public partial class TestSceneFirstRunGameplayPreset : OsuManualInputManagerTestScene
    {
        [Resolved]
        private OsuConfigManager gameConfig { get; set; } = null!;

        private readonly List<TemporaryNativeStorage> storages = new List<TemporaryNativeStorage>();

        private GameplayPresetManager? presets;
        private ScreenStack stack = null!;
        private ScreenGameplayPreset step = null!;

        private Dictionary<string, string> settingsBefore = null!;

        private TypeBeatRulesetConfigManager rulesetConfig => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("clear", () =>
            {
                Clear();
                presets?.Dispose();
            });

            AddStep("every setting at its default", () =>
            {
                gameConfig.ResetToDefaults();
                rulesetConfig.ResetToDefaults();
            });

            AddStep("the presets of a new install", () =>
            {
                var storage = new TemporaryNativeStorage($"{nameof(TestSceneFirstRunGameplayPreset)}-{Guid.NewGuid():N}");
                storages.Add(storage);

                presets = new GameplayPresetManager(storage, false, schema =>
                    GameplayPresetBindings.Resolve(schema, gameConfig, new Dictionary<string, INamedSettingSource?> { ["typebeat"] = rulesetConfig }));
                presets.EnsureInitialised();
            });
        }

        [Test]
        public void TestANewInstallSeesMinimalPickedAndOpeningChangesNothing()
        {
            AddAssert("Minimal is selected", () => presets!.Current.Value, () => Is.SameAs(presets!.Minimal));

            noteTheSettings();
            showStep();

            AddAssert("Minimal is highlighted", highlighted, () => Is.EqualTo(new[] { presets!.Minimal }));
            AddAssert("no setting moved", allSettings, () => Is.EqualTo(settingsBefore));
            AddAssert("Minimal is still selected", () => presets!.Current.Value, () => Is.SameAs(presets!.Minimal));
        }

        [Test]
        public void TestAReturningPlayerOnCustomSeesNeitherPickedAndKeepsTheirSettings()
        {
            AddStep("the player has settings of their own", () => rulesetConfig.SetValue(TypeBeatRulesetSetting.LineSpacing, 150f));
            AddAssert("Custom is selected", () => presets!.Current.Value, () => Is.SameAs(presets!.Custom));

            noteTheSettings();
            showStep();

            AddAssert("neither is highlighted", highlighted, () => Is.Empty);
            AddAssert("no setting moved", allSettings, () => Is.EqualTo(settingsBefore));
            AddAssert("Custom is still selected", () => presets!.Current.Value, () => Is.SameAs(presets!.Custom));
        }

        [Test]
        public void TestTheHighlightFollowsTheSelection()
        {
            showStep();

            AddStep("select Functional elsewhere", () => presets!.Select(presets.Functional));
            AddAssert("Functional is highlighted", highlighted, () => Is.EqualTo(new[] { presets!.Functional }));

            AddStep("change a setting", () => rulesetConfig.SetValue(TypeBeatRulesetSetting.LineSpacing, 150f));
            AddAssert("Custom: neither is highlighted", highlighted, () => Is.Empty);

            AddStep("name it", () => presets!.SaveCustomAs("Mine"));
            AddAssert("a named preset: neither is highlighted", highlighted, () => Is.Empty);

            AddStep("select Minimal elsewhere", () => presets!.Select(presets.Minimal));
            AddAssert("Minimal is highlighted", highlighted, () => Is.EqualTo(new[] { presets!.Minimal }));
        }

        [Test]
        public void TestClickingAPreviewSelectsItsPreset()
        {
            showStep();

            click(() => presets!.Functional);
            AddAssert("Functional is selected", () => presets!.Current.Value, () => Is.SameAs(presets!.Functional));
            AddAssert("and applied", () => rulesetConfig.Get<bool>(TypeBeatRulesetSetting.ApproachBars), () => Is.True);
            AddAssert("Functional is highlighted", highlighted, () => Is.EqualTo(new[] { presets!.Functional }));

            click(() => presets!.Minimal);
            AddAssert("Minimal is selected", () => presets!.Current.Value, () => Is.SameAs(presets!.Minimal));
            AddAssert("and applied", () => presets!.Settings.All(s => s.CurrentDigit == s.DefaultDigit));
            AddAssert("Minimal is highlighted", highlighted, () => Is.EqualTo(new[] { presets!.Minimal }));
        }

        private void showStep()
        {
            AddStep("show the step", () => Child = new DependencyProvidingContainer
            {
                RelativeSizeAxes = Axes.Both,
                CachedDependencies = new (Type, object)[]
                {
                    (typeof(GameplayPresetManager), presets!),
                    (typeof(OverlayColourProvider), new OverlayColourProvider(OverlayColourScheme.Purple)),
                },
                Child = stack = new ScreenStack { RelativeSizeAxes = Axes.Both },
            });

            AddStep("push it", () => stack.Push(step = new ScreenGameplayPreset()));
            AddUntilStep("both previews are playing", () => step.IsLoaded && choices().Count() == 2 && choices().All(isPlaying));
        }

        private void click(Func<GameplayPreset> preset)
        {
            AddStep("click a preview", () =>
            {
                InputManager.MoveMouseTo(choices().Single(c => c.Preset == preset()).ChildrenOfType<GameplayPreview>().Single());
                InputManager.Click(MouseButton.Left);
            });
        }

        private IEnumerable<ScreenGameplayPreset.PresetChoice> choices() => step.ChildrenOfType<ScreenGameplayPreset.PresetChoice>();

        private GameplayPreset[] highlighted() => choices().Where(c => c.Selected).Select(c => c.Preset).ToArray();

        private static bool isPlaying(ScreenGameplayPreset.PresetChoice choice)
        {
            var playback = choice.ChildrenOfType<GameplayPreviewPlayback>().SingleOrDefault();

            return playback?.IsLoaded == true
                   && ((TypeBeatPlayfield)playback.DrawableRuleset.Playfield).Engine.Lines.SelectMany(l => l.Cells).Any(c => c.State == CellState.Correct);
        }

        private void noteTheSettings() => AddStep("note the settings", () => settingsBefore = allSettings());

        /// <summary>Every game and ruleset setting the player has, as text.</summary>
        private Dictionary<string, string> allSettings()
        {
            var values = new Dictionary<string, string>();

            foreach (var (prefix, source) in new (string, INamedSettingSource)[] { ("game", gameConfig), ("typebeat", rulesetConfig) })
            {
                foreach (string name in source.SettingNames)
                    values[$"{prefix}:{name}"] = string.Format(CultureInfo.InvariantCulture, "{0}", source.FindSetting(name));
            }

            return values;
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            presets?.Dispose();

            foreach (var storage in storages)
                storage.Dispose();
        }
    }
}
