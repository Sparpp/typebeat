// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Timing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Rows the stage evicts hand their letters (and indicator drawables) to the rows it mounts
    /// next. A recycled letter must start exactly as a new one would, and no letter may ever be
    /// drawn by two rows.
    /// </summary>
    public partial class TestSceneTypeBeatStageWindow
    {
        private static readonly string[] pooled_texts = { "banana cake", "lemon pie" };

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        private LyricLineDisplay[] mountedDisplays => stage.ChildrenOfType<LyricLineDisplay>().ToArray();

        [Test]
        public void EvictedRowsLendCleanLettersToRowsMountedLater()
        {
            var seen = new HashSet<OsuSpriteText>();
            var dirtied = new HashSet<OsuSpriteText>();
            LyricLineDisplay[] before = Array.Empty<LyricLineDisplay>();

            createPooledSong(2200);
            assertRowsOwnTheirLetters(seen);

            foreach (int index in new[] { 12, 25, 3 })
            {
                AddStep("dirty every mounted letter", () =>
                {
                    before = mountedDisplays;

                    foreach (var d in before)
                    {
                        for (int i = 0; i < d.CellCount; i++)
                        {
                            var cell = d.CellSprite(i);
                            cell.Rotation = 33;
                            cell.Shadow = false;
                            cell.ScaleTo(3, 1e7);
                            cell.MoveToY(500, 1e7);
                            cell.FadeTo(0.1f, 1e7);
                            dirtied.Add(cell);
                        }
                    }
                });

                seekTo(index, 2200);
                assertRowsOwnTheirLetters(seen);

                AddAssert("new rows reuse evicted letters", () => mountedDisplays.Except(before).SelectMany(letters).Any(dirtied.Contains));
                AddAssert("reused letters start clean", () => mountedDisplays.Except(before).SelectMany(letters).All(cell =>
                    cell.Rotation == 0 && cell.Shadow && cell.Scale == Vector2.One && cell.Transforms.All(t => t.EndTime < 1e6)));
                AddAssert("reused letters sit on their row", () => mountedDisplays.Except(before).All(d =>
                    Enumerable.Range(0, d.CellCount).All(i => Math.Abs(d.CellSprite(i).Y - d.CellSprite(0).Y) < 0.01f)));
            }

            // Without the pool, every seek above builds a whole new set of rows.
            AddAssert("letters stay bounded", () => seen.Count, () => Is.LessThanOrEqualTo(10 * pooled_texts.Max(t => t.Length)));
        }

        [Test]
        public void StageReleasesItsSparesWithIt()
        {
            LyricLineDisplay.SharedDrawablePool? pool = null;

            createPooledSong(2200);
            seekTo(20, 2200);
            AddStep("hold the stage's pool", () => pool = mountedDisplays.First().DrawablePool);
            AddAssert("pool holds spares", () => pool!.Cells.Count, () => Is.GreaterThan(0));
            AddStep("remove the ruleset", () => Child = new Container());
            AddUntilStep("spares released", () => pool!.Cells.Count == 0 && pool.GlyphColourFills.Count == 0 && pool.FlatApproachBars.Count == 0);
        }

        private static IEnumerable<OsuSpriteText> letters(LyricLineDisplay d) => Enumerable.Range(0, d.CellCount).Select(d.CellSprite);

        private void assertRowsOwnTheirLetters(HashSet<OsuSpriteText> seen)
        {
            AddAssert("no letter drawn by two rows", () =>
            {
                var all = mountedDisplays.SelectMany(letters).ToArray();
                return all.Distinct().Count() == all.Length;
            });
            AddAssert("every letter is its own row's", () => mountedDisplays.All(d => letters(d).All(cell => cell.FindClosestParent<LyricLineDisplay>() == d)));
            AddAssert("every row shows its own text", () => mountedDisplays.All(d =>
                string.Concat(Enumerable.Range(0, d.CellCount).Select(d.CellText)) == d.Line.Source.RawText));
            AddStep("note letters", () =>
            {
                foreach (var cell in mountedDisplays.SelectMany(letters))
                    seen.Add(cell);
            });
        }

        private void createPooledSong(double time)
        {
            AddStep("create drawable ruleset", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.TextPopIn, false);

                var ruleset = new TypeBeatRuleset();
                var lines = Enumerable.Range(0, 30).Select(i => pooledLine(i, i * 10000, i * 10000 + 2000));
                var beatmap = new Beatmap
                {
                    HitObjects = lines.Select((l, i) => (Rulesets.Objects.HitObject)new TypeBeatHitObject
                    {
                        StartTime = l.StartTime,
                        LineIndex = i,
                        Line = l,
                        Granularity = TimingGranularity.Word,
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
            AddStep("type into the first row", () =>
            {
                engine.ProcessKey('b', 2000);
                engine.ProcessKey('x', 2100);
            });
        }

        private void seekTo(int index, double time)
        {
            AddStep($"seek to row {index}", () => manualClock.CurrentTime = index * 10000 + time);
            AddUntilStep("clock settled", () => Math.Abs(stage.Clock.CurrentTime - manualClock.CurrentTime) < 1);
            AddStep("rebuild at current time", () => engine.Rebuild(e => e.Update(manualClock.CurrentTime)));
            AddUntilStep($"row {index} visible", () => stage.ActiveDisplay?.Line == engine.Lines[index] && stage.ActiveDisplay.Alpha > 0);
            AddUntilStep("old rows released", () => mountedDisplays.Length <= 7);
            AddWaitStep("settle", 2);
        }

        private static LyricLine pooledLine(int index, double start, double firstWord)
        {
            string text = pooled_texts[index % pooled_texts.Length];
            string[] words = text.Split(' ');

            return new LyricLine
            {
                RawText = text,
                StartTime = start,
                EndTime = start + 9000,
                SingEndTime = firstWord + 3000,
                Units = new[]
                {
                    new TimedUnit { Text = words[0], StartTime = firstWord, EndTime = firstWord + 1500 },
                    new TimedUnit { Text = words[1], StartTime = firstWord + 1500, EndTime = firstWord + 3000 },
                },
            };
        }
    }
}
