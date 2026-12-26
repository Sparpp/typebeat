// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using osu.Framework.Timing;
using osuTK.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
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
            createRuleset(time);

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

        /// <summary>Rows are built during play, so one built while Flashlight hides it must hide its underline too, not only its letters.</summary>
        [Test]
        public void FlashlightHidesTheUnderlineOfARowBuiltDuringPlay()
        {
            createRuleset(2200, new TypeBeatModFlashlight());
            AddUntilStep("first row loaded", () => drawableRuleset.IsLoaded && stage.IsLoaded && stage.ActiveDisplay?.Line == engine.Lines[0]);

            AddStep("go to row 15", () => manualClock.CurrentTime = 15 * 10000 + 2200);
            AddUntilStep("clock settled", () => Math.Abs(stage.Clock.CurrentTime - manualClock.CurrentTime) < 1);
            AddStep("rebuild at current time", () => engine.Rebuild(e => e.Update(manualClock.CurrentTime)));
            AddUntilStep("next row on screen", () => stage.ActiveDisplay?.Line == engine.Lines[15] && stage.DisplayAt(16) is { IsLoaded: true, Alpha: 1 });
            AddAssert("its letters are hidden", () => Enumerable.Range(0, stage.DisplayAt(16)!.CellCount).Max(stage.DisplayAt(16)!.CellAlpha), () => Is.EqualTo(0));
            AddAssert("its underline is hidden", () => stage.DisplayAt(16)!.SweepTrackAlpha, () => Is.EqualTo(0));
        }

        /// <summary>A row can be built after the holds on its line were judged (a seek back to it): it shows what they were judged.</summary>
        [Test]
        public void ARowBuiltAfterItsHoldsWereJudgedShowsThem()
        {
            AddStep("hold the 'a' of cake", () => holds = true);
            createRuleset(2200);
            AddStep("no holds in later maps", () => holds = false);
            AddUntilStep("first row loaded", () => drawableRuleset.IsLoaded && stage.IsLoaded && stage.ActiveDisplay?.Line == engine.Lines[0]);

            AddStep("go to row 9", () => manualClock.CurrentTime = 9 * 10000 + 2200);
            AddUntilStep("clock settled", () => Math.Abs(stage.Clock.CurrentTime - manualClock.CurrentTime) < 1);
            AddStep("rebuild at current time", () => engine.Rebuild(e => e.Update(manualClock.CurrentTime)));
            AddUntilStep("row 0 released", () => stage.ChildrenOfType<LyricLineDisplay>().All(d => d.Line != engine.Lines[0]));

            // Never pressed, so the line's end judged it a miss.
            AddAssert("built again, it shows its hold as missed", () => (Color4)stage.DisplayAt(0)!.HoldBarAt(8)!.ChildrenOfType<Box>().First().Colour, () => Is.EqualTo(HoldBar.MISSED_TRACK));
        }

        private bool holds;

        private void createRuleset(double time, params Mod[] mods) =>
            AddStep("create drawable ruleset", () =>
            {
                var ruleset = new TypeBeatRuleset();

                var lines = Enumerable.Range(0, 30).Select(i => markedLine(i * 10000, i * 10000 + 2000, holds));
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

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, mods);

                manualClock = new ManualClock { CurrentTime = time };

                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(manualClock),
                    Child = drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(playable, mods),
                };
            });

        private static LyricLine markedLine(double start, double firstWord, bool held) => new LyricLine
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
                new TimedUnit
                {
                    Text = "cake",
                    StartTime = firstWord + 1500,
                    EndTime = firstWord + 3000,
                    Objects = held ? new WordObjects { Holds = new[] { new WordHold(1, firstWord + 1600, firstWord + 2900) } } : WordObjects.None,
                },
            },
        };

    }
}
