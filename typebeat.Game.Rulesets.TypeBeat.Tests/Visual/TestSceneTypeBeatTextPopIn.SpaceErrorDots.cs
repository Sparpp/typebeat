// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A space error dot is made the first time its gap is dotted, not for every gap up front. It
    /// must then sit, pulse and clear exactly as one that had been waiting at alpha 0.
    /// </summary>
    public partial class TestSceneTypeBeatTextPopIn
    {
        private static LyricLine gappedLine => new LyricLine
        {
            RawText = "ab cd ef", StartTime = 0, EndTime = 6000, SingEndTime = 5000,
            Units = new[]
            {
                new TimedUnit { Text = "ab", StartTime = 1000, EndTime = 2000 },
                new TimedUnit { Text = "cd", StartTime = 2200, EndTime = 3200 },
                new TimedUnit { Text = "ef", StartTime = 3400, EndTime = 4400 },
            },
        };

        [Test]
        public void SpaceErrorDotIsMadeWhenItsGapIsFirstDotted()
        {
            float maxScale = 1;

            load("ab cd ef", source: gappedLine);
            AddStep("dots on", () => config.SetValue(TypeBeatRulesetSetting.UseSpaceErrorDot, true));
            AddStep("type the first word", () =>
            {
                songClock.CurrentTime = 1500;
                engine.ProcessKey('a', 1500);
                engine.ProcessKey('b', 1600);
            });
            AddWaitStep("a frame", 2);
            AddAssert("no dot made for a gap that never shows one", () => display.SpaceErrorDotsMade, () => Is.EqualTo(0));

            AddStep("type a letter on the gap", () => engine.ProcessKey('x', 1700));
            AddStep("watch the pulse", () => maxScale = 1);

            for (int f = 0; f < 12; f++)
            {
                AddStep("a frame later", () => songClock.CurrentTime += 16);
                AddStep("note the scale", () => maxScale = Math.Max(maxScale, display.SpaceErrorDotScale(2)));
            }

            AddAssert("the gap is dotted", () => display.SpaceErrorDotVisibleAt(2));
            AddAssert("one dot made", () => display.SpaceErrorDotsMade, () => Is.EqualTo(1));
            AddAssert("the dot bounced on the mistype", () => maxScale, () => Is.GreaterThan(1.01f));
            AddUntilStep("the bounce settles", () => display.SpaceErrorDotScale(2) == 1f);
            AddAssert("the dot is centred in the gap's slot", () =>
            {
                var dot = display.SpaceErrorDotScreenQuad(2);
                var slot = display.CellSprite(2).ScreenSpaceDrawQuad;
                return Math.Abs(dot.Centre.X - slot.Centre.X) < 0.5f && Math.Abs(dot.Centre.Y - slot.Centre.Y) < 0.5f
                                                                     && dot.Width > 0 && Math.Abs(dot.Width - dot.Height) < 0.01f;
            });
            AddAssert("the gap shows no glyph under its dot", () => display.CellText(2), () => Is.EqualTo(" "));

            AddStep("dots off", () => config.SetValue(TypeBeatRulesetSetting.UseSpaceErrorDot, false));
            AddUntilStep("the dot hides", () => !display.SpaceErrorDotVisibleAt(2));
            AddAssert("the typed letter shows instead", () => display.CellText(2), () => Is.EqualTo("x"));
            AddStep("dots on", () => config.SetValue(TypeBeatRulesetSetting.UseSpaceErrorDot, true));
            AddUntilStep("the same dot shows again", () => display.SpaceErrorDotVisibleAt(2) && display.SpaceErrorDotsMade == 1);

            AddStep("backspace the typo", () => engine.ProcessBackspace());
            AddUntilStep("the dot clears", () => !display.SpaceErrorDotVisibleAt(2));
            AddAssert("the space is back", () => display.CellText(2), () => Is.EqualTo(" "));
        }
    }
}
