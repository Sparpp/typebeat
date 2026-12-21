// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// How the intro types the beatdrop map's lyrics: whole lines, each word as it is sung, in a given rhythm.
    /// </summary>
    [TestFixture]
    public class IntroLyricsTest
    {
        private const double from = 1000;
        private const double to = 3000;

        /// <summary>
        /// 30 ms a character on average, unevenly.
        /// </summary>
        private static readonly double[] gaps = { 40, 20 };

        private static IntroLyrics.TypedLine[] lines(params SungWord[] words) => IntroLyrics.Lines(words, from, to, gaps).ToArray();

        [Test]
        public void AWholeLineBuildsUpEachWordAsItIsSung()
        {
            var line = lines(new SungWord("so", 1100, 1300), new SungWord("we", 1500, 1600), new SungWord("can", 1900, 2100)).Single();

            Assert.Multiple(() =>
            {
                Assert.That(line.Text, Is.EqualTo("so we can"));
                Assert.That(line.Times, Is.EqualTo(new double[] { 1100, 1140, 1160, 1500, 1520, 1560, 1900, 1940, 1960 }).Within(0.001), "each word from its start, in the rhythm given");
                Assert.That(line.Text[..line.TypedBy(1550)], Is.EqualTo("so we"));
            });
        }

        [Test]
        public void TypingHurriesToKeepUpWithTheSinging()
        {
            var line = lines(new SungWord("everything", 1100, 1200), new SungWord("now", 1200, 1500)).Single();

            Assert.Multiple(() =>
            {
                Assert.That(line.Times.Take(11).Max(), Is.LessThan(1200), "the word is down before the next is sung");
                Assert.That(line.Times[11], Is.EqualTo(1200).Within(0.001), "which starts on time");
                Assert.That((line.Times[1] - line.Times[0]) / (line.Times[2] - line.Times[1]), Is.EqualTo(2).Within(0.001), "in the same uneven rhythm");
            });
        }

        [Test]
        public void SyllablesAreTypedAsTheyAreSung()
        {
            var line = lines(new SungWord("un", 1100, 1500), new SungWord("til", 1500, 1900, true)).Single();

            Assert.That((line.Text, line.TypedBy(1499), line.TypedBy(1500)), Is.EqualTo(("until", 2, 3)));
        }

        [Test]
        public void WhatWasSungBeforehandIsTypedFromTheStart()
        {
            var line = lines(new SungWord("all", 200, 400), new SungWord("of", 400, 600), new SungWord("this", 600, 1050), new SungWord("time", 2000, 2400)).Single();

            Assert.Multiple(() =>
            {
                Assert.That(line.Text, Is.EqualTo("all of this time"));
                Assert.That(line.Start, Is.EqualTo(from));
                Assert.That(line.Text[..line.TypedBy(1999)], Is.EqualTo("all of this "));
                Assert.That(line.Times[12], Is.EqualTo(2000).Within(0.001));
            });
        }

        [Test]
        public void TypingFarBehindCatchesUp()
        {
            var words = "you could never have known what it was going to be like".Split(' ').Select((w, i) => new SungWord(w, 100 + i * 100, 200 + i * 100));
            var line = lines(words.ToArray()).Single();

            Assert.Multiple(() =>
            {
                Assert.That(line.Times, Is.Ordered.Ascending);
                Assert.That(line.Times.Zip(line.Times.Skip(8), (a, b) => b - a).Min(), Is.GreaterThan(55), "never much faster than two characters a frame");
                Assert.That(line.TypedBy(1600), Is.EqualTo(line.Text.Length), "and level with the singing soon after");
            });
        }

        [Test]
        public void ALineStaysUntilTheNextStarts()
        {
            var typed = lines(new SungWord("one", 1100, 1300), new SungWord("two", 2000, 2300, Line: 1));

            Assert.That(typed.Select(l => (l.Text, l.Start)), Is.EqualTo(new[] { ("one", 1100.0), ("two", 2000.0) }));
        }

        [Test]
        public void ALineWithNoTimeBeforeTheNextIsLeftOut()
        {
            var typed = lines(new SungWord("something", 500, 700), new SungWord("ending", 700, 1050), new SungWord("next", 1200, 1500, Line: 1));

            Assert.That(typed.Select(l => l.Text), Is.EqualTo(new[] { "next" }));
        }

        [Test]
        public void SingingThatStartsAsItEndsIsLeftOut()
        {
            Assert.Multiple(() =>
            {
                Assert.That(lines(new SungWord("one", 1100, 1300), new SungWord("two", 2900, 3500, Line: 1)).Select(l => l.Text), Is.EqualTo(new[] { "one" }), "a line does not replace a finished one");
                Assert.That(lines(new SungWord("two", 2900, 3500)), Is.Empty, "or show at all");
                Assert.That(lines(new SungWord("one", 1100, 1300), new SungWord("two", 2990, 3500)).Single().Text, Is.EqualTo("one"), "nor does a word of a line there is no time to type");
            });
        }

        [Test]
        public void AWordBegunIsWholeByTheEnd()
        {
            var line = lines(new SungWord("hy", 2000, 2500), new SungWord("po", 2500, 3100, true), new SungWord("thetical", 3100, 4000, true)).Single();

            Assert.Multiple(() =>
            {
                Assert.That(line.Text, Is.EqualTo("hypothetical"));
                Assert.That(line.Times.Last(), Is.LessThan(to));
            });
        }

        [Test]
        public void LinesOverBeforeItStartsAreLeftOut()
        {
            Assert.That(lines(new SungWord("gone", 200, 900)), Is.Empty);
        }

        [Test]
        public void SungWordsComeSyllableBySyllable()
        {
            var beatmap = new Beatmap();
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                Line = new LyricLine
                {
                    RawText = "apple pie",
                    StartTime = 100,
                    EndTime = 900,
                    SingEndTime = 900,
                    Units = new[]
                    {
                        new TimedUnit { Text = "apple", StartTime = 100, EndTime = 500, SyllableBoundaries = new[] { 300.0 }, SyllableSplits = new[] { 2 } },
                        new TimedUnit { Text = "pie", StartTime = 500, EndTime = 900 },
                    },
                },
            });

            Assert.That(new TypeBeatRuleset().GetSungWords(beatmap), Is.EqualTo(new[]
            {
                new SungWord("ap", 100, 300),
                new SungWord("ple", 300, 500, true),
                new SungWord("pie", 500, 900),
            }));
        }

        [Test]
        public void SungWordsDropFreestyleMarks()
        {
            var beatmap = new Beatmap();
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                Line = new LyricLine
                {
                    RawText = "&& three, two",
                    StartTime = 100,
                    EndTime = 900,
                    SingEndTime = 900,
                    Units = new[]
                    {
                        new TimedUnit { Text = "&&,", StartTime = 100, EndTime = 300 },
                        new TimedUnit { Text = "th&ree,", StartTime = 300, EndTime = 600 },
                        new TimedUnit { Text = "two", StartTime = 600, EndTime = 900 },
                    },
                },
            });

            Assert.That(new TypeBeatRuleset().GetSungWords(beatmap), Is.EqualTo(new[]
            {
                new SungWord("three,", 300, 600),
                new SungWord("two", 600, 900),
            }));
        }
    }
}
