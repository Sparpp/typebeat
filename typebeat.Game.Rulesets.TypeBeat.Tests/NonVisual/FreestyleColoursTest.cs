// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using osuTK.Graphics;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The shades of a freestyle character for any colour a mapper can pick: readable while it is open, visibly lifted
    /// as the song reaches it, and the picked colour itself once filled in.
    /// </summary>
    [TestFixture]
    public class FreestyleColoursTest
    {
        [TestCase("#c792ea")]
        [TestCase("#ffffff")]
        [TestCase("#f3ffa5")]
        [TestCase("#dd0e0e")]
        [TestCase("#0947b3")]
        [TestCase("#3a11d2")]
        [TestCase("#000000")]
        public void TestEveryColourIsReadableAndLifts(string picked)
        {
            Color4 colour = FreestyleColourKey.Parse(picked)!.Value;
            var shades = new FreestyleColours(colour);

            Assert.That(shades.Filled, Is.EqualTo(colour));
            Assert.That(shades.Sung(0), Is.EqualTo(shades.Open));

            Assert.That(luminance(shades.Open), Is.GreaterThanOrEqualTo(Math.Min(FreestyleColours.MIN_OPEN_LUMINANCE, luminance(colour)) - 0.001f), "readable while open");
            Assert.That(luminance(shades.Open), Is.LessThanOrEqualTo(luminance(colour) + 0.001f), "never brighter than the pick");

            foreach (float percent in new[] { 25f, 50f, 75f, 100f })
                Assert.That(luminance(shades.Sung(percent)), Is.GreaterThan(luminance(shades.Sung(percent - 25))), $"lifted at {percent}");
        }

        private static float luminance(Color4 c) => 0.2126f * MathF.Pow(c.R, 2.2f) + 0.7152f * MathF.Pow(c.G, 2.2f) + 0.0722f * MathF.Pow(c.B, 2.2f);
    }
}
