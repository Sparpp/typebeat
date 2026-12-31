// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Colour;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatTextPopIn
    {
        [TestCase(JudgementIndicatorMode.BottomToTopFill)]
        public void DirectionalMasksFollowGlyphBoundsAndSeek(JudgementIndicatorMode mode)
        {
            float width = 0;
            Vector2 position = Vector2.Zero;
            load("cat");
            AddStep("configure indicator", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, mode);
                config.SetValue(TypeBeatRulesetSetting.SyllableFadeInDuration, 400f);
            });
            at("halfway through lead-in", () => 800);
            AddUntilStep("first glyph is half filled", () => Math.Abs(display.CellColourFillFraction(0) - 0.5f) < 0.0001);
            AddAssert("later letters wait for their own targets", () => display.CellColourFillFraction(1) == 0 && display.CellColourFillFraction(2) == 0);
            AddAssert("fill uses the selected direction", () =>
            {
                var glyph = display.CellScreenQuad(0);
                var mask = display.CellColourFillClipQuad(0);
                const double epsilon = 0.01;
                return mode switch
                {
                    // Halfway up the INK, not the box (backlog 467).
                    JudgementIndicatorMode.BottomToTopFill => display.CellInkScreenSpan(0) is var (inkTop, inkBottom)
                        && Math.Abs(mask.BottomLeft.Y - glyph.BottomLeft.Y) < epsilon
                        && Math.Abs(mask.TopLeft.Y - (inkTop + inkBottom) / 2) < epsilon && Math.Abs(mask.Width - glyph.Width) < epsilon,
                    _ => false,
                };
            });
            // The bug: the box is the font's whole line height, so a lowercase letter's ink sits well
            // inside it and a box-based fill covered all of it at about half progress.
            AddAssert("a lowercase letter's ink sits well inside its box", () =>
            {
                var glyph = display.CellScreenQuad(0);
                return display.CellInkScreenSpan(0) is var (inkTop, inkBottom)
                       && inkTop - glyph.TopLeft.Y > glyph.Height * 0.2f && inkBottom <= glyph.BottomLeft.Y + 0.01f;
            });
            AddStep("record layout", () => { width = display.FullOnScreenWidth; position = display.CellScreenPosition(0); });
            at("alignment", () => 1000);
            AddUntilStep("full colour and size finish at alignment", () => colourIs(0, TypeBeatStyle.SungCharForBrightness(50)) && display.CellVisualScale(0) == 1);
            AddAssert("layout has not grown", () => Math.Abs(display.FullOnScreenWidth - width) < 0.01 && Vector2.Distance(display.CellScreenPosition(0), position) < 0.01);
            at("seek to lead-in start", () => 600);
            AddUntilStep("seeking clears masks and restores smaller text", () => display.CellColourFillAlpha(0) == 0 && display.CellVisualScale(0) == LyricLineDisplay.TEXT_POP_IN_MIN_SCALE);
            at("return to midpoint", () => 800);
            AddUntilStep("same exact fill returns", () => Math.Abs(display.CellColourFillFraction(0) - 0.5f) < 0.0001);
            AddStep("switch to fade and enable approach bars", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.FadeIn);
                config.SetValue(TypeBeatRulesetSetting.ApproachBars, true);
            });
            AddUntilStep("obsolete mask is hidden", () => display.CellColourFillAlpha(0) == 0 && display.CellSungHighlightAmount(0) > 0 && display.FloatingBarAlpha(0) > 0);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FreestyleLettersFillLikeOrdinaryOnes(bool animated)
        {
            var shades = new FreestyleColours(TypeBeatStyle.FreestyleChar);

            // The colour the cell is seen in: under frozen static the glyph is transparent and the patch wears it.
            bool wears(Color4 colour) => animated ? colourIs(1, colour) : display.FrozenStaticShown(1) && display.FrozenStaticColour(1).Equals((ColourInfo)colour);

            load("c&t");
            AddStep("configure", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.AnimatedFreestyle, animated);
                config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.BottomToTopFill);
                config.SetValue(TypeBeatRulesetSetting.SyllableFadeInDuration, 400f);
            });
            at("before the lead-in", () => target() - 401);
            AddUntilStep("open and dim", () => display.Line.Cells[1].IsFreestyle && wears(shades.Open) && display.CellColourFillAlpha(1) == 0);
            at("halfway through the lead-in", () => target() - 200);
            AddUntilStep("half filled", () => Math.Abs(display.CellColourFillFraction(1) - 0.5f) < 0.0001);
            AddAssert("with its own colour", () => display.CellColourFillColour(1).Equals((ColourInfo)shades.Sung(50)));
            AddAssert("the rest is still dim", () => wears(shades.Open));
            at("on the target", target);
            AddUntilStep("lifted as a whole", () => wears(shades.Sung(50)) && display.CellColourFillAlpha(1) == 0);
            AddStep("switch to fade", () => config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.FadeIn));
            at("late in the lead-in", () => target() - 40);
            AddUntilStep("fading in", () => display.CellSungHighlightAmount(1) is > 0 and < 1 && wears(shades.Sung(50 * display.CellSungHighlightAmount(1))));
            at("after its window", () => 5900);
            AddUntilStep("dim again", () => wears(shades.Open));
            AddStep("restore the animation", () => config.SetValue(TypeBeatRulesetSetting.AnimatedFreestyle, true));

            double target() => display.Line.Cells[1].TargetTime;
        }

        private static LyricLine twoSyllableHello => new LyricLine
        {
            RawText = "hello", StartTime = 0, EndTime = 6000, SingEndTime = 3000,
            Units = new[]
            {
                new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 3000, SyllableBoundaries = new[] { 2000.0 }, SyllableSplits = new[] { 3 } },
            },
        };

        private const float per_character_lead_in = 1000f;

        private float expectedProgress(double target) =>
            LyricLineDisplay.SyllableFadeInProgress(songClock.CurrentTime, target, per_character_lead_in);

        private void loadPerCharacterProbe(bool hardRock, JudgementIndicatorMode mode)
        {
            load("hello", hardRock, source: twoSyllableHello);
            AddStep("configure indicator", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, mode);
                config.SetValue(TypeBeatRulesetSetting.SyllableFadeInDuration, per_character_lead_in);
            });
            AddAssert("timing mode and syllable layout", () => engine.HardRockFromMod == hardRock && engine.SyllableTiming == !hardRock
                && Enumerable.Range(0, 3).All(i => display.Line.SyllableIndexOf(i) == 0 && !display.Line.IsCharTimedStretch(i))
                && display.Line.SyllableIndexOf(3) == 1
                && display.Line.Cells[0].TargetTime < display.Line.Cells[1].TargetTime && display.Line.Cells[1].TargetTime < display.Line.Cells[2].TargetTime);
            at("between the first two letter targets", () => (display.Line.Cells[0].TargetTime + display.Line.Cells[1].TargetTime) / 2);
        }

        [Test]
        public void BottomToTopFillUnderHardRockKeepsCharacterTargets()
        {
            loadPerCharacterProbe(true, JudgementIndicatorMode.BottomToTopFill);
            // Under Hard Rock each letter is its own point window, so the first one is already releasing.
            AddUntilStep("each letter fills and releases on its own target", () => Enumerable.Range(0, 5).All(i =>
                Math.Abs(display.CellSungHighlightAmount(i) - expectedProgress(display.Line.Cells[i].TargetTime)
                    * LyricLineDisplay.IndicatorRelease(songClock.CurrentTime, display.Line.Cells[i].TargetTime + engine.Windows.GreatLate)) < 0.0001)
                && display.CellSungHighlightAmount(0) < 1 && display.CellSungHighlightAmount(1) > display.CellSungHighlightAmount(2));
        }

        /// <summary>
        /// Easy judges a grouped cell on its WORD's span (TypingEngine.WordShelter) with doubled
        /// windows, so the highlight lights the whole word from the word's start and holds every
        /// cell after the first until the word's end, not the syllable's.
        /// </summary>
        [Test]
        public void EasyLightsTheWholeWordItShelters()
        {
            load("hello", source: twoSyllableHello, easy: true);
            AddAssert("Easy is live", () => engine.WordShelter && engine.Windows.GreatEarly == 2 * SyncWindows.Default.GreatEarly
                && display.Line.SyllableIndexOf(3) == 1 && display.Line.Syllables[1].StartTime == 2000);
            at("just before the word's Great window", () => 1000 - engine.Windows.GreatEarly - 1);
            AddUntilStep("the second syllable is still grey", () => colourIs(3, TypeBeatStyle.UntypedChar));
            at("the word's Great window opens", () => 1000 - engine.Windows.GreatEarly);
            AddUntilStep("the second syllable lights with the word", () => colourIs(3, TypeBeatStyle.SungCharForBrightness(50))
                && colourIs(4, TypeBeatStyle.SungCharForBrightness(50)));
            at("past the first syllable's own release", () => 2000 + engine.Windows.GreatLate + LyricLineDisplay.INDICATOR_RELEASE_DURATION_MS + 1);
            AddUntilStep("the first syllable stays lit on the word's span", () => colourIs(1, TypeBeatStyle.SungCharForBrightness(50)));
            at("past the word's release", () => 3000 + engine.Windows.GreatLate + LyricLineDisplay.INDICATOR_RELEASE_DURATION_MS);
            AddUntilStep("the word releases together", () => Enumerable.Range(1, 4).All(i => colourIs(i, TypeBeatStyle.UntypedChar)));
        }
    }
}
