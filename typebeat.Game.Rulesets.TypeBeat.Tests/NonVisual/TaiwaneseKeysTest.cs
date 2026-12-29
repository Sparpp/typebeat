// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Replays;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>Taiwanese on plain keys: han characters by the map's romanised text, and romanised lyrics with their tones.</summary>
    public class TaiwaneseKeysTest
    {
        private const double key_gap = 50;

        /// <summary>One line of the given words ("original/romanised", or only the romanised text), a second of singing each.</summary>
        private static TypingEngine create(string words, bool literate = false, string? lineOriginal = null, Func<TimedUnit, TimedUnit>? change = null)
        {
            var units = words.Split(' ').Select((word, i) => new TimedUnit
            {
                Text = word.Split('/')[^1], Original = word.Contains('/') ? word.Split('/')[0] : null, StartTime = 1000 + i * 1000, EndTime = 2000 + i * 1000,
            }).Select(change ?? (u => u)).ToArray();
            var next = new TimedUnit { Text = "next", StartTime = 21000, EndTime = 22000 };
            var map = new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", FolderPath = string.Empty, AudioFileName = "a.mp3" },
                Lines = new[]
                {
                    new LyricLine { RawText = string.Join(' ', units.Select(u => u.Text)), Original = lineOriginal, Units = units, StartTime = 1000, EndTime = 20000, SingEndTime = units[^1].EndTime },
                    new LyricLine { RawText = "next", Units = new[] { next }, StartTime = 21000, EndTime = 23000, SingEndTime = 22000 },
                },
                Granularity = TimingGranularity.Word,
            };

            var engine = new TypingEngine(map, literate, polyglot: true, polyglotLanguage: "taiwanese") { AllowWrongInput = true, WrongInputOnWordGaps = true, StrictSpaces = true };
            engine.Update(1000);
            return engine;
        }

        private static TypingEngine type(TypingEngine engine, string keys, double from = 1000)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                engine.Update(from + i * key_gap);
                engine.ProcessKey(keys[i], from + i * key_gap);
            }

            return engine;
        }

        /// <summary>What an input method or a phone commits for the words.</summary>
        private static string composed(string words) => new string(create(words).Lines[0].Cells.Where(c => c.IsTypeable).Select(c => c.Expected).ToArray());

        /// <summary>The time of the key each cell was judged at.</summary>
        private static IEnumerable<double?> judgedAt(TypingEngine engine) => engine.Lines[0].Cells.Select(c => c.TargetTime + c.JudgedDelta);

        private static void assertClean(TypingEngine engine, string? why = null)
        {
            Assert.That(engine.UsesPolyglotKeys, Is.True, why);
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct), why);
            Assert.That(engine.Mistypes, Is.Zero, why);
        }

        // Tai-lo, POJ and the two mixed, whichever the map has.
        [TestCase("我/gua", "gua", "goa", "gua2")]
        [TestCase("我/goa", "gua", "goa", "goa2")]
        [TestCase("水/tsui", "tsui", "chui", "chui2")]
        [TestCase("千/tshing", "tshing", "chheng", "chhing", "tsheng1")]
        [TestCase("竹/tek", "tik", "tek", "tik4")]
        [TestCase("花/hue", "hue", "hoe")]
        [TestCase("嚇/hiannh", "hiannh", "hiahnn", "hiahnn4")]
        [TestCase("惡/onn", "onn", "oonn")]
        [TestCase("園/hng", "hng", "hng5")]
        [TestCase("台灣/tâi-uân", "taiuan", "tai5oan5", "TAIUAN")]
        [TestCase("台灣/tai5uan5", "taiuan", "taioan")]
        [TestCase("今仔日/kinajit", "kinajit", "kin1a2jit8")]
        [TestCase("真愛/tsinai", "tsinai", "chin1ai3")]
        [TestCase("囡仔/gina", "gina", "gin2a2")]
        [TestCase("按呢/anne", "anne", "an2ne1")]
        [TestCase("慢々/ban-ban", "banban", "ban7ban7")]
        [TestCase("台灣/tai-wan", "taiwan", "tai5wan5")]
        [TestCase("水/water", "water")]
        [TestCase("我ê心/gua-e-sim", "guae5sim", "goa2e5sim1")]
        [TestCase("我OK/gua-ok", "guaok", "goa2ok")]
        [TestCase("\U00024B62我/tshua-gua", "gua")]
        public void AHanCharacterIsTypedAsItsSyllable(string word, params string[] typed)
        {
            foreach (string keys in typed.Append(composed(word)))
                assertClean(type(create(word), keys), keys);
        }

        [Test]
        public void EachCharacterIsJudgedAtItsOwnFirstKey()
        {
            var engine = create("台灣/tai-uan");
            var judged = new List<double>();
            engine.CharJudged += _ => judged.Add(engine.LastUpdateTime!.Value);
            type(engine, "tai5uan5");

            Assert.That(judged, Is.EqualTo(new[] { 1000 + 2 * key_gap, 1000 + 6 * key_gap }), "each is done with its last letter");
            Assert.That(judgedAt(engine), Is.EqualTo(new[] { 1000, 1000 + 4 * key_gap }).Within(0.001));
        }

        [Test]
        public void ALineReadsItsCharactersFromTheWholeTextWhenItsWordsDoNotMatch()
        {
            assertClean(type(create("gua ai li", lineOriginal: "我愛你"), "guaaili"));
            assertClean(type(create("gua ai li ok", lineOriginal: "我愛你 OK"), "goa2ai3li2 ok"));
        }

        [TestCase("我/gua 你", TestName = "No reading")]
        [TestCase("台灣/taiwan", TestName = "Not Taiwanese and not cut")]
        [TestCase("我愛你/gua", TestName = "Too few syllables")]
        [TestCase("我愛/gua-ai-li", TestName = "Too many syllables")]
        [TestCase("Привет/privet", TestName = "Another alphabet")]
        public void ALineThatCannotBeSpelledIsLeftToTheInputMethod(string words)
        {
            var engine = create(words, change: u => u.Text == "你" ? new TimedUnit { Text = "", Original = "你", StartTime = u.StartTime, EndTime = u.EndTime } : u);
            Assert.That((engine.UsesPolyglotKeys, engine.ReadsPlainKeys), Is.EqualTo((false, false)));
        }

        [Test]
        public void TheKeysStillToPressFollowTheSpellingBegun()
        {
            var engine = create("水/tsui guá/gua");
            Assert.That(engine.PolyglotKeyGuide(0, 0), Is.EqualTo((string.Empty, "tsui", 0, 1)));
            type(engine, "ch");
            Assert.That(engine.PolyglotKeyGuide(0, 0), Is.EqualTo(("ch", "ui", 0, 1)));

            type(engine, "ui gu", 1200);
            Assert.That(engine.PolyglotKeyGuide(0, engine.CaretIndex), Is.Null, "romanised lyrics show themselves");
            type(engine, "a", 1500);
            Assert.That(engine.PolyglotKeyGuide(0, engine.CaretIndex), Is.EqualTo(("a", string.Empty, 4, 5)));
        }

        // The accents with no composed letter are cells of their own.
        [TestCase("guá", 3, "gua2")]
        [TestCase("tâi-uân", 7, "tai5 uan5", "ta5i ua5n")]
        [TestCase("kiâⁿ", 4, "kiann5", "kia5nn")]
        [TestCase("siaⁿ", 4, "siann", "siann1")]
        [TestCase("tsia\u030Dh", 6, "tsiah8", "tsia8h")]
        [TestCase("m\u0304-sī", 5, "m7 si7")]
        [TestCase("nn\u0302g", 4, "nng5", "nn5g")]
        [TestCase("hó\u0358", 3, "hoo2", "ho2o")]
        [TestCase("ho\u0358", 3, "hoo", "hoo1")]
        [TestCase("tâiuân", 6, "tai5uan5")]
        [TestCase("tsi\u030Dt-ê", 7, "tsit8 e5")]
        [TestCase("kim-á", 5, "kim a2", "kim1 a2")]
        [TestCase("café", 4, "cafe")]
        [TestCase("tû\u0324", 3, "tu5")]
        public void RomanisedLettersAreTypedOnTheirOwnKeysAndTheToneAsADigit(string original, int cells, params string[] typed)
        {
            Assert.That(create($"{original}/x").Lines[0].Cells, Has.Count.EqualTo(cells));

            foreach (string keys in typed.Append(composed($"{original}/x")))
                assertClean(type(create($"{original}/x"), keys), keys);
        }

        [TestCase("tâi", "tai5", 0, 1, 2)]
        [TestCase("kiâⁿ", "kiann5", 0, 1, 2, 3)]
        [TestCase("tsia\u030Dh", "tsiah8", 0, 1, 2, 3, 3, 4)]
        [TestCase("tsia\u030Dh", "tsia\u030Dh", 0, 1, 2, 3, 4, 5)]
        [TestCase("hó\u0358", "hoo2", 0, 1, 2)]
        public void EachCellIsJudgedAtItsOwnLetterNotAtTheTone(string original, string keys, params int[] at)
        {
            var engine = create($"{original}/x");
            type(engine, keys);
            Assert.That(judgedAt(engine), Is.EqualTo(at.Select(k => 1000 + k * key_gap)).Within(0.001));
        }

        [Test]
        public void AToneThatIsMissingOrWrongCostsItsLetterOnly()
        {
            foreach (string keys in new[] { "tai uan5", "tai3 uan5", "ta3i uan5" })
            {
                var engine = type(create("tâi-uân/x"), keys);
                Assert.That(engine.Lines[0].Cells.Select((c, i) => (c, i)).Where(c => c.c.State != CellState.Correct).Select(c => (c.i, c.c.State, c.c.TypedChar)),
                    Is.EqualTo(new[] { (1, CellState.Wrong, (char?)'a') }), keys);
                Assert.That(engine.Mistypes, Is.EqualTo(1), keys);
            }

            var mark = type(create("m\u0304-sī/x"), "m si7");
            Assert.That(mark.Lines[0].Cells.Select(c => c.State), Is.EqualTo(new[] { CellState.Correct, CellState.Wrong, CellState.Correct, CellState.Correct, CellState.Correct }));
        }

        [Test]
        public void GatekeeperRejectsAWrongToneAndKeepsTheLetters()
        {
            var engine = create("tâi/x 我/gua");
            engine.AllowWrongInput = false;
            type(engine, "tai3");
            Assert.That((engine.PendingInput, engine.CaretIndex, engine.Mistypes), Is.EqualTo(("ai", 1, 1)));
            type(engine, "5 gxoa", 1300);
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
            Assert.That(engine.Mistypes, Is.EqualTo(2));
        }

        [Test]
        public void BackspaceTakesBackAKeyThenACellWhichCanBeRetyped()
        {
            var engine = type(create("tsia\u030Dh/x"), "tsiah");
            engine.ProcessBackspace();
            Assert.That(engine.PendingInput, Is.EqualTo("a"));
            type(engine, "h8", 1300);
            assertClean(engine);

            engine.ProcessBackspace();
            engine.ProcessBackspace();
            type(engine, "h8", 1500);
            assertClean(engine, "from the accent");

            for (int i = 0; i < 3; i++)
                engine.ProcessBackspace();
            type(engine, "ah8", 1700);
            assertClean(engine, "from its letter");

            engine = type(create("我/gua"), "gx");
            Assert.That(engine.Lines[0].Cells[0].State, Is.EqualTo(CellState.Wrong));
            engine.ProcessBackspace();
            type(engine, "goa", 1500);
            Assert.That(engine.Lines[0].Cells[0].State, Is.EqualTo(CellState.Correct));
        }

        [Test]
        public void ASpaceConfirmsACharacterButTypesAGapAndSkipsAWord()
        {
            assertClean(type(create("台灣/tai-uan 我/gua"), "tai uan gua"), "confirmed, then the gap");
            assertClean(type(create("台灣/tai-uan 我/gua"), "tai5 uan5 gua2"), "after the tone too");

            foreach (string keys in new[] { "ta gua", "tai5  gua" })
            {
                var engine = create("台灣/tai-uan 我/gua");
                engine.SpaceSkipsWord = true;
                type(engine, keys);
                Assert.That(engine.Lines[0].Cells.Select(c => c.State).TakeLast(3), Is.EqualTo(new[] { CellState.Abandoned, CellState.Correct, CellState.Correct }), keys);
            }

            var romanised = create("kiâⁿ/x 我/gua");
            romanised.SpaceSkipsWord = true;
            type(romanised, "kia5 gua");
            Assert.That(romanised.Lines[0].Cells.Select(c => c.State).Skip(3), Is.EqualTo(new[] { CellState.Abandoned, CellState.Correct, CellState.Correct }));
        }

        [TestCase("愛/ai", "ai", "", 0)]
        [TestCase("âi/ai", "a5", "i", 0)]
        [TestCase("a\u030Dh/ah", "a", "8h", 0)]
        public void AHoldIsHeldWithTheLastKeyOfItsLetter(string word, string head, string rest, int cell)
        {
            var engine = create(word, change: u => u.WithObjects(new WordObjects { Holds = new[] { new WordHold(0, 1000, 1700) { OriginalChar = 0 } } }));
            Assert.That(engine.Lines[0].Cells[cell].HoldEnd, Is.Not.Null);

            type(engine, head);
            Assert.That(engine.ActiveHold?.CellIndex, Is.EqualTo(cell));
            engine.Update(1700);
            Assert.That(engine.ActiveHold, Is.Null, "held to its end");
            assertClean(type(engine, rest, 1700));
            Assert.That(engine.Combo, Is.GreaterThan(engine.Lines[0].Cells.Count - 1));
        }

        [Test]
        public void LatinWordsDigitsAndMarksAreOrdinaryPresses()
        {
            assertClean(type(create("我/gua love 2 你/li"), "gua love 2 li"));
            Assert.That(type(create("love 你/li"), "love5").Mistypes, Is.EqualTo(1), "no tone there");
            assertClean(type(create("我，OK。/gua-OK \u00C2i/Ai", literate: true), "gua,OK. A5i"));
            Assert.That(type(create("\u00C2i/Ai", literate: true), "a5i").Mistypes, Is.GreaterThan(0));
        }

        [Test]
        public void AReplayReadsTheSamePresses()
        {
            const string keys = "tai5 uan5 kia3nn5 goa2 li";
            var live = create("台灣/tai-uan kiâⁿ/x 我/gua 你/li");
            var watched = create("台灣/tai-uan kiâⁿ/x 我/gua 你/li");
            var header = TypeBeatReplayRecorder.HeaderFramesFor(live, 1000, false);

            foreach (var frame in new[] { header.Config, header.Extended, header.Third })
                ReplayEngineFeed.Apply(watched, frame);

            for (int i = 0; i < keys.Length; i++)
            {
                double time = 1000 + i * key_gap;
                live.Update(time);

                if (live.ProcessKey(keys[i], time))
                    ReplayEngineFeed.Apply(watched, new TypeBeatReplayFrame(time, keys[i]));
            }

            Assert.That(watched.Lines[0].Cells.Select(c => (c.State, c.JudgedDelta)), Is.EqualTo(live.Lines[0].Cells.Select(c => (c.State, c.JudgedDelta))));
            Assert.That(live.Lines[0].Cells.Count(c => c.State != CellState.Correct), Is.EqualTo(1), "the wrong tone");
        }
    }
}
