// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatStageWindow : OsuTestScene
    {
        private DrawableTypeBeatRuleset drawableRuleset = null!;
        private ManualClock manualClock = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private TypingEngine engine => ((TypeBeatPlayfield)drawableRuleset.Playfield).Engine;
        private LyricStage stage => drawableRuleset.ChildrenOfType<LyricStage>().Single();

        [Test]
        public void SeekAcrossLongSongAndReturn()
        {
            double time = 2200;
            AddStep("create drawable ruleset", () =>
            {
                var ruleset = new TypeBeatRuleset();

                var lines = Enumerable.Range(0, 30).Select(i => markedLine(i * 10000, i * 10000 + 2000));
                var beatmap = new Beatmap
                {
                    HitObjects = lines.Select((l, i) => (Rulesets.Objects.HitObject)new TypeBeatHitObject
                    {
                        StartTime = l.StartTime,
                        LineIndex = i,
                        Line = l,
                        Granularity = TimingGranularity.Syllable,
                    }).ToList(),
                };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>());

                manualClock = new ManualClock { CurrentTime = time };

                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(manualClock),
                    Child = drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(playable),
                };
            });

            AddUntilStep("first row loaded", () => drawableRuleset.IsLoaded && stage.IsLoaded && stage.ActiveDisplay?.Line == engine.Lines[0]);
            AddAssert("only nearby rows mounted", () => stage.ChildrenOfType<LyricLineDisplay>().Count() <= 7);

            foreach (int index in new[] { 15, 29, 0 })
            {
                AddStep($"seek to row {index}", () =>
                {
                    manualClock.CurrentTime = index * 10000 + time;
                });
                AddUntilStep("clock settled", () => Math.Abs(stage.Clock.CurrentTime - manualClock.CurrentTime) < 1);
                AddStep("rebuild at current time", () => engine.Rebuild(e => e.Update(manualClock.CurrentTime)));
                AddAssert($"engine on {index}", () => engine.ActiveLineIndex, () => Is.EqualTo(index));
                AddUntilStep($"target row {index} visible", () => stage.ActiveDisplay?.Line == engine.Lines[index] && stage.ActiveDisplay.Alpha > 0);
                AddUntilStep("old rows released", () => stage.ChildrenOfType<LyricLineDisplay>().Count() <= 7);
            }
        }

        private static LyricLine markedLine(double start, double firstWord) => new LyricLine
        {
            RawText = "banana cake",
            StartTime = start,
            EndTime = start + 9000,
            SingEndTime = firstWord + 3000,
            Units = new[]
            {
                new TimedUnit
                {
                    Text = "banana",
                    StartTime = firstWord,
                    EndTime = firstWord + 1500,
                    SyllableBoundaries = new[] { firstWord + 500, firstWord + 1000 },
                },
                new TimedUnit { Text = "cake", StartTime = firstWord + 1500, EndTime = firstWord + 3000 },
            },
        };

    }
}
