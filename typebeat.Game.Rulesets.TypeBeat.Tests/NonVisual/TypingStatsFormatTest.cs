// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Overlays.BeatmapSet;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The text and graph data the set overlay's typing stats show, kept apart from the drawables so the rules
    /// (unknown reads "-", whole-number WPM, one-decimal chars/word, a curve with nothing above 0 is no graph) are pinned.
    /// </summary>
    [TestFixture]
    public class TypingStatsFormatTest
    {
        [Test]
        public void NormalisedCurve()
        {
            Assert.Multiple(() =>
            {
                Assert.That(TypingStatsFormat.NormalisedCurve(new[] { 0f, 50f, 100f }), Is.EqualTo(new[] { 0f, 0.5f, 1f }));
                Assert.That(TypingStatsFormat.NormalisedCurve(new[] { -5f, 40f }), Is.EqualTo(new[] { 0f, 1f }), "negatives clamp to 0");
                Assert.That(TypingStatsFormat.NormalisedCurve(null), Is.Null);
                Assert.That(TypingStatsFormat.NormalisedCurve(System.Array.Empty<float>()), Is.Null);
                Assert.That(TypingStatsFormat.NormalisedCurve(new[] { 0f, 0f }), Is.Null, "nothing above 0 is no graph");
                Assert.That(TypingStatsFormat.NormalisedCurve(new[] { float.NaN, 50f, 100f }), Is.EqualTo(new[] { 0f, 0.5f, 1f }), "NaN reads as 0");
                Assert.That(TypingStatsFormat.NormalisedCurve(new[] { float.PositiveInfinity, 40f }), Is.EqualTo(new[] { 0f, 1f }), "infinity reads as 0");
                Assert.That(TypingStatsFormat.NormalisedCurve(new[] { float.NaN }), Is.Null, "nothing finite above 0 is no graph");
            });
        }
    }
}
