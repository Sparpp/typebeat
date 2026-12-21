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
    /// Which of the beatdrop map's words the intro shows while its flashes would play: each from its start until the next
    /// starts, and only when a word shows for at least half of that stretch.
    /// </summary>
    [TestFixture]
    public class IntroLyricsTest
    {
        private const double from = 1000;
        private const double to = 2000;

        [Test]
        public void EachWordHoldsUntilTheNextStarts()
        {
            var words = IntroLyrics.Between(new[] { new SungWord("so", 1100, 1200), new SungWord("free", 1500, 1600) }, from, to);

            Assert.That(words, Is.EqualTo(new[] { new SungWord("so", 1100, 1500), new SungWord("free", 1500, to) }));
        }

        [Test]
        public void FirstWordHalfwayInShows()
        {
            Assert.That(IntroLyrics.Between(new[] { new SungWord("late", 1500, 1510) }, from, to), Is.Not.Null);
        }

        [Test]
        public void FirstWordPastHalfwayShowsNothing()
        {
            Assert.That(IntroLyrics.Between(new[] { new SungWord("late", 1501, 3000) }, from, to), Is.Null);
        }

        [Test]
        public void WordStillSungAsTheStretchBeginsShowsFromItsBeginning()
        {
            var words = IntroLyrics.Between(new[] { new SungWord("held", 900, 1100), new SungWord("next", 1600, 1700) }, from, to);

            Assert.That(words, Is.EqualTo(new[] { new SungWord("held", from, 1600), new SungWord("next", 1600, to) }));
        }

        [Test]
        public void WordSungBeforeTheStretchIsLeftOut()
        {
            var words = IntroLyrics.Between(new[] { new SungWord("gone", 500, 900), new SungWord("next", 1400, 1500) }, from, to);

            Assert.That(words, Is.EqualTo(new[] { new SungWord("next", 1400, to) }));
        }

        [Test]
        public void EachWordShowsUntilTheNext()
        {
            var words = IntroLyrics.Between(new[] { new SungWord("up", 1000, 1100), new SungWord("if", 1400, 1500), new SungWord("you", 1600, 1700) }, from, to)!;

            Assert.Multiple(() =>
            {
                Assert.That(IntroLyrics.SungAt(words, 1000), Is.EqualTo("up"));
                Assert.That(IntroLyrics.SungAt(words, 1399), Is.EqualTo("up"));
                Assert.That(IntroLyrics.SungAt(words, 1400), Is.EqualTo("if"));
                Assert.That(IntroLyrics.SungAt(words, 1999), Is.EqualTo("you"));
                Assert.That(IntroLyrics.SungAt(words, to), Is.Null);
            });
        }

        [Test]
        public void SyllablesFillInOneAtATime()
        {
            var words = IntroLyrics.Shown(new[] { new SungWord("ap", 1100, 1300), new SungWord("ple", 1300, 1500, true), new SungWord("pie", 1600, 1700) }, from, to);

            Assert.Multiple(() =>
            {
                Assert.That(IntroLyrics.SungAt(words, 1200), Is.EqualTo("ap"));
                Assert.That(IntroLyrics.SungAt(words, 1300), Is.EqualTo("apple"));
                Assert.That(IntroLyrics.SungAt(words, 1550), Is.EqualTo("apple"));
                Assert.That(IntroLyrics.SungAt(words, 1600), Is.EqualTo("pie"));
            });
        }

        [Test]
        public void WordHalfSungAsTheStretchBeginsShowsTheSyllablesReached()
        {
            var words = IntroLyrics.Shown(new[] { new SungWord("ba", 800, 900), new SungWord("na", 900, 1100, true), new SungWord("na", 1100, 1300, true) }, from, to);

            Assert.Multiple(() =>
            {
                Assert.That(IntroLyrics.SungAt(words, from), Is.EqualTo("bana"));
                Assert.That(IntroLyrics.SungAt(words, 1200), Is.EqualTo("banana"));
                Assert.That(IntroLyrics.SungAt(words, 1999), Is.EqualTo("banana"));
            });
        }

        [Test]
        public void ShownHasNoShareRule()
        {
            Assert.That(IntroLyrics.Shown(new[] { new SungWord("late", 1900, 1950) }, from, to), Is.EqualTo(new[] { new SungWord("late", 1900, to) }));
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
