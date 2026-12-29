// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys;
using typebeat.Game.Rulesets.TypeBeat.Replays;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>Korean lyrics typed on the plain keyboard (<see cref="KoreanKeyMethod"/>).</summary>
    public class KoreanKeysTest
    {
        private const double start = 1000;
        private const double step = 100;

        private static TypingEngine create(string original, bool literate = false, WordObjects? objects = null)
        {
            string[] words = original.Split(' ');
            double length = 4000.0 / words.Length;
            var units = words.Select((w, i) => new TimedUnit
            {
                Text = "word", Original = w, StartTime = start + i * length, EndTime = start + (i + 1) * length, Objects = objects ?? WordObjects.None,
            }).ToArray();

            var map = new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", FolderPath = string.Empty, AudioFileName = "a.mp3" },
                Lines = new[] { new LyricLine { RawText = string.Join(' ', units.Select(u => u.Text)), Original = original, Units = units, StartTime = start, EndTime = 9000, SingEndTime = 5000 } },
                Granularity = TimingGranularity.Word,
            };

            var engine = new TypingEngine(map, literate, polyglot: true, polyglotLanguage: "korean") { AllowWrongInput = true, WrongInputOnWordGaps = true };
            engine.Update(start);
            return engine;
        }

        private static void type(TypingEngine engine, string keys, double from = start)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                engine.Update(from + i * step);
                engine.ProcessKey(keys[i], from + i * step);
            }
        }

        private static IReadOnlyList<TypingCell> cells(TypingEngine engine) => engine.Lines[0].Cells;

        private static string typed(TypingEngine engine) => string.Concat(cells(engine).Select(c => c.TypedChar ?? '_'));

        private static void assertAllCorrect(TypingEngine engine)
            => Assert.That(cells(engine).Select(c => c.State), Is.All.EqualTo(CellState.Correct), typed(engine));

        [Test]
        public void TheKeysAreThoseOfTheTwoSetLayout()
        {
            const string keys = "qwertyuiopasdfghjklzxcvbnm";

            Assert.That(string.Concat(keys.Select(KoreanKeyMethod.LetterOf)), Is.EqualTo("ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ"));
            Assert.That(string.Concat(keys.ToUpperInvariant().Select(KoreanKeyMethod.LetterOf)), Is.EqualTo("ㅃㅉㄸㄲㅆㅛㅕㅑㅒㅖㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ"));
        }

        [TestCase("안녕 세상아", "dkssud tptkddk")]
        [TestCase("닭과 꽃을", "ekfrrhk Rhcdmf")]
        [TestCase("OK는 3월 baby", "oksms 3dnjf baby")]
        [TestCase("ㅋㅋ ㅠㅠ", "zz bb")]
        public void ALineIsTypedOnTheKeysOfItsBlocks(string original, string keys)
        {
            var engine = create(original);
            type(engine, keys);

            assertAllCorrect(engine);
            Assert.That(engine.LiveAccuracy, Is.EqualTo(1));
        }

        [Test]
        public void EachKeyIsJudgedAtItsOwnTime()
        {
            var engine = create("안녕");
            double[] due = cells(engine).Select(c => c.TargetTime).ToArray();

            for (int i = 0; i < due.Length; i++)
            {
                engine.Update(due[i]);
                engine.ProcessKey("dkssud"[i], due[i]);
            }

            Assert.That(due, Is.Unique);
            Assert.That(cells(engine).Select(c => c.JudgedDelta), Is.All.Zero);
        }

        [Test]
        public void OnlyALetterOfAnotherScriptLeavesTheMapToTheInputMethod([Values] bool literate)
        {
            foreach (string original in new[] { "안녕 baby 12", "ㄳ ㅄ", "hello" })
                Assert.That(create(original, literate).ReadsPlainKeys, Is.True, original);

            foreach (string original in new[] { "愛 사랑", "その 말" })
                Assert.That(create(original, literate).ReadsPlainKeys, Is.False, original);
        }

        [Test]
        public void LiterateKeepsTheCapitalsAndMarksOfALineAndForgivesShiftOnlyWhereItTypesTheSame()
        {
            var engine = create("OK, 안녕!", literate: true);
            type(engine, "OK, dKssud!");
            assertAllCorrect(engine);

            engine = create("사", literate: true);
            type(engine, "Tk");
            Assert.That((cells(engine)[0].State, cells(engine)[0].TypedChar), Is.EqualTo((CellState.Wrong, (char?)'ㅆ')));
        }

        [Test]
        public void TextFromAnInputMethodStillCounts([Values("ㅇㅏㄴㄴㅕㅇ", "안녕")] string text, [Values] bool keys)
        {
            var engine = create("안녕");
            engine.PolyglotKeys = keys;
            type(engine, string.Concat(PolyglotText.InputCharacters(text)));
            assertAllCorrect(engine);
        }

        [Test]
        public void AWrongKeyIsTheLetterItTypesAndCanBeTakenBack()
        {
            var engine = create("안녕");
            type(engine, "dj");
            Assert.That((typed(engine)[..2], cells(engine)[1].State), Is.EqualTo(("ㅇㅓ", CellState.Wrong)));

            Assert.That(engine.ProcessBackspace(), Is.True);
            type(engine, "kssud", start + 200);
            assertAllCorrect(engine);
        }

        [Test]
        public void GatekeeperRefusesTheLetterAndWaitsForTheRightOne()
        {
            var engine = create("안");
            var refused = new List<char>();
            engine.AllowWrongInput = false;
            engine.WrongKeyRejected += refused.Add;

            type(engine, "djr");
            Assert.That((string.Concat(refused), engine.CaretIndex), Is.EqualTo(("ㅓㄱ", 1)));
            type(engine, "ks", start + 300);
            assertAllCorrect(engine);
        }

        [TestCase("안녕", "udssdk")]
        [TestCase("OK는", "sksmo")]
        [TestCase("사A", "akt")]
        public void AWordIsTypedInAnyOrder(string original, string keys)
        {
            var engine = create(original);
            engine.AnyOrderWithinWord = true;
            type(engine, keys);
            assertAllCorrect(engine);
            Assert.That(engine.LiveAccuracy, Is.EqualTo(1));
        }

        [Test]
        public void AVowelIsHeldByItsLastKey([Values] bool anyOrder)
        {
            // The vowel of 와 is two keys, and the second is the one that stays down.
            var held = new WordObjects { Holds = new[] { new WordHold(1, 1500, 4000) { OriginalChar = 0 } } };
            var engine = create("와", objects: held);
            engine.AnyOrderWithinWord = anyOrder;
            var tails = new List<HoldTailJudgement>();
            engine.HoldTailJudged += tails.Add;

            Assert.That(cells(engine).Select(c => c.HoldEnd != null), Is.EqualTo(new[] { false, false, true }));

            type(engine, "dh");
            Assert.That(engine.ActiveHold, Is.Null);
            type(engine, "k", 1500);
            Assert.That(engine.ActiveHold?.CellIndex, Is.EqualTo(2));

            engine.Update(4000);
            Assert.That(tails.Single().Type, Is.EqualTo(JudgementType.Great));
        }

        [Test]
        public void ACompoundLetterOnItsOwnTakesBothItsKeys()
        {
            var engine = create("ㄳㅘ");
            type(engine, "r");
            Assert.That((engine.PolyglotKeyGuide(0, 0)?.Typed, engine.CaretIndex), Is.EqualTo(("ㄱ", 0)));
            type(engine, "thk", start + step);
            assertAllCorrect(engine);

            // Left half typed, and a wrong key from the start.
            engine = create("ㄳㅘㄳ");
            type(engine, "rhkk");
            Assert.That(typed(engine), Is.EqualTo("ㄱㅘㅏ"));
            Assert.That(cells(engine).Select(c => c.State), Is.EqualTo(new[] { CellState.Wrong, CellState.Correct, CellState.Wrong }));
        }

        [Test]
        public void AReplayOfTheKeysTypesTheSame()
        {
            var watched = create("OK는");
            watched.AnyOrderWithinWord = true;

            foreach (var (key, i) in "sksmo".Select((k, i) => (k, i)))
                ReplayEngineFeed.Apply(watched, new TypeBeatReplayFrame(start + i * step, key));

            assertAllCorrect(watched);
        }
    }
}
