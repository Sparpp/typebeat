// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Audio;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The keyboard hitsounds are the gameplay samples of type!beat, so the hitsound volume is theirs and
    /// the effect volume no longer is. The hitsound volume is carried by the gameplay audio mixer a ruleset's
    /// playfield sits in, which only reaches a sample played from inside it: the clicks are drawable samples
    /// under that mixer, read from a store the effect volume is not applied to.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneKeyboardHitsoundVolume : OsuTestScene
    {
        private DrawableTypeBeatRuleset drawableRuleset = null!;

        [Resolved]
        private AudioManager audio { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private KeyboardHitsounds hitsounds => drawableRuleset.ChildrenOfType<KeyboardHitsounds>().Single();
        private DrawableAudioMixer gameplayMixer => (DrawableAudioMixer)drawableRuleset.Audio;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("create drawable ruleset", () =>
            {
                var ruleset = new TypeBeatRuleset();

                var line = new LyricLine
                {
                    RawText = "banana cake",
                    StartTime = 0,
                    EndTime = 9000,
                    SingEndTime = 5000,
                    Units = new[]
                    {
                        new TimedUnit { Text = "banana", StartTime = 2000, EndTime = 3000 },
                        new TimedUnit { Text = "cake", StartTime = 3500, EndTime = 4500 },
                    },
                };

                var beatmap = new Beatmap
                {
                    HitObjects =
                    {
                        new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word },
                    },
                };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>());

                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(playable),
                };
            });

            AddUntilStep("ruleset loaded", () => drawableRuleset.IsLoaded && hitsounds.IsLoaded);
        }

        [TearDownSteps]
        public void TearDownSteps()
        {
            AddStep("restore the volumes", () =>
            {
                config.GetBindable<double>(OsuSetting.HitsoundVolume).SetDefault();
                audio.VolumeSample.SetDefault();
            });
        }

        /// <summary>Conductor all but stops the song while a player falls behind, so the song says nothing about how far apart two keys were.</summary>
        [Test]
        public void TestEveryKeyClicksWhileTheSongStandsStill()
        {
            TypingEngine engine = null!;
            KeyboardHitsounds slow = null!;

            AddStep("clicks of a song that stands still", () =>
            {
                engine = new TypingEngine(new LyricBeatmap
                {
                    Metadata = new LyricBeatmapMetadata { Artist = "Test", Title = "Song", FolderPath = @"X:\nowhere", AudioFileName = "a.mp3" },
                    Lines = new List<LyricLine>
                    {
                        new LyricLine
                        {
                            RawText = "aaaa", StartTime = 0, EndTime = 9000, SingEndTime = 5000,
                            Units = new[] { new TimedUnit { Text = "aaaa", StartTime = 1000, EndTime = 3000 } },
                        },
                    },
                    Granularity = TimingGranularity.Word,
                });
                engine.Update(1000);

                var settings = new TypeBeatRulesetConfigManager(null, new TypeBeatRuleset().RulesetInfo);
                settings.SetValue(TypeBeatRulesetSetting.KeyboardHitsoundMode, KeyboardHitsoundMode.PerCharacter);

                Child = new DependencyProvidingContainer
                {
                    CachedDependencies = new (System.Type, object)[] { (typeof(TypeBeatRulesetConfigManager), settings) },
                    Clock = new FramedClock(new ManualClock { CurrentTime = 1000, IsRunning = true }),
                    Child = slow = new KeyboardHitsounds(engine),
                };
            });
            AddUntilStep("loaded", () => slow.IsLoaded);

            AddStep("two keys at one moment", () =>
            {
                engine.ProcessKey('a', 1000);
                engine.ProcessKey('a', 1000);
            });
            AddAssert("one click", () => slow.PlayCount, () => Is.EqualTo(1));

            AddWaitStep("wait", 5);
            AddStep("the next key", () => engine.ProcessKey('a', 1001));
            AddAssert("clicks", () => slow.PlayCount, () => Is.EqualTo(2));
        }

        [Test]
        public void TestTheClicksPlayInsideTheGameplayMixer()
        {
            AddAssert("one drawable sample per click of the set", () => hitsounds.ChildrenOfType<DrawableSample>().Count(), () => Is.EqualTo(8));
            AddAssert("each under the gameplay mixer", () => hitsounds.ChildrenOfType<DrawableSample>().All(s => s.FindClosestParent<DrawableAudioMixer>() == gameplayMixer));
        }

        [Test]
        public void TestTheGameplayMixerCarriesTheHitsoundVolume()
        {
            AddStep("hitsound volume 0.3", () => config.SetValue(OsuSetting.HitsoundVolume, 0.3));
            AddAssert("the mixer is at 0.3", () => gameplayMixer.Volume.Value, () => Is.EqualTo(0.3).Within(0.0001));

            AddStep("hitsound volume 0.9", () => config.SetValue(OsuSetting.HitsoundVolume, 0.9));
            AddAssert("the mixer is at 0.9", () => gameplayMixer.Volume.Value, () => Is.EqualTo(0.9).Within(0.0001));
        }

        [Test]
        public void TestTheEffectVolumeDoesNotReachTheClicks()
        {
            double clicksBefore = 0;
            double effectsBefore = 0;

            AddStep("effect volume 1", () => audio.VolumeSample.Value = 1);
            AddUntilStep("effects settled", () => Math.Abs(audio.Samples.AggregateVolume.Value - audio.AggregateVolume.Value) < 0.0001);

            AddStep("note both", () =>
            {
                clicksBefore = hitsounds.SampleStore!.AggregateVolume.Value;
                effectsBefore = audio.Samples.AggregateVolume.Value;
            });

            AddStep("effect volume 0.25", () => audio.VolumeSample.Value = 0.25);
            AddUntilStep("the effect samples are quieter", () => audio.Samples.AggregateVolume.Value, () => Is.EqualTo(effectsBefore * 0.25).Within(0.0001));
            AddAssert("the clicks are not", () => hitsounds.SampleStore!.AggregateVolume.Value, () => Is.EqualTo(clicksBefore).Within(0.0001));
        }
    }
}
