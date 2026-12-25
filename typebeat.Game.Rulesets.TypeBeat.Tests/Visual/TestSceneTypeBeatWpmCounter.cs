// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatWpmCounter : OsuTestScene
    {
        private DrawableTypeBeatRuleset drawableRuleset = null!;
        private ManualClock clock = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;
        private TypingEngine engine => ((TypeBeatPlayfield)drawableRuleset.Playfield).Engine;
        private TypeBeatWpmCounter counter => drawableRuleset.ChildrenOfType<TypeBeatWpmCounter>().Single();

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("raw wpm off by default", () => config.SetValue(TypeBeatRulesetSetting.ShowRawWpm, false));

            AddStep("create drawable ruleset on a manual clock", () =>
            {
                var ruleset = new TypeBeatRuleset();
                var line = new LyricLine
                {
                    RawText = "abcdef",
                    StartTime = 1000,
                    EndTime = 10000,
                    SingEndTime = 9000,
                    Units = new[] { new TimedUnit { Text = "abcdef", StartTime = 1000, EndTime = 9000 } },
                };

                var beatmap = new Beatmap
                {
                    HitObjects = new List<Rulesets.Objects.HitObject>
                    {
                        new TypeBeatHitObject
                        {
                            StartTime = line.StartTime,
                            LineIndex = 0,
                            Line = line,
                            Granularity = TimingGranularity.Line,
                        },
                    },
                };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>());
                clock = new ManualClock { CurrentTime = 1000, Rate = 1 };
                drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(playable);
                Child = drawableRuleset;
                drawableRuleset.Playfield.Clock = new FramedClock(clock);
            });

            AddUntilStep("wpm counter loaded and line active", () =>
                drawableRuleset.ChildrenOfType<TypeBeatWpmCounter>().SingleOrDefault()?.IsLoaded == true
                && engine.ActiveLineIndex == 0
                && engine.LastUpdateTime == 1000);
        }

        [Test]
        public void TestCounterUpdatesOnPressAndTogglesRawWpmLive()
        {
            AddStep("type 'a' at 1000 ms", () => engine.ProcessKey('a', 1000));
            AddUntilStep("shows 0 after first press", () => counter.DisplayedText == "0");

            AddStep("advance clock to 1500 ms", () => clock.CurrentTime = 1500);
            AddUntilStep("engine ticked to 1500 ms", () => engine.LastUpdateTime == 1500);
            AddStep("type wrong 'x' at 1500 ms", () => engine.ProcessKey('x', 1500));
            AddUntilStep("net wpm stays 0 after wrong press", () => counter.DisplayedText == "0");

            AddStep("enable raw wpm", () => config.SetValue(TypeBeatRulesetSetting.ShowRawWpm, true));
            AddUntilStep("raw wpm shows 24 immediately", () => counter.DisplayedText == "24");

            AddStep("advance clock to 2000 ms", () => clock.CurrentTime = 2000);
            AddUntilStep("engine ticked to 2000 ms", () => engine.LastUpdateTime == 2000);
            AddStep("backspace and type 'b' at 2000 ms", () =>
            {
                engine.ProcessBackspace();
                engine.ProcessKey('b', 2000);
            });
            AddUntilStep("raw wpm stays 24 (2 gaps in 1000 ms)", () => counter.DisplayedText == "24");

            AddStep("disable raw wpm", () => config.SetValue(TypeBeatRulesetSetting.ShowRawWpm, false));
            AddUntilStep("net wpm shows 12 immediately (1 gap in 1000 ms)", () => counter.DisplayedText == "12");
        }
    }
}
