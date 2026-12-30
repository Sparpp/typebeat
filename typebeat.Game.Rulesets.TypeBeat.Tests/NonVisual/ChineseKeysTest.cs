// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Import;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>Chinese typed as pinyin on plain keys. What every such language does is in <see cref="PolyglotKeysTest"/>.</summary>
    public class ChineseKeysTest
    {
        private static TimedUnit unit(string text, string? original, double start = 1000, double end = 3000) => new TimedUnit { Text = text, Original = original, StartTime = start, EndTime = end };

        private static TypingEngine create(TimedUnit[] units, string? original = null, bool literate = false, UnromanisedWord[]? unromanised = null)
        {
            LyricLine line(double start, params TimedUnit[] words) => new LyricLine
            {
                RawText = string.Join(' ', words.Select(u => u.Text)), Units = words, StartTime = start, EndTime = words[^1].EndTime + 2000, SingEndTime = words[^1].EndTime,
                Original = start == 1000 ? original : null, UnromanisedWords = start == 1000 && unromanised != null ? unromanised : Array.Empty<UnromanisedWord>(),
            };

            var map = new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", FolderPath = string.Empty, AudioFileName = "a.mp3" },
                Lines = new[] { line(1000, units), line(20000, unit("next", null, 20000, 21000)) },
                Granularity = TimingGranularity.Word,
            };

            var engine = new TypingEngine(map, literate, polyglot: true, polyglotLanguage: "chinese") { AllowWrongInput = true, CaseSensitive = literate, InputEra2 = true, InputEra3 = true, StrictSpaces = true, WrongInputOnWordGaps = true };
            engine.Update(1000);
            return engine;
        }

        private static TypingEngine create(string romanised, string original) => create(new[] { unit(romanised, original) });

        /// <summary>Words one after another, a second each.</summary>
        private static TimedUnit[] words(params (string Text, string? Original)[] words) => words.Select((w, i) => unit(w.Text, w.Original, 1000 + i * 1000, 2000 + i * 1000)).ToArray();

        private static void type(TypingEngine engine, string keys, double from = 1000, double step = 100)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                engine.Update(from + i * step);
                engine.ProcessKey(keys[i], from + i * step);
            }
        }

        private static string shown(TypingEngine engine)
            => string.Join(' ', Enumerable.Range(0, engine.Lines[0].Cells.Count).Select(i => engine.PolyglotKeyGuide(0, i)?.Remaining ?? engine.Lines[0].Cells[i].Expected.ToString()));

        private static CellState[] states(TypingEngine engine) => engine.Lines[0].Cells.Select(c => c.State).ToArray();

        private static void assertTypes(TypingEngine engine, string keys)
        {
            type(engine, keys);
            Assert.That(states(engine), Is.All.EqualTo(CellState.Correct), keys);
        }

        /// <summary>What an import and the editor write under Chinese characters is what the player then types.</summary>
        [Test]
        public void EveryReadingAnImportWritesCanBeTyped()
        {
            var untypeable = new List<string>();

            using (var reader = new StreamReader(typeof(ChineseImport).Assembly.GetManifestResourceStream("typebeat.Game.Rulesets.TypeBeat.Resources.mandarin.readings.txt")!))
            {
                while (reader.ReadLine() is string line && char.IsAsciiLetter(line[0]))
                {
                    string reading = line.Split(' ')[0], character = line.Split(' ')[1][..1];
                    var engine = create(reading, character);
                    type(engine, reading);

                    if (!engine.UsesPolyglotKeys || states(engine).Any(state => state != CellState.Correct))
                        untypeable.Add(line[..Math.Min(line.Length, 12)]);
                }
            }

            Assert.That(untypeable, Is.Empty);
        }

        [TestCase("ni", "你", "ni")]
        [TestCase("nihao", "你好", "ni hao")]
        [TestCase("Ni'hao!", "你好！", "ni hao")]
        [TestCase("nǐhǎo", "你好", "ni hao")]
        [TestCase("ni3hao3", "你好", "ni hao")]
        [TestCase("tiantian", "天天", "tian tian")]
        [TestCase("aaa", "啊啊啊", "a a a")]
        [TestCase("xian", "西安", "xi an")]
        [TestCase("fangan", "方案", "fang an")]
        [TestCase("fangan", "反感", "fan gan")]
        [TestCase("fang'an", "访干", "fang an", TestName = "The mapper's own cut comes first")]
        [TestCase("qinaideren", "亲爱的人", "qin ai de ren")]
        [TestCase("sangeren", "三个人", "san ge ren")]
        [TestCase("yinyue", "音乐", "yin yue")]
        [TestCase("nuer", "女儿", "nu er")]
        [TestCase("nu:er", "女儿", "nv er")]
        [TestCase("lǜse", "绿色", "lv se")]
        [TestCase("zher", "这儿", "zhe r")]
        [TestCase("woaiOK", "我爱OK", "wo ai o k")]
        [TestCase("yiqiannian", "1000年", "1 0 0 0 nian")]
        [TestCase("wodeai", "我の爱", "wo no ai")]
        [TestCase("yiga", "𠵱家", "ga", TestName = "A character that is no cell keeps its syllable")]
        [TestCase("gwong", "光", "gwong", TestName = "One character is typed as the mapper spells it")]
        [TestCase("ngo5hai6", "我係", "ngo hai", TestName = "No pinyin, but cut by the mapper")]
        public void EachCharacterIsSpelledByItsPartOfTheWord(string romanised, string original, string expected)
        {
            var engine = create(romanised, original);
            Assert.That(engine.UsesPolyglotKeys, Is.True);
            Assert.That(shown(engine), Is.EqualTo(expected));
            assertTypes(engine, expected.Replace(" ", string.Empty));
        }

        [TestCase("ngohai", "我係")]
        [TestCase("nihao", "你")]
        [TestCase("ni", "你好")]
        [TestCase("nihaoma", "你好")]
        public void OnlyAWordThatCannotBeSharedOutIsLeftToTheInputMethod(string romanised, string original)
            => Assert.That(create(romanised, original).UsesPolyglotKeys, Is.EqualTo(original.Length == 1));

        [Test]
        public void AWordWithNoTypedTextIsLeftToTheInputMethod()
        {
            // Read as a whole, xian would be shared out over both words.
            var engine = create(new[] { unit("xian", "先", 1000, 2000) }, unromanised: new[] { new UnromanisedWord(1, "安", 2000, 3000) });
            Assert.That(engine.ReadsPlainKeys, Is.False);
        }

        [TestCase("nv", "女", "nv nu nyu")]
        [TestCase("nu", "女", "nv nu nyu NV")]
        [TestCase("lue", "略", "lve lue lyue lu:e")]
        [TestCase("lyue", "略", "lve lue")]
        [TestCase("qu", "去", "qu qv")]
        [TestCase("yuan", "远", "yuan yvan")]
        [TestCase("er", "儿", "er r")]
        [TestCase("r", "儿", "er r")]
        public void EverySpellingPlayersUseCounts(string romanised, string original, string spellings)
        {
            foreach (string spelling in spellings.Split(' '))
                assertTypes(create(romanised, original), spelling);
        }

        [Test]
        public void ACharacterIsJudgedAtItsFirstKeyUnderTheMappersSubdivision()
        {
            var word = new TimedUnit { Text = "fangan", Original = "方案", StartTime = 1000, EndTime = 3000, SyllableBoundaries = new[] { 2000d }, SyllableSplits = new[] { 4 } };

            // The a of 案 is pressed 100 ms before it is sung, its n on time. An apostrophe is no part of it.
            foreach (string keys in new[] { "fangan", "fang'an" })
            {
                var engine = create(new[] { word });
                type(engine, keys, 1000, 900d / (keys.Length - 2));
                Assert.That(engine.Lines[0].Cells.Select(c => c.JudgedDelta), Is.EqualTo(new double?[] { 0, -100 }), keys);
            }
        }

        [Test]
        public void TheGuideFollowsTheSpellingThePlayerBegan()
        {
            var engine = create("luelue", "略略");
            type(engine, "ly");
            Assert.That(engine.PolyglotKeyGuide(0, 0), Is.EqualTo(("ly", "ue", 0, 1)));
            type(engine, "ue'l", 1200);
            Assert.That(engine.PolyglotKeyGuide(0, 1), Is.EqualTo(("'l", "ue", 1, 2)));
        }

        [TestCase("我爱你", "wo ai ni")]
        [TestCase("我爱 你", "wo ai ni")]
        [TestCase("我 爱你", "woai ni")]
        [TestCase("我爱你", "ngo oi nei")]
        public void AnOriginalOfTheWholeLineTakesItsReadingsFromTheWholeLine(string original, string typed)
        {
            var engine = create(words(typed.Split(' ').Select(t => (t, (string?)null)).ToArray()), original);
            Assert.That(engine.UsesPolyglotKeys, Is.True);

            string[] gaps = original.Split(' ');
            assertTypes(engine, gaps.Length == 1 ? typed.Replace(" ", string.Empty) : gaps[0].Length == 1 ? "wo aini" : "woai ni");
        }

        [Test]
        public void TheRestOfAMixedLineIsOrdinaryPresses()
        {
            assertTypes(create(words(("baby", null), ("ni", "你"), ("cafe2", "café2"))), "baby ni cafe2");

            var engine = create(words(("Baby,", null), ("ni,", "你，"), ("hao?!", "“好”？！")), literate: true);
            assertTypes(engine, "Baby, ni, \"hao\"?!");
        }

        [Test]
        public void CharactersFromAnInputMethodStillCount()
        {
            assertTypes(create("nihao", "你好"), "你好");
            assertTypes(create("nihao", "你好"), "ni好");
            assertTypes(create("nihao", "你好"), "n你hao");
        }

        [Test]
        public void SpaceConfirmsACharacterAndSkipsAWordOnlyAfterThat()
        {
            var engine = create(words(("nihao", "你好"), ("ma", "吗")));
            engine.SpaceSkipsWord = true;
            assertTypes(engine, "ni hao ma");

            engine = create(words(("nihao", "你好"), ("ma", "吗")));
            engine.SpaceSkipsWord = true;
            type(engine, "ni h ma");
            Assert.That(states(engine), Is.EqualTo(new[] { CellState.Correct, CellState.Abandoned, CellState.Correct, CellState.Correct }));
        }

        [Test]
        public void AWrongKeyIsFixedByABackspaceAndRefusedByGatekeeper()
        {
            var engine = create("nihao", "你好");
            type(engine, "nij");
            Assert.That(states(engine), Is.EqualTo(new[] { CellState.Correct, CellState.Wrong }));
            engine.ProcessBackspace();
            type(engine, "ha", 1300);
            engine.ProcessBackspace();
            assertTypes(engine, "ao");

            engine = create("nihao", "你好");
            engine.AllowWrongInput = false;
            type(engine, "xnjiha");
            Assert.That((engine.CaretIndex, engine.PendingInput), Is.EqualTo((1, "ha")));
            assertTypes(engine, "o");
        }

        [Test]
        public void AHeldCharacterIsHeldFromItsLastKey()
        {
            var held = unit("nihao", "你好").WithObjects(new WordObjects { Holds = new[] { new WordHold(4, 2000, 2800) { OriginalChar = 1 } } });
            var engine = create(new[] { held });

            type(engine, "niha", 1700);
            Assert.That(engine.ActiveHold, Is.Null);
            type(engine, "o", 2100);
            Assert.That(engine.ActiveHold is { CellIndex: 1, PressTime: 2100 }, Is.True);

            var tails = new List<HoldTailJudgement>();
            engine.HoldTailJudged += tails.Add;
            engine.ProcessRelease(2800);
            Assert.That(tails.Single().Type, Is.EqualTo(JudgementType.Great));
        }
    }
}
