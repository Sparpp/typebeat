// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Graphics;
using typebeat.Game.Configuration;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The Solid background colour setting must come out opaque. <c>Colour4.Opacity</c> has a byte overload, so
    /// <c>Opacity(1)</c> meant an alpha of 1/255 and the fill was invisible on every map from the day it shipped.
    /// </summary>
    [TestFixture]
    public class BackgroundFillColourTest
    {
        [Test]
        public void TestStoredColourIsOpaque()
        {
            Assert.That(OsuConfigManager.ParseBackgroundFillColour("#ff0000").A, Is.EqualTo(1f));
            Assert.That(OsuConfigManager.ParseBackgroundFillColour(OsuConfigManager.DEFAULT_BACKGROUND_FILL_COLOUR).A, Is.EqualTo(1f));
        }

        [Test]
        public void TestValueWrittenByTheBrokenBuildReadsAsOpaque()
        {
            // The broken formatter stored a picked colour with the 1/255 alpha spelled out.
            var colour = OsuConfigManager.ParseBackgroundFillColour("#ff000001");

            Assert.That(colour.A, Is.EqualTo(1f));
            Assert.That(colour.R, Is.EqualTo(1f));
        }

        [Test]
        public void TestPickedColourIsStoredWithoutAlpha()
            => Assert.That(OsuConfigManager.FormatOpaqueColour(Colour4.Red.Opacity(0.5f)), Is.EqualTo("#ff0000"));
    }
}
