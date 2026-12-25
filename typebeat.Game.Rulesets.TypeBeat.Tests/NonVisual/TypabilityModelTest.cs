// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

// The in-client Typability Index.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class TypabilityModelTest
    {
        [TestCase(-9, -5)]
        [TestCase(-5, -5)]
        [TestCase(-4.49, -4.49)]
        [TestCase(0, 0)]
        [TestCase(3, 3)]
        [TestCase(9, 3)]
        public void TypabilityContributionKeepsTheUpperBoundAndExtendsTheLowerBound(double raw, double expected)
        {
            Assert.That(TypabilityIndex.ClampZ(raw), Is.EqualTo(expected));
        }

        [Test]
        public void SoftClampSaturatesSmoothlyWithinBounds()
        {
            Assert.Multiple(() =>
            {
                Assert.That(TypabilityIndex.SoftClampZ(0), Is.EqualTo(0).Within(1e-12));
                Assert.That(TypabilityIndex.SoftClampZ(100), Is.LessThanOrEqualTo(2.5));
                Assert.That(TypabilityIndex.SoftClampZ(-100), Is.GreaterThanOrEqualTo(-2.5));
                Assert.That(TypabilityIndex.SoftClampZ(1.0), Is.GreaterThan(0).And.LessThan(1.0));
                Assert.That(TypabilityIndex.SoftClampZ(-1.0), Is.LessThan(0).And.GreaterThan(-1.0));
            });
        }

        [TestCase("i want you to know that we can go", 1.432356)]
        [TestCase("boku o tsuretette shimikonde shimau mae ni", -1.022082)]
        [TestCase("stellae noctis obscurae in caelo", -1.986791)]
        [TestCase("Wait\u2014don't touch \"Project #42\" (1998)!", -6.584943)]
        [TestCase("F. (F) B. (B) I. (I)", -5.166569)]
        public void BioBigramsModelMatchesReferencePredictions(string text, double expectedZ)
        {
            Assert.That(TypabilityModel.TryScore(text, out TypabilityModel.Reading reading), Is.True);
            Assert.That(reading.Z, Is.EqualTo(expectedZ).Within(1e-4));
            Assert.That(TypabilityIndex.TryScore(text, out TypabilityIndex.Score score), Is.True);
            Assert.That(score.Z, Is.EqualTo(reading.Z).Within(1e-12));
        }

        [TestCase("F. B. I.", "fbi")]
        [TestCase("C. (C) I. (I) A. (A)", "cciiaa")]
        public void PunctuationSeparatedLettersKeepTheirAuthoredDifficulty(string authored, string underlying)
        {
            Assert.That(TypabilityModel.TryScore(authored, out TypabilityModel.Reading reading), Is.True);
            Assert.That(TypabilityModel.TryScore(underlying, out TypabilityModel.Reading letters), Is.True);
            Assert.That(reading.Z, Is.LessThan(letters.Z), "the capitals and marks must not be priced as plain letters");
            Assert.That(TypabilityIndex.TryScore(authored, out _), Is.True, "the live index must accept the estimate");
        }

        [TestCase("")]
        [TestCase("   ")]
        public void EmptyTextDoesNotScore(string text)
        {
            Assert.That(TypabilityIndex.TryScore(text, out _), Is.False);
        }

        [Test]
        public void LiterateAcronymLinesContributeTypabilityToTheRating()
        {
            const string text = "F. (F) B. (B) I. (I)";
            var line = new LyricLine
            {
                RawText = text,
                StartTime = 0,
                EndTime = 4500,
                SingEndTime = 4250,
                Units = text.Split(' ').Select((token, i) => new TimedUnit
                {
                    Text = token,
                    StartTime = i * 750,
                    EndTime = i * 750 + 500,
                }).ToArray(),
            };

            Assert.That(TypabilityIndex.TryScore(text, out TypabilityIndex.Score litScore), Is.True);
            Assert.That(TypabilityIndex.TryScore(Typeability.ToDefaultStream(text), out TypabilityIndex.Score defScore), Is.True);
            double expectedBlendedZ = TypabilityIndex.SoftClampZ(defScore.Z + 0.35 * Math.Min(0.0, litScore.Z - defScore.Z));
            var rating = LyricDifficulty.ComputeDetail(new[] { line }, literate: true);

            Assert.That(rating.TypabilityApplied, Is.True);
            Assert.That(rating.TypabilityMeanZ, Is.EqualTo(expectedBlendedZ).Within(1e-9));
            Assert.That(rating.TypabilityMeanZ, Is.LessThan(TypabilityIndex.SoftClampZ(defScore.Z)), "Literate capitals and punctuation must be harder than plain lowercase");
            Assert.That(rating.Cells, Is.EqualTo(text.Length).Within(1e-9), "every authored keypress still counts");
            Assert.That(rating.Stars, Is.GreaterThan(0));
        }

        /// <summary>
        /// The affix engine answers the way the four dictionaries do, on a spread of forms that
        /// exercises each part of it: the stem list, an inflected form built through a suffix rule, a
        /// possessive, case handling, and two forms no English dictionary carries.
        /// </summary>
        [Test]
        public void TheDictionariesReadTheFormsTheyAlwaysHave()
        {
            var cases = new (string Word, bool Known)[]
            {
                ("word", true),
                ("walked", true),
                ("happier", true),
                ("word's", true),
                ("don't", true),
                ("DON'T", true),
                ("Christmas", true),
                ("gonna", true),
                ("r", true),
                ("hi", true),
                ("couch", true),
                ("colour", true),
                ("color", true),
                ("around-the-clock", true),
                ("2nd", true),
                ("21st", true),
                ("11th", true),
                ("4th", true),
                ("1.5", true),
                ("1,000", true),
                ("1999", true),
                ("ohhh", false),
                ("ppl", false),
                ("zzqx", false),
                ("zzqx-zzqx", false),
                ("around-zzqx", false),
                ("yyyy", false),
                ("1th", false),
                ("21th", false),
                ("13st", false),
                ("24/7", false),
            };

            var failures = new List<string>();

            foreach ((string word, bool known) in cases)
            {
                if (TypabilityModel.anyDictionaryKnows(word) != known)
                    failures.Add(known ? $"{word}: expected the dictionaries to know it" : $"{word}: expected no dictionary to know it");
            }

            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        public void IndexScoresAnyNonEmptyLineDirectlyThroughTheModel()
        {
            const string line = "The quick brown fox jumped over an idle dog.";

            Assert.That(TypabilityIndex.TryScore(line, out TypabilityIndex.Score score), Is.True);
            Assert.That(TypabilityModel.TryScore(line, out TypabilityModel.Reading reading), Is.True);
            Assert.That(score.Z, Is.EqualTo(reading.Z).Within(1e-12));
            Assert.That(score.Coverage, Is.EqualTo(reading.Coverage).Within(1e-12));
        }
    }
}
