// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Which of the beatdrop map's words the intro builds up round its keyboard, and when each piece of them appears.
    /// </summary>
    [TestFixture]
    public class IntroLyricsTest
    {
        private const double from = 1000;
        private const double to = 2000;

        private static string[][] texts(IEnumerable<IReadOnlyList<SungWord>> words) => words.Select(w => w.Select(p => p.Text).ToArray()).ToArray();

        [Test]
        public void EachWordKeepsItsSyllables()
        {
            var words = IntroLyrics.Words(new[] { new SungWord("ap", 1100, 1300), new SungWord("ple", 1300, 1500, true), new SungWord("pie", 1600, 1700) }, from, to);

            Assert.Multiple(() =>
            {
                Assert.That(texts(words), Is.EqualTo(new[] { new[] { "ap", "ple" }, new[] { "pie" } }));
                Assert.That(words[0].Select(p => p.StartTime), Is.EqualTo(new[] { 1100.0, 1300.0 }));
                Assert.That(words[0].Select(p => p.ContinuesWord), Is.EqualTo(new[] { false, true }));
            });
        }

        [Test]
        public void WordStillSungAsTheStretchBeginsStartsThereWithTheSyllablesReached()
        {
            var words = IntroLyrics.Words(new[] { new SungWord("ba", 800, 900), new SungWord("na", 900, 1100, true), new SungWord("na", 1100, 1300, true) }, from, to);

            Assert.Multiple(() =>
            {
                Assert.That(texts(words), Is.EqualTo(new[] { new[] { "bana", "na" } }));
                Assert.That(words[0].Select(p => p.StartTime), Is.EqualTo(new[] { from, 1100.0 }));
            });
        }

        [Test]
        public void WordSungBeforeTheStretchIsLeftOut()
        {
            var words = IntroLyrics.Words(new[] { new SungWord("gone", 500, 900), new SungWord("next", 1400, 1500) }, from, to);

            Assert.That(texts(words), Is.EqualTo(new[] { new[] { "next" } }));
        }

        [Test]
        public void WhatStartsAtTheEndOrLaterIsLeftOut()
        {
            var words = IntroLyrics.Words(new[] { new SungWord("hy", 1900, 1950), new SungWord("po", 2000, 2100, true), new SungWord("late", 2000, 2500) }, from, to);

            Assert.That(texts(words), Is.EqualTo(new[] { new[] { "hy" } }));
        }

        [Test]
        public void WordsSungTogetherBothStay()
        {
            var words = IntroLyrics.Words(new[] { new SungWord("lead", 1200, 1400), new SungWord("echo", 1200, 1400) }, from, to);

            Assert.That(texts(words), Is.EqualTo(new[] { new[] { "lead" }, new[] { "echo" } }));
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
