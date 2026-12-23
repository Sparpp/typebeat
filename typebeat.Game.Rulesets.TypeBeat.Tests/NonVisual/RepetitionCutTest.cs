// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The repetition cut (<see cref="LyricDifficulty.RepetitionMultiplier(IReadOnlyList{LyricLine})"/>): a short map
    /// that types the same few lyrics over and over rates lower, and no other map moves.
    /// </summary>
    [TestFixture]
    public class RepetitionCutTest
    {
        [TestCase(1000, 1000, 1, TestName = "Nothing repeats")]
        [TestCase(100, 400, 1, TestName = "A quarter of the text is new")]
        [TestCase(80, 400, 0.875, TestName = "Halfway to the whole cut")]
        [TestCase(60, 400, 0.75, TestName = "The whole cut")]
        [TestCase(4, 400, 0.75, TestName = "Never more than the whole cut")]
        [TestCase(150, 1500, 0.75, TestName = "Still a short map")]
        [TestCase(275, 2750, 0.875, TestName = "Halfway to a long map")]
        [TestCase(400, 4000, 1, TestName = "A long map loses nothing")]
        public void TheCutFollowsHowMuchTextIsNewAndHowMuchThereIs(int different, int pieces, double kept)
            => Assert.That(LyricDifficulty.RepetitionMultiplier(different, pieces), Is.EqualTo(kept).Within(1e-12));

        [Test]
        public void LocalTypabilityRepetitionSoftensRepeatedLinesWithoutGlobalPostCut()
        {
            string[] repeatedTexts = Enumerable.Repeat("zephyr quartz sphinx jukebox", 12).ToArray();
            string[] uniqueTexts =
            {
                "zephyr quartz sphinx jukebox",
                "bright velvet harbor lantern",
                "silver canyon meadow bridge",
                "crimson kettle orchard shadow",
                "marble compass winter signal",
                "golden pebble cedar mirror",
                "purple anchor thunder willow",
                "copper kettle forest canyon",
                "velvet ribbon summer harbor",
                "amber lantern crystal valley",
                "scarlet feather mountain river",
                "cobalt whistle autumn meadow",
            };

            var repeatedMap = lyrics(repeatedTexts);
            var uniqueMap = lyrics(uniqueTexts);

            var repDetail = LyricDifficulty.ComputeDetail(repeatedMap);
            var uniqDetail = LyricDifficulty.ComputeDetail(uniqueMap);

            // ComputeDetail no longer applies the old global post-SR RepetitionMultiplier cut;
            // instead, repeated passages lift local typability z and discount length-bonus credit.
            double rateChunkedStars = LyricDifficulty.RateChunked(repeatedMap, 1, false, LyricDifficulty.ShippedScores, ChunkedEndurance.Live).Report.Stars;

            Assert.Multiple(() =>
            {
                Assert.That(repDetail.Stars, Is.EqualTo(rateChunkedStars).Within(1e-12), "ComputeDetail matches RateChunked without a post-SR global cut");
                Assert.That(repDetail.TypabilityMeanZ, Is.GreaterThan(LyricDifficulty.ComputeDetail(lyrics(new[] { repeatedTexts[0] })).TypabilityMeanZ),
                    "repeated occurrences lift local typability z (cognitive relief)");
                Assert.That(repDetail.UniqueMemorizableCharacters, Is.LessThan(uniqDetail.UniqueMemorizableCharacters),
                    "repeated map carries far fewer unique memorizable characters for FL/RE");
            });
        }

        [Test]
        public void ASongWithARepeatedChorusKeepsItsRating()
        {
            string[] chorus = { "sing it loud and sing it clear", "every window hears us here", "sing it loud and sing it low", "one more time before we go" };
            string[] first = { "morning trains are running late", "coffee cooling by the gate", "someone hums a tune i know", "underneath the radio" };
            string[] second = { "paper lanterns cross the square", "summer thunder in the air", "half the city out to dance", "nobody will miss the chance" };

            Assert.That(LyricDifficulty.RepetitionMultiplier(lyrics(first.Concat(chorus).Concat(chorus).Concat(second).Concat(chorus).Concat(chorus).Concat(chorus))), Is.EqualTo(1));
        }

        [Test]
        public void LinesAreReadInTheOrderTheyAreSung()
        {
            var sung = lyrics(Enumerable.Range(0, 5).SelectMany(_ => new[] { "left foot then the right foot", "clap your hands", "turn around" }));
            var stored = sung.OrderBy(line => line.RawText).ToArray();

            double cut = LyricDifficulty.RepetitionMultiplier(sung);
            Assert.That(cut, Is.GreaterThan(0.75).And.LessThan(1), "the fixture has to sit where the order would show");
            Assert.That(LyricDifficulty.RepetitionMultiplier(stored), Is.EqualTo(cut));
        }

        [Test]
        public void AMapTooSmallToCompareLosesNothing()
        {
            Assert.That(LyricDifficulty.RepetitionMultiplier(Array.Empty<LyricLine>()), Is.EqualTo(1));
            Assert.That(LyricDifficulty.RepetitionMultiplier(lyrics(new[] { "la la", "&&&&&&&&&&" })), Is.EqualTo(1));
        }

        private static LyricLine[] lyrics(IEnumerable<string> texts) => texts.Select((text, l) =>
        {
            string[] words = text.Split(' ');
            double start = l * 2000, step = 2000.0 / words.Length;

            return new LyricLine
            {
                RawText = text,
                StartTime = start,
                EndTime = start + 2000,
                SingEndTime = start + 2000,
                Units = words.Select((word, i) => new TimedUnit { Text = word, StartTime = start + i * step, EndTime = start + (i + 1) * step }).ToArray(),
            };
        }).ToArray();
    }
}
