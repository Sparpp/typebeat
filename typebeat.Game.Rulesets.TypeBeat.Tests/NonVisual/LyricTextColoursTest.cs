// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osuTK.Graphics;
using typebeat.Game.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The Text colour setting: left alone it must reproduce the classic lyric colours exactly, and a picked colour
    /// must reach every text state the line paints while the signal colours (mistakes, freestyle) stay their own.
    /// </summary>
    [TestFixture]
    public class LyricTextColoursTest
    {
        [Test]
        public void TestDefaultSettingIsTheClassicLook()
        {
            var palette = LyricTextColours.For(OsuConfigManager.ParseGameplayTextColour(OsuConfigManager.DEFAULT_GAMEPLAY_TEXT_COLOUR));

            Assert.That(palette, Is.EqualTo(LyricTextColours.Default));

            foreach (float percent in new[] { 0f, 12.5f, 50f, 73.5f, 100f })
            {
                Assert.That(palette.Sung(percent), Is.EqualTo(TypeBeatStyle.SungCharForBrightness(percent)), $"sung at {percent}");
                Assert.That(palette.ShorthandOnset(percent), Is.EqualTo(TypeBeatStyle.ShorthandOnsetCharForBrightness(percent)), $"onset at {percent}");
            }
        }

        [Test]
        public void TestPickedColourReachesEveryTextState()
        {
            var red = new Color4(1f, 0f, 0f, 1f);
            var palette = LyricTextColours.For(red);

            Assert.That(LyricLineDisplay.CellFillColour(CellState.Correct, false, false, 1, text: palette), Is.EqualTo(red), "typed");
            Assert.That(LyricLineDisplay.CellFillColour(CellState.Untyped, false, false, null, text: palette), Is.EqualTo(palette.Untyped), "still to type");
            Assert.That(palette.Untyped, Is.Not.EqualTo(TypeBeatStyle.UntypedChar), "still to type is a shade of the pick, not the classic grey");
            Assert.That(LyricLineDisplay.CellFillColour(CellState.Untyped, false, true, null, 100f, text: palette), Is.EqualTo(red), "sung at full brightness");
            Assert.That(LyricLineDisplay.CellFillColour(CellState.Missed, false, false, null, text: palette), Is.EqualTo(palette.Untyped), "lost");
            Assert.That(LyricLineDisplay.TimingTintColour(0, SyncWindows.Default, text: palette), Is.EqualTo(red), "a Great under the timing tint");

            Assert.That(LyricLineDisplay.CellFillColour(CellState.Wrong, false, false, null, text: palette), Is.EqualTo(TypeBeatStyle.ErrorChar), "mistakes keep their red");
            Assert.That(LyricLineDisplay.CellFillColour(CellState.Correct, true, false, 1, text: palette), Is.EqualTo(TypeBeatStyle.FreestyleChar), "freestyle keeps its colour");
        }
    }
}
