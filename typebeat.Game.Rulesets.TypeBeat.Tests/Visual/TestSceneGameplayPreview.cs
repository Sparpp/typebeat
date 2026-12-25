// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Configuration.Presets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Play.Preview;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 586: a gameplay preview autoplays type!beat's demo with a preset's settings, on configs of its own, and
    /// leaves the real game alone: the player's settings, the game's beatmap, ruleset and mods, and the sound (no
    /// keyboard clicks, no typing counters). It loops by itself.
    /// </summary>
    public partial class TestSceneGameplayPreview : OsuTestScene
    {
        [Resolved]
        private OsuConfigManager gameConfig { get; set; } = null!;

        private readonly List<TemporaryNativeStorage> storages = new List<TemporaryNativeStorage>();

        private GameplayPresetManager? presets;
        private GameplayPreview preview = null!;

        private Dictionary<string, string> settingsBefore = null!;
        private WorkingBeatmap beatmapBefore = null!;
        private RulesetInfo rulesetBefore = null!;
        private IReadOnlyList<Mod> modsBefore = null!;

        private TypeBeatRulesetConfigManager rulesetConfig => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        private TypeBeatRulesetConfigManager previewRulesetConfig => (TypeBeatRulesetConfigManager)preview.RulesetConfig!;

        private GameplayPreviewPlayback playback => preview.ChildrenOfType<GameplayPreviewPlayback>().Single();

        private TypingEngine engine => ((TypeBeatPlayfield)playback.DrawableRuleset.Playfield).Engine;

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
                var storage = new TemporaryNativeStorage($"{nameof(TestSceneGameplayPreview)}-{Guid.NewGuid():N}");
                storages.Add(storage);

                presets = new GameplayPresetManager(storage, false, schema =>
                    GameplayPresetBindings.Resolve(schema, gameConfig, new Dictionary<string, INamedSettingSource?> { ["typebeat"] = rulesetConfig }));
                presets.EnsureInitialised();
            });
        }

        [Test]
        public void TestFunctionalPlaysOnSettingsOfItsOwn()
        {
            noteTheGame();
            show(() => presets!.Export(presets.Functional));

            AddAssert("its config holds Functional", () => previewRulesetConfig.Get<bool>(TypeBeatRulesetSetting.ApproachBars)
                                                         && preview.GameConfig!.Get<double>(OsuSetting.DimLevel) == 0.65);
            AddAssert("and gameplay reads it", () => engine.SpaceSkipsWord, () => Is.True);
            AddAssert("while the player's stays off", () => rulesetConfig.Get<bool>(TypeBeatRulesetSetting.SpaceSkipsWord), () => Is.False);

            assertTheGameUntouched();
        }

        [Test]
        public void TestMinimalIsTheDefaultsWhateverThePlayerHas()
        {
            AddStep("the player has settings of their own", () =>
            {
                rulesetConfig.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, true);
                rulesetConfig.SetValue(TypeBeatRulesetSetting.CaretStyle, CaretStyle.Block);
                gameConfig.SetValue(OsuSetting.DimLevel, 0.9);
            });

            noteTheGame();
            show(() => presets!.Export(presets.Minimal));

            AddAssert("its configs are at their defaults", () => previewRulesetConfig.SettingNames.All(n => previewRulesetConfig.FindSetting(n) is IHasDefaultValue { IsDefault: true })
                                                               && preview.GameConfig!.GetBindable<double>(OsuSetting.DimLevel).IsDefault);
            AddAssert("and gameplay reads them", () => engine.SpaceSkipsWord, () => Is.False);

            assertTheGameUntouched();
        }

        [Test]
        public void TestThePreviewIsSilentAndHasNoHud()
        {
            show(() => presets!.Export(presets.Functional));

            AddAssert("sample playback is disabled for the demo", () => preview.Dependencies.Get<ISamplePlaybackDisabler>()?.SamplePlaybackDisabled.Value, () => Is.True);
            AddAssert("no keyboard clicks", () => preview.ChildrenOfType<KeyboardHitsounds>(), () => Is.Empty);
            AddAssert("no typing counters", () => preview.ChildrenOfType<TypeBeatHudOverlay>(), () => Is.Empty);
        }

        [Test]
        public void TestTheDemoLoops()
        {
            noteTheGame();
            show(() => presets!.Export(presets.Functional));

            AddStep("go to a second before the end", () => playback.Seek(TypeBeatGameplayPreview.LOOP_END - 1000));
            AddUntilStep("the demo finished", () => engine.Lines.SelectMany(l => l.Cells).Where(c => c.IsTypeable).All(c => c.State == CellState.Correct));
            AddUntilStep("it went back to its start", () => playback.CurrentTime, () => Is.LessThan(0));
            AddUntilStep("the lyric is untyped again", () => engine.Lines[0].Cells[0].State, () => Is.EqualTo(CellState.Untyped));
            AddUntilStep("and typed again", () => engine.Lines[0].Cells[0].State, () => Is.EqualTo(CellState.Correct));

            assertTheGameUntouched();
        }

        /// <summary>The loop goes from the last line to before the first, where nothing is sung yet and nothing is underlined.</summary>
        [Test]
        public void TestNothingIsUnderlinedAsTheDemoStartsOver()
        {
            float[]? underlined = null;

            show(() => presets!.Export(presets.Functional));

            AddStep("go to a second before the end", () => playback.Seek(TypeBeatGameplayPreview.LOOP_END - 1000));
            AddUntilStep("a line is underlined", () => rows().Any(d => d.SweepFillWidth > 0) && engine.NextUnsealedLineIndex == 1);
            AddUntilStep("it went back to its start", () =>
            {
                if (engine.NextUnsealedLineIndex != 0)
                    return false;

                underlined ??= rows().Select(d => d.SweepFillWidth).ToArray();
                return true;
            });
            AddAssert("nothing is underlined", () => underlined, () => Is.All.Zero);

            LyricLineDisplay[] rows() => playback.ChildrenOfType<LyricLineDisplay>().ToArray();
        }

        private void noteTheGame() => AddStep("note the game's settings, beatmap, ruleset and mods", () =>
        {
            settingsBefore = allSettings();
            beatmapBefore = Beatmap.Value;
            rulesetBefore = Ruleset.Value;
            modsBefore = SelectedMods.Value;
        });

        private void show(Func<string> code)
        {
            AddStep("show the preview", () => Child = preview = new GameplayPreview(code())
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Size = GameplayPreview.VIRTUAL_SIZE / 2,
            });

            AddUntilStep("autoplay is typing", () => preview.IsLoaded
                                                     && engine.Lines.SelectMany(l => l.Cells).Any(c => c.State == CellState.Correct));
        }

        private void assertTheGameUntouched()
        {
            AddAssert("no setting of the player's moved", allSettings, () => Is.EqualTo(settingsBefore));
            AddAssert("the game's beatmap, ruleset and mods are as they were", () => ReferenceEquals(Beatmap.Value, beatmapBefore)
                                                                                   && ReferenceEquals(Ruleset.Value, rulesetBefore)
                                                                                   && ReferenceEquals(SelectedMods.Value, modsBefore));
        }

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
