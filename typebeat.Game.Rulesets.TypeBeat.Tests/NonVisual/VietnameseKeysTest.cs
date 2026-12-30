// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>Vietnamese typed with Telex or VNI keys, letter by letter. In the keys below, &lt; is a backspace.</summary>
    public class VietnameseKeysTest
    {
        /// <summary>One line of a second to a word from 1000, and a line of its own long after.</summary>
        private static TypingEngine create(string lyric, bool literate = false, WordHold? hold = null)
        {
            var units = lyric.Split(' ').Select((word, i) => new TimedUnit { Text = "word", Original = word, StartTime = 1000 + i * 1000, EndTime = 2000 + i * 1000 }).ToArray();

            if (hold is WordHold held)
                units[0] = units[0].WithObjects(new WordObjects { Holds = new[] { held } });

            double end = units[^1].EndTime;
            var last = new TimedUnit { Text = "next", StartTime = 20000, EndTime = 21000 };

            var engine = new TypingEngine(new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", FolderPath = string.Empty, AudioFileName = "a.mp3" },
                Lines = new[]
                {
                    new LyricLine { RawText = "word", Units = units, StartTime = 1000, EndTime = end, SingEndTime = end },
                    new LyricLine { RawText = "next", Units = new[] { last }, StartTime = 20000, EndTime = 21000, SingEndTime = 21000 },
                },
                Granularity = TimingGranularity.Word,
            }, literate: literate, polyglot: true, polyglotLanguage: "vietnamese") { AllowWrongInput = true, FletcherEnabled = true, BoundedRush = true };

            Assert.That(engine.UsesPolyglotKeys, Is.True);
            engine.Update(1000);
            return engine;
        }

        private static TypingEngine type(TypingEngine engine, string keys, double from = 1000, double step = 10)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                engine.Update(from + i * step);

                if (keys[i] == '<')
                    engine.ProcessBackspace();
                else
                    engine.ProcessKey(keys[i], from + i * step);
            }

            return engine;
        }

        /// <summary>The first line as it was typed: a wrong letter in brackets, an empty cell as a dot.</summary>
        private static string typed(TypingEngine engine)
            => string.Concat(engine.Lines[0].Cells.Select(c => c.State == CellState.Correct ? c.TypedChar.ToString() : c.State == CellState.Wrong ? $"({c.TypedChar})" : "."));

        private static double[] times(TypingEngine engine) => engine.BuildResults().SyncTimeline.Select(s => s.Time).ToArray();

        // Marks after their letter, at the end of the syllable and mixed.
        [TestCase("tiếng", "tieesng", "tieseng", "tieengs", "tienges", "tiengse", "tie61ng", "tieng16", "tie6ngs")]
        [TestCase("người", "nguwowif", "nguowif", "nguoiwf", "nguwfowi", "ngwowfi", "ngu7o72i", "nguoi72", "ng][if")]
        [TestCase("được", "dduwowcj", "dduocwj", "duowcjd", "duwowjcd", "d9u7o75c", "duoc975")]
        [TestCase("đường", "dduwowngf", "duongwfd", "duongdfw", "duong729")]
        [TestCase("mưa", "muwa", "muaw", "mua7", "mwa")]
        [TestCase("nguyễn", "nguyeenx", "nguyexen", "nguye64n")]
        [TestCase("đắk", "ddaksw", "da8k19", "dawskd")]
        // One horn is enough for ươ, and the ơ may still get its own.
        [TestCase("được em", "dduwocj em", "dduwocjw em", "dduwocwj em")]
        // Either way to place the tone.
        [TestCase("hoà", "hoaf", "hofa", "hoa2")]
        [TestCase("hòa", "hoaf", "hofa")]
        [TestCase("ngoẻo", "ngoreo", "ngoeor")]
        // A letter that is also the mark of the one before.
        [TestCase("êe", "eee", "e6e", "ee6")]
        [TestCase("ôôông", "oooooong", "o6o6o6ng", "ooo666ng", "ooo6oong")]
        [TestCase("đd", "ddd", "d9d", "dd9")]
        [TestCase("ás", "ass", "a1s", "as1")]
        [TestCase("ưư", "ww", "uwuw", "uuww", "u7u7")]
        [TestCase("số1", "soos1", "so611")]
        // Words that are not Vietnamese.
        [TestCase("show", "show")]
        [TestCase("café", "cafes", "cafe1")]
        [TestCase("áw", "asw", "aws")]
        [TestCase("tiếng show 24h em", "tieesng show 24h em")]
        public void EveryOrderOfTheMarks(string lyric, params string[] spellings)
        {
            foreach (string keys in spellings)
            {
                var engine = type(create(lyric), keys);
                Assert.That((typed(engine), engine.PendingInput, engine.LiveAccuracy), Is.EqualTo((lyric, string.Empty, 1.0)), keys);
            }
        }

        [Test]
        public void EachLetterIsJudgedAtItsOwnKey()
        {
            Assert.That(times(type(create("tiếng"), "tieengs")), Is.EqualTo(new[] { 1000, 1010, 1020, 1040, 1050 }));
            Assert.That(times(type(create("đường"), "duongwfd")), Is.EqualTo(new[] { 1000, 1010, 1020, 1030, 1040 }));
        }

        [Test]
        public void ALetterIsTypedAsSoonAsItAndTheOnesBeforeItAreFinished()
        {
            var engine = type(create("người"), "nguo");
            Assert.That((engine.CaretIndex, engine.PolyglotKeyGuide(0, 2)), Is.EqualTo((2, (("uo", string.Empty, 2, 5)))));

            type(engine, "w", 1100);
            Assert.That((engine.CaretIndex, engine.PolyglotKeyGuide(0, 3)?.Typed), Is.EqualTo((3, "ơ")));

            type(engine, "if", 1200);
            Assert.That(typed(engine), Is.EqualTo("người"));
            Assert.That(times(engine), Is.EqualTo(new[] { 1000, 1010, 1020, 1030, 1200 }));

            Assert.That(type(create("tiếng"), "tien").PolyglotKeyGuide(0, 2)?.Typed, Is.EqualTo("en"));
            Assert.That(type(create("tiếng"), "tiens").PolyglotKeyGuide(0, 2)?.Typed, Is.EqualTo("én"));
            Assert.That(type(create("hoà"), "hof").PolyglotKeyGuide(0, 2)?.Typed, Is.EqualTo("f"));
        }

        [Test]
        public void AMarkNeverTypedLeavesOnlyItsLetterWrong()
        {
            Assert.That(typed(type(create("tiếng em"), "tieeng em")), Is.EqualTo("ti(ê)ng em"));
            Assert.That(typed(type(create("đường em"), "duongf em")), Is.EqualTo("(d)(u)(ò)ng em"));

            // The line ends, or is given up.
            var engine = type(create("tiếng"), "tieng");
            engine.Update(19000);
            Assert.That(typed(engine), Is.EqualTo("ti(e)ng"));

            engine = type(create("tiếng em"), "tieng");
            Assert.That(engine.ProcessEnter(1100), Is.True);
            Assert.That(typed(engine), Is.EqualTo("ti(e)ng..."));
        }

        [Test]
        public void ASyllableCanBeFinishedAfterTheLinesEnd()
        {
            Assert.That(typed(type(create("tiếng"), "tieengs", 2100)), Is.EqualTo("tiếng"));

            // Nothing more to wait for: the ơ could only get a second horn.
            var engine = type(create("được"), "dduwocj");
            engine.Update(2100);
            Assert.That(typed(engine), Is.EqualTo("được"));
        }

        [Test]
        public void AWrongKeyIsWrongWhereItIsTyped()
        {
            Assert.That(typed(type(create("tiếng"), "tir")), Is.EqualTo("ti(r).."));
            Assert.That(typed(type(create("tiếng"), "tieefng")), Is.EqualTo("ti(ê)(f)(n)"));
            Assert.That(typed(type(create("tiếng"), "tiè")), Is.EqualTo("ti(è).."));
        }

        [Test]
        public void GatekeeperRefusesAWrongKeyAndKeepsTheRest()
        {
            var engine = create("tiếng em");
            engine.AllowWrongInput = false;
            type(engine, "tieenxg ");
            Assert.That((engine.CaretIndex, engine.PendingInput, engine.ConsecutiveWrongKeys), Is.EqualTo((2, "eeng", 2)));
            Assert.That(typed(type(engine, "s em", 1100)), Is.EqualTo("tiếng em"));
        }

        [Test]
        public void CapitalsCountOnTheLetterAndNotOnItsMarks()
        {
            Assert.That(typed(type(create("Đường Ấm"), "DDUOWNGF AAMS")), Is.EqualTo("đường ấm"));

            Assert.That(typed(type(create("Đường Ấm", literate: true), "DDuWowngF AAmS")), Is.EqualTo("Đường Ấm"));
            Assert.That(typed(type(create("đường", literate: true), "DD")), Does.StartWith("(D)"));
            Assert.That(typed(type(create("Ưa", literate: true), "Wa")), Is.EqualTo("Ưa"));
            Assert.That(typed(type(create("Ưa", literate: true), "wa")), Is.EqualTo("(w)a"));
        }

        [Test]
        public void ABackspaceTakesBackAKeyAndThenALetter()
        {
            Assert.That(typed(type(create("tiếng"), "tieng<<engs")), Is.EqualTo("tiếng"));
            Assert.That(typed(type(create("tiếng"), "tieengs<<<ees")), Is.EqualTo("tiế.."));
            Assert.That(typed(type(create("tiếng"), "tieengs<<<<<tieesng")), Is.EqualTo("tiếng"));
            Assert.That(typed(type(create("tiếng em"), "tieng <<<<eengs em")), Is.EqualTo("tiếng em"));
        }

        /// <summary>A program that rewrites what is typed takes back its letters and sends them again with the mark.</summary>
        [TestCase("tiếng", "tie<ê<ếng", TestName = "Marks after the letter")]
        [TestCase("tiếng", "tie<êng<<<ếng", TestName = "The tone at the end")]
        [TestCase("tiếng", "tieng<<<êng<<<ếng", TestName = "Both marks at the end")]
        [TestCase("tiếng", "tie<éng<<<ếng", TestName = "The tone first")]
        [TestCase("đường", "duong<<<<ương<<<ờng<<<<<đường", TestName = "The first letter last")]
        [TestCase("hương", "huo<ơ<<ương", TestName = "A horn on the second letter first")]
        [TestCase("hòa", "hoa<à", TestName = "The tone on the other vowel")]
        [TestCase("hoà", "hoa<<òa", TestName = "The tone on the other vowel, before it")]
        [TestCase("ế", "ê\u0301", TestName = "A layout with keys for the tones")]
        public void LettersThatArriveComposed(string lyric, string keys)
        {
            var engine = type(create(lyric), keys);
            Assert.That((typed(engine).Normalize(), engine.PendingInput, engine.LiveAccuracy), Is.EqualTo((lyric, string.Empty, 1.0)));
        }

        [Test]
        public void AHeldVowelIsHeldByTheKeyThatFinishesIt()
        {
            var hold = new WordHold(1, 1300, 1900) { OriginalChar = 2 };
            var engine = type(create("tiếng", hold: hold), "tiees", 1100, 50);
            Assert.That(engine.ActiveHold?.PressTime, Is.EqualTo(1300));

            engine.Update(1950);
            Assert.That(engine.HoldTailJudgements.Single().Type, Is.EqualTo(JudgementType.Great));
        }
    }
}
