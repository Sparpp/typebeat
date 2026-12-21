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
    /// Which of the beatdrop map's words the intro shows while its flashes would play: only when singing fills at least half
    /// of that stretch, counting the singing inside it alone.
    /// </summary>
    [TestFixture]
    public class IntroLyricsTest
    {
        private const double from = 1000;
        private const double to = 2000;

        [Test]
        public void HalfSungShowsTheWords()
        {
            var words = IntroLyrics.Between(new[] { new SungWord("so", 1100, 1400), new SungWord("free", 1500, 1700) }, from, to);

            Assert.That(words?.Select(w => w.Text), Is.EqualTo(new[] { "so", "free" }));
        }

        [Test]
        public void LessThanHalfSungShowsNothing()
        {
            Assert.That(IntroLyrics.Between(new[] { new SungWord("so", 1100, 1400), new SungWord("free", 1500, 1699) }, from, to), Is.Null);
        }

        [Test]
        public void OnlySingingInsideTheStretchCounts()
        {
            var words = new[]
            {
                new SungWord("before", 0, 1200),
                new SungWord("after", 1900, 5000),
            };

            Assert.That(IntroLyrics.Between(words, from, to), Is.Null);
        }

        [Test]
        public void WordsSungOverEachOtherCountOnce()
        {
            var words = new[]
            {
                new SungWord("lead", 1000, 1400),
                new SungWord("echo", 1100, 1400),
            };

            Assert.That(IntroLyrics.Between(words, from, to), Is.Null);
        }

        [Test]
        public void WordsAreCutToTheStretch()
        {
            var words = IntroLyrics.Between(new[] { new SungWord("held", 500, 2500) }, from, to);

            Assert.That(words, Is.EqualTo(new[] { new SungWord("held", from, to) }));
        }

        [Test]
        public void EachWordShowsWhileItIsSung()
        {
            var words = new[] { new SungWord("up", 1000, 1300), new SungWord("if", 1400, 1600), new SungWord("you", 1600, 1800) };

            Assert.Multiple(() =>
            {
                Assert.That(IntroLyrics.SungAt(words, 1000), Is.EqualTo("up"));
                Assert.That(IntroLyrics.SungAt(words, 1350), Is.Null);
                Assert.That(IntroLyrics.SungAt(words, 1599), Is.EqualTo("if"));
                Assert.That(IntroLyrics.SungAt(words, 1600), Is.EqualTo("you"));
                Assert.That(IntroLyrics.SungAt(words, 1800), Is.Null);
            });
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
