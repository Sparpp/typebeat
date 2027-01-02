// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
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
    /// What the main menu types of a map's lyrics, and when.
    /// </summary>
    [TestFixture]
    public class MenuLyricsTest
    {
        [Test]
        public void TestWordsAreAsTheMapperWroteThem()
        {
            var sung = new TypeBeatRuleset().GetSungWords(Map(
                new[]
                {
                    new TimedUnit { Text = "Pa&per,", StartTime = 1000, EndTime = 1600, SyllableBoundaries = new[] { 1200.0 }, SyllableSplits = new[] { 3 } },
                    new TimedUnit { Text = "&&&", StartTime = 1600, EndTime = 1700 },
                    new TimedUnit { Text = Typeability.ToStandIn('&').ToString(), StartTime = 1700, EndTime = 1800 },
                },
                new[] { new TimedUnit { Text = "boats", StartTime = 2000, EndTime = 2500 } }));

            Assert.That(sung, Is.EqualTo(new[]
            {
                new SungWord($"Pa{SungWord.FREESTYLE}", 1000, 1200),
                new SungWord("per,", 1200, 1600, true),
                new SungWord(new string(SungWord.FREESTYLE, 3), 1600, 1700),
                new SungWord("&", 1700, 1800),
                new SungWord("boats", 2000, 2500, false, 1),
            }));
        }

        [Test]
        public void TestLinesAreInTheirOwnScript()
        {
            var map = Map(
                new[]
                {
                    new TimedUnit { Text = "kami", Original = "紙", StartTime = 1000, EndTime = 1400 },
                    new TimedUnit { Text = "no", Original = "の", StartTime = 1400, EndTime = 1600 },
                    // Without an original of its own.
                    new TimedUnit { Text = "fune", StartTime = 1600, EndTime = 2000 },
                    new TimedUnit { Text = "&&&", Original = "が", StartTime = 2000, EndTime = 2400 },
                    new TimedUnit { Text = "goes", StartTime = 3000, EndTime = 3500 },
                },
                new[]
                {
                    new TimedUnit { Text = "cancion,", Original = "canción,", StartTime = 4000, EndTime = 5000, SyllableBoundaries = new[] { 4500.0 }, SyllableSplits = new[] { 3 } },
                    new TimedUnit { Text = "si", StartTime = 5000, EndTime = 5500 },
                },
                new[] { new TimedUnit { Text = "boats", StartTime = 6000, EndTime = 6500 } });

            WithOriginal(map, 0, "紙の小舟が goes!");

            Assert.That(new TypeBeatRuleset().GetSungWords(map), Is.EqualTo(new[]
            {
                new SungWord("紙", 1000, 1400),
                new SungWord("の", 1400, 1600, true),
                new SungWord("小", 1600, 1800, true),
                new SungWord("舟", 1800, 2000, true),
                new SungWord("が", 2000, 2400, true),
                new SungWord("goes!", 3000, 3500),
                new SungWord("can", 4000, 4500, false, 1),
                new SungWord("ción,", 4500, 5000, true, 1),
                new SungWord("si", 5000, 5500, false, 1),
                new SungWord("boats", 6000, 6500, false, 2),
            }));
        }

        [Test]
        public void TestFreestyleCharactersInTheirOwnScript()
        {
            var map = Map(
                new[]
                {
                    new TimedUnit { Text = "si", Original = "sí", StartTime = 1000, EndTime = 1400 },
                    new TimedUnit { Text = "&&", StartTime = 1400, EndTime = 1600 },
                },
                // The song's own ampersand.
                new[]
                {
                    new TimedUnit { Text = "senor", StartTime = 2000, EndTime = 2400 },
                    new TimedUnit { Text = "senora", StartTime = 2600, EndTime = 3000 },
                },
                // Freestyle for the player only.
                new[] { new TimedUnit { Text = "&&&&", StartTime = 4000, EndTime = 5000 } });

            WithOriginal(map, 1, "senor & senora");
            WithOriginal(map, 2, "小舟");

            Assert.That(new TypeBeatRuleset().GetSungWords(map), Is.EqualTo(new[]
            {
                new SungWord("sí", 1000, 1400),
                new SungWord(new string(SungWord.FREESTYLE, 2), 1400, 1600),
                new SungWord("senor", 2000, 2400, false, 1),
                new SungWord("senora", 2600, 3000, false, 1),
                new SungWord("小", 4000, 4500, false, 2),
                new SungWord("舟", 4500, 5000, true, 2),
            }));
        }

        [Test]
        public void TestHeldLettersAreOnTheirOwn()
        {
            var map = Map(
                new[]
                {
                    held(new TimedUnit { Text = "take!", StartTime = 1000, EndTime = 2000 }, new WordHold(1, 1100, 1600)),
                    held(new TimedUnit { Text = "me", StartTime = 2000, EndTime = 3000 }, new WordHold(1, 2200, 3000)),
                    // Overlaps the one before it, so a play has none here.
                    held(new TimedUnit { Text = "so", StartTime = 3000, EndTime = 4000 }, new WordHold(1, 2900, 3500)),
                    held(new TimedUnit { Text = "&&", StartTime = 4000, EndTime = 5000 }, new WordHold(0, 4000, 4500)),
                },
                new[]
                {
                    held(new TimedUnit { Text = "ko", Original = "小", StartTime = 6000, EndTime = 7000 }, new WordHold(1, 6300, 6900)),
                    held(new TimedUnit { Text = "no", Original = "nó", StartTime = 7000, EndTime = 8000 }, new WordHold(1, 7200, 7800)),
                });

            Assert.That(new TypeBeatRuleset().GetSungWords(map), Is.EqualTo(new[]
            {
                new SungWord("t", 1000, 1100),
                new SungWord("a", 1100, 1600, true, 0, true),
                new SungWord("ke!", 1600, 2000, true),
                new SungWord("m", 2000, 2200),
                new SungWord("e", 2200, 3000, true, 0, true),
                new SungWord("so", 3000, 4000),
                new SungWord(SungWord.FREESTYLE.ToString(), 4000, 4500, false, 0, true),
                new SungWord(SungWord.FREESTYLE.ToString(), 4500, 5000, true),
                // The letter before the held one is in the same character.
                new SungWord("小", 6000, 6900, false, 1, true),
                new SungWord("n", 7000, 7200, false, 1),
                new SungWord("ó", 7200, 7800, true, 1, true),
            }));

            static TimedUnit held(TimedUnit unit, WordHold hold) => unit.WithObjects(new WordObjects { Holds = new[] { hold } });
        }

        [Test]
        public void TestNothingLandsDuringAPause()
        {
            var words = new TypeBeatRuleset().GetSungWords(Map(
                new[]
                {
                    new TimedUnit { Text = "waiting", StartTime = 1000, EndTime = 3000, Pauses = new[] { new WordPause(1800, 2200, 3) } },
                    new TimedUnit
                    {
                        Text = "paper", StartTime = 3000, EndTime = 5000, SyllableBoundaries = new[] { 3500.0 }, SyllableSplits = new[] { 2 },
                        Pauses = new[] { new WordPause(4000, 4500, 4) },
                    },
                },
                new[]
                {
                    new TimedUnit { Text = "chiisai", Original = "小さい", StartTime = 6000, EndTime = 8000, Pauses = new[] { new WordPause(6500, 7000, 4) } },
                    // One character for what is on both sides of the pause.
                    new TimedUnit { Text = "kami", Original = "紙", StartTime = 8000, EndTime = 9000, Pauses = new[] { new WordPause(8400, 8600, 2) } },
                },
                new[]
                {
                    new TimedUnit { Text = "waiting", StartTime = 10000, EndTime = 11800, Pauses = new[] { new WordPause(10900, 11050, 3) } }
                        .WithObjects(new WordObjects { Holds = new[] { new WordHold(2, 10150, 10900), new WordHold(4, 11125, 11650) } }),
                }));

            Assert.That(words, Is.EqualTo(new[]
            {
                new SungWord("wai", 1000, 1800),
                new SungWord("ting", 2200, 3000, true),
                new SungWord("pa", 3000, 3500),
                new SungWord("pe", 3500, 4000, true),
                new SungWord("r", 4500, 5000, true),
                new SungWord("小さ", 6000, 6500, false, 1),
                new SungWord("い", 7000, 8000, true, 1),
                new SungWord("紙", 8000, 9000, false, 1),
                new SungWord("wa", 10000, 10150, false, 2),
                new SungWord("i", 10150, 10900, true, 2, true),
                new SungWord("t", 11050, 11125, true, 2),
                new SungWord("i", 11125, 11650, true, 2, true),
                new SungWord("ng", 11650, 11800, true, 2),
            }));

            Assert.That(MenuLyrics.LinesFrom(words, Array.Empty<BackingWord>())[0].Times.Take(8), Is.EqualTo(new[] { 1000.0, 1050, 1100, 2200, 2250, 2300, 2350, 2400 }));
        }

        [Test]
        public void TestNothingLandsDuringAHold()
        {
            var line = MenuLyrics.LinesFrom(new[]
            {
                new SungWord("t", 1000, 1100),
                new SungWord("a", 1100, 1600, true, 0, true),
                new SungWord("ke", 1600, 2000, true),
                new SungWord("m", 2000, 2020),
                new SungWord("e", 2020, 3000, true, 0, true),
                // Starts before the hold is over.
                new SungWord("so", 2900, 4000),
            }, Array.Empty<BackingWord>()).Single();

            Assert.That(line.Text, Is.EqualTo("take me so"));
            Assert.That(line.Times, Is.EqualTo(new[] { 1000.0, 1100, 1600, 1650, 1700, 2000, 2020, 2900, 2900, 2950 }));
            Assert.That(line.Holds, Is.EqualTo(new[] { new MenuLyrics.Hold(1, 2, 1100, 1600), new MenuLyrics.Hold(6, 7, 2020, 2900) }));
        }

        [Test]
        public void TestCharactersLandAsTheyAreSung()
        {
            var lines = MenuLyrics.LinesFrom(new[]
            {
                new SungWord("pa", 1000, 1200),
                new SungWord("per", 1200, 3000, true),
                new SungWord("boat", 3000, 3040),
                // Sung before the last word is typed at its own pace, so that one is typed faster.
                new SungWord("go", 3100, 4000, false, 1),
            }, Array.Empty<BackingWord>());

            Assert.That(lines.Select(l => l.Text), Is.EqualTo(new[] { "paper boat", "go" }));
            Assert.That(lines[0].Times, Is.EqualTo(new[] { 1000.0, 1050, 1200, 1250, 1300, 1350, 3000, 3025, 3050, 3075 }));
            Assert.That(lines[1].Times, Is.EqualTo(new[] { 3100.0, 3150 }));
        }

        [Test]
        public void TestBackingVocalsBelongToTheirLine()
        {
            var ruleset = new TypeBeatRuleset();
            var map = Map(
                new[] { new TimedUnit { Text = "paper", StartTime = 1000, EndTime = 1500 } },
                new[] { new TimedUnit { Text = "boats", StartTime = 3000, EndTime = 3500 } });

            WithBacking(map, 1, new BackingVocal("ooh", 2000, 2500), new BackingVocal("ah", 3400, 4000, 0.9));

            var lines = MenuLyrics.LinesFrom(ruleset.GetSungWords(map), ruleset.GetBackingWords(map));

            Assert.That(lines.Select(l => (l.Text, l.StartTime, l.EndTime)), Is.EqualTo(new[] { ("paper", 1000.0, 1500.0), ("boats", 2000, 4000) }));
            Assert.That(lines[0].Backing, Is.Empty);
            Assert.That(lines[1].Backing.Select(w => (w.Text, w.StartTime, w.Anchor)), Is.EqualTo(new[] { ("ooh", 2000.0, (double?)null), ("ah", 3400, 0.9) }));
        }

        /// <summary>
        /// Gives a line of <paramref name="beatmap"/> another spelling, in the script of the song.
        /// </summary>
        internal static TypeBeatBeatmap WithOriginal(TypeBeatBeatmap beatmap, int line, string original)
        {
            var hitObject = (TypeBeatHitObject)beatmap.HitObjects[line];

            hitObject.Line = new LyricLine
            {
                RawText = hitObject.Line.RawText,
                StartTime = hitObject.Line.StartTime,
                EndTime = hitObject.Line.EndTime,
                SingEndTime = hitObject.Line.SingEndTime,
                Units = hitObject.Line.Units,
                Original = original,
            };

            return beatmap;
        }

        /// <summary>
        /// Gives a line of <paramref name="beatmap"/> backing vocals.
        /// </summary>
        internal static TypeBeatBeatmap WithBacking(TypeBeatBeatmap beatmap, int line, params BackingVocal[] words)
        {
            var hitObject = (TypeBeatHitObject)beatmap.HitObjects[line];

            hitObject.Line = new LyricLine
            {
                RawText = hitObject.Line.RawText,
                StartTime = hitObject.Line.StartTime,
                EndTime = hitObject.Line.EndTime,
                SingEndTime = hitObject.Line.SingEndTime,
                Units = hitObject.Line.Units,
                BackingVocals = words,
            };

            return beatmap;
        }

        /// <summary>
        /// A map of the given words, a line for each array.
        /// </summary>
        internal static TypeBeatBeatmap Map(params TimedUnit[][] lines)
        {
            var beatmap = new TypeBeatBeatmap { BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo } };

            for (int i = 0; i < lines.Length; i++)
            {
                IReadOnlyList<TimedUnit> units = lines[i];

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = units[0].StartTime,
                    Granularity = TimingGranularity.Syllable,
                    LineIndex = i,
                    Line = new LyricLine
                    {
                        RawText = string.Join(' ', units.Select(u => u.Text)),
                        StartTime = units[0].StartTime,
                        EndTime = units[^1].EndTime,
                        SingEndTime = units[^1].EndTime,
                        Units = units,
                    },
                });
            }

            return beatmap;
        }
    }
}
