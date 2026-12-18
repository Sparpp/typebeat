// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Colour;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The per-cell indicator drawables are lent out only while a cell draws one: a glyph fill while
    /// its letter is rising, a flat approach bar from its fade-in to the end of its release, and a
    /// judgement bar from the frame its cell is judged. These walk a line through its whole song time
    /// and pin that every cell still gets its indicator, that the right glyph is drawn whichever fill
    /// is lent, that nothing stays lent once the line is over, and that a line holds a handful of
    /// these drawables rather than one per character.
    /// </summary>
    public partial class TestSceneTypeBeatTextPopIn
    {
        private const string pooled_text = "abcdefghijkl";

        private void sweep(string text, double from, double to, double step, Action check)
        {
            for (double time = from; time <= to; time += step)
            {
                double at = time;
                AddStep($"at {at}", () => songClock.CurrentTime = at);
                AddWaitStep("a frame", 1);
                AddAssert($"consistent at {at}", () =>
                {
                    check();
                    return true;
                });
            }
        }

        [Test]
        public void GlyphFillsAreLentWhileRisingAndReturned()
        {
            float[] maxFraction = new float[pooled_text.Length];
            int maxMade = 0;

            load(pooled_text);
            AddStep("bottom-to-top fill", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.BottomToTopFill);
                config.SetValue(TypeBeatRulesetSetting.SyllableFadeInDuration, 400f);
            });

            sweep("fill", 0, 5600, 50, () =>
            {
                for (int i = 0; i < pooled_text.Length; i++)
                {
                    float fraction = display.CellColourFillFraction(i);
                    maxFraction[i] = Math.Max(maxFraction[i], fraction);

                    // Whichever fill is lent to a cell draws that cell's letter.
                    if (display.CellColourFillAlpha(i) > 0 && display.CellColourFillText(i) != display.CellText(i))
                        throw new AssertionException($"cell {i} fill draws '{display.CellColourFillText(i)}', not '{display.CellText(i)}'");
                }

                maxMade = Math.Max(maxMade, display.GlyphColourFillCounts.Made);
            });

            AddAssert("every letter's fill rose", () => maxFraction.All(f => f > 0));
            AddAssert("nothing is lent once the line is over", () => display.GlyphColourFillCounts.Shown == 0);
            AddAssert("a few fills served the whole line", () => maxMade > 0 && maxMade <= 4);
        }

        [Test]
        public void FlatApproachBarsAreLentAroundArrivalAndReturned()
        {
            bool[] barShown = new bool[pooled_text.Length];
            int maxMade = 0;

            load(pooled_text);
            AddStep("approach bars", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.FadeIn);
                config.SetValue(TypeBeatRulesetSetting.SyllableFadeInDuration, 400f);
                config.SetValue(TypeBeatRulesetSetting.ApproachBars, true);
            });

            sweep("bars", 0, 5600, 50, () =>
            {
                for (int i = 0; i < pooled_text.Length; i++)
                {
                    if (display.FloatingBarAlpha(i) > 0)
                        barShown[i] = true;
                }

                maxMade = Math.Max(maxMade, display.FlatApproachBarCounts.Made);
            });

            AddAssert("the first letter's bar was drawn", () => barShown[0]);
            // The word's later letters share one judged span, so the second letter's bar runs under all of them.
            AddAssert("the word's shared bar was drawn", () => barShown[1]);
            AddAssert("nothing is lent once the line is over", () => display.FlatApproachBarCounts.Shown == 0);
            AddAssert("a few bars served the whole line", () => maxMade > 0 && maxMade < pooled_text.Length);

            AddStep("back to the first arrival", () => songClock.CurrentTime = 1000);
            AddUntilStep("its bar is drawn again", () => display.FloatingBarAlpha(0) > 0);
            AddStep("approach bars off", () => config.SetValue(TypeBeatRulesetSetting.ApproachBars, false));
            AddUntilStep("every bar is handed back", () => display.FlatApproachBarCounts.Shown == 0 && display.FloatingBarAlpha(0) == 0);
        }

        [Test]
        public void JudgementBarsAreMadeForJudgedCellsOnly()
        {
            load("abcd");
            AddStep("judgement-coloured bars", () => config.SetValue(TypeBeatRulesetSetting.JudgementColouredBars, true));
            AddStep("at the first target", () => songClock.CurrentTime = 1000);
            AddWaitStep("a frame", 2);
            AddAssert("no bars before anything is judged", () => display.JudgementBarsMade == 0);

            AddStep("type the first letter", () => engine.ProcessKey('a', 1000));
            AddUntilStep("its bar shows", () => display.JudgementBarAlpha(0) > 0);
            AddAssert("in its tier's colour", () => engine.Lines[0].Cells[0].JudgedTier is JudgementType tier
                                                    && display.JudgementBarColour(0).Equals((ColourInfo)LyricLineDisplay.JudgementBarColourFor(tier)));
            AddAssert("the bar sits under its letter", () =>
            {
                var bar = display.JudgementBarScreenQuad(0);
                var glyph = display.CellScreenQuad(0);
                // Inside the letter's box across, and on the rail just below it.
                return bar.TopLeft.X >= glyph.TopLeft.X - 1 && bar.BottomRight.X <= glyph.BottomRight.X + 1 && bar.Width > 0
                       && bar.TopLeft.Y >= glyph.BottomRight.Y - 1;
            });
            AddAssert("one bar made", () => display.JudgementBarsMade == 1);
            AddAssert("unjudged letters draw none", () => display.JudgementBarAlpha(1) == 0 && display.JudgementBarAlpha(3) == 0);

            AddStep("bars off", () => config.SetValue(TypeBeatRulesetSetting.JudgementColouredBars, false));
            AddUntilStep("the bar hides", () => display.JudgementBarAlpha(0) == 0);
            AddStep("bars on", () => config.SetValue(TypeBeatRulesetSetting.JudgementColouredBars, true));
            AddUntilStep("the same bar shows again", () => display.JudgementBarAlpha(0) > 0 && display.JudgementBarsMade == 1);
        }
    }
}
