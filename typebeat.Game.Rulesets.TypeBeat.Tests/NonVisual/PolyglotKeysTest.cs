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
    /// <summary>
    /// The engine's half of a script typed on plain keys (<see cref="TypingEngine.PolyglotKeys"/>), on a made-up method, so a
    /// language's own tests only cover its spellings. Each Greek letter below is typed with the keys the table gives it.
    /// </summary>
    public class PolyglotKeysTest
    {
        /// <summary>α is "ab", β is "c" or "cd", γδ together are "xyz" and settle as γ x, δ y, "éλ" is "é1". Anything else is typed as it is.</summary>
        private class TestMethod : PolyglotKeyMethod
        {
            public override bool SpaceConfirms => true;

            public override bool ShowsRemainingKeys => true;

            public override PolyglotKeyPlan PlanFor(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive) => new Plan(line);

            private class Plan : PolyglotKeyPlan
            {
                private readonly TypingLine line;

                public Plan(TypingLine line)
                {
                    this.line = line;
                }

                public override bool Ignores(char key, int cell) => key == '0' && cell > 0;

                public override char Translate(char key, int cell) => line.Cells[cell].Expected == 'π' && key == 'p' ? 'π' : key;

                public override PolyglotKeyGroup? GroupAt(int cell) => line.Cells[cell].Expected switch
                {
                    'α' => new Group(cell, 1, "ab"),
                    'β' => new Group(cell, 1, "c", "cd"),
                    'γ' => new Group(cell, 2, "xyz"),
                    'é' => new Group(cell, 2, "é1"),
                    _ => null,
                };
            }

            private class Group : PolyglotKeyGroup
            {
                private readonly string[] spellings;

                public Group(int cell, int cells, params string[] spellings)
                    : base(cell, cell + cells)
                {
                    this.spellings = spellings;
                }

                public override PolyglotKeyMatch Read(string keys)
                    => new PolyglotKeyMatch(spellings.Any(s => s.Length > keys.Length && s.StartsWith(keys, StringComparison.Ordinal)),
                        spellings.Contains(keys) ? Enumerable.Range(0, EndCellExclusive - StartCell).ToArray() : null);

                public override IReadOnlyList<(char Letter, int Key)>? Unfinished(string keys)
                    => EndCellExclusive - StartCell == 1 ? null : keys.Select((k, i) => (k, i)).ToArray();

                public override string Remaining(string keys) => spellings.First(s => s.StartsWith(keys, StringComparison.Ordinal))[keys.Length..];
            }
        }

        private static TypingEngine create(string original, bool keys = true)
        {
            var unit = new TimedUnit { Text = "word", Original = original, StartTime = 1000, EndTime = 3000 };
            var line = new LyricLine { RawText = "word", Units = new[] { unit }, StartTime = 1000, EndTime = 5000, SingEndTime = 3000 };
            var map = new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", FolderPath = string.Empty, AudioFileName = "a.mp3" },
                Lines = new[] { line, new LyricLine { RawText = "next", Units = new[] { new TimedUnit { Text = "next", StartTime = 6000, EndTime = 7000 } }, StartTime = 6000, EndTime = 8000, SingEndTime = 7000 } },
                Granularity = TimingGranularity.Word,
            };

            var engine = new TypingEngine(map, new TestMethod(), polyglot: true, polyglotLanguage: "greek") { AllowWrongInput = true, PolyglotKeys = keys };
            engine.Update(1000);
            return engine;
        }

        private static bool[] type(TypingEngine engine, string keys, double from = 1000, double step = 100)
            => keys.Select((key, i) =>
            {
                engine.Update(from + i * step);
                return engine.ProcessKey(key, from + i * step);
            }).ToArray();

        private static CellState state(TypingEngine engine, int cell) => engine.Lines[0].Cells[cell].State;

        [Test]
        public void ACharacterIsJudgedAtItsFirstKeyOnceItsLastIsDown()
        {
            var engine = create("αο");
            var judged = new List<CharJudgement>();
            engine.CharJudged += judged.Add;

            Assert.That(type(engine, "a"), Is.EqualTo(new[] { true }));
            Assert.That((engine.PendingInput, engine.CaretIndex, judged.Count), Is.EqualTo(("a", 0, 0)));
            Assert.That(engine.PolyglotKeyGuide(0, 0), Is.EqualTo(("a", "b", 0, 1)));

            type(engine, "b", 1400);
            Assert.That((engine.PendingInput, engine.CaretIndex, judged.Count), Is.EqualTo((string.Empty, 1, 1)));
            Assert.That(engine.Lines[0].Cells[0].JudgedDelta, Is.Zero, "at 1000, not 1400");
        }

        [Test]
        public void KeysThatCouldGoOnWaitForTheNextOne()
        {
            var engine = create("ββο");

            type(engine, "c");
            Assert.That((engine.PendingInput, engine.CaretIndex), Is.EqualTo(("c", 0)));

            type(engine, "cd", 1200);
            Assert.That(state(engine, 0), Is.EqualTo(CellState.Correct));
            Assert.That(state(engine, 1), Is.EqualTo(CellState.Correct));
            Assert.That(engine.CaretIndex, Is.EqualTo(2));
        }

        [Test]
        public void AWrongKeyIsJudgedOnTheCharacterAndGatekeeperKeepsWhatWasRight()
        {
            var engine = create("αο");
            type(engine, "aq");
            Assert.That((state(engine, 0), engine.Lines[0].Cells[0].TypedChar, engine.CaretIndex), Is.EqualTo((CellState.Wrong, (char?)'q', 1)));

            engine = create("αο");
            engine.AllowWrongInput = false;
            type(engine, "aq");
            Assert.That((engine.PendingInput, engine.CaretIndex, engine.ConsecutiveWrongKeys), Is.EqualTo(("a", 0, 1)));
            type(engine, "b", 1200);
            Assert.That(state(engine, 0), Is.EqualTo(CellState.Correct));
        }

        [Test]
        public void AnUnfinishedGroupIsTypedAsItStandsByTheNextKeyAndTheLinesEnd()
        {
            var engine = create("γδο");
            type(engine, "xyο");
            Assert.That(Enumerable.Range(0, 3).Select(i => state(engine, i)), Is.EqualTo(new[] { CellState.Wrong, CellState.Wrong, CellState.Correct }));
            Assert.That(engine.Lines[0].Cells[1].TypedChar, Is.EqualTo('y'));

            engine = create("γδο");
            type(engine, "xy");
            engine.Update(9000);
            Assert.That(engine.Lines[0].Cells.Select(c => c.TypedChar), Is.EqualTo(new char?[] { 'x', 'y', null }));

            engine = create("οβ");
            type(engine, "οc");
            engine.Update(9000);
            Assert.That(state(engine, 1), Is.EqualTo(CellState.Correct), "complete as it stands");
        }

        [Test]
        public void ABackspaceTakesBackAKeyBeforeItTakesBackACharacter()
        {
            var engine = create("αα");
            type(engine, "aba");

            Assert.That(engine.ProcessBackspace(), Is.True);
            Assert.That((engine.PendingInput, engine.CaretIndex), Is.EqualTo((string.Empty, 1)));
            Assert.That(engine.ProcessBackspace(), Is.True);
            Assert.That(engine.CaretIndex, Is.Zero);
        }

        [Test]
        public void ASpaceConfirmsOnceAndThenMeansWhatItAlwaysDid()
        {
            var engine = create("αο");
            engine.SpaceSkipsWord = true;
            type(engine, "ab");

            Assert.That(engine.ProcessKey(' ', 1300), Is.True, "recorded, or a replay would take the next space for it");
            Assert.That(engine.CaretIndex, Is.EqualTo(1));
            Assert.That(engine.ProcessKey(' ', 1400), Is.True);
            Assert.That(state(engine, 1), Is.EqualTo(CellState.Abandoned));

            engine = create("γδο");
            engine.SpaceSkipsWord = true;
            type(engine, "x ");
            Assert.That(state(engine, 1), Is.EqualTo(CellState.Abandoned), "nothing was finished to confirm");
        }

        [Test]
        public void AnIgnoredKeyChangesNothing()
        {
            var engine = create("αο");
            engine.SpaceSkipsWord = engine.ManualNewlines = engine.NewlineOnTypedLetter = true;

            Assert.That(type(engine, "ab0 0ο0"), Is.EqualTo(new[] { true, true, false, true, false, true, false }));
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct), "the space still confirms");
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((0, 2)));
        }

        [Test]
        public void ALayoutKeyIsTheLetterItTypes()
        {
            var engine = create("ππ");
            type(engine, "pq");
            Assert.That((state(engine, 0), engine.Lines[0].Cells[0].TypedChar), Is.EqualTo((CellState.Correct, (char?)'π')));
            Assert.That(engine.Lines[0].Cells[1].TypedChar, Is.EqualTo('q'));
        }

        [Test]
        public void ACharacterThatArrivesComposedStillCounts([Values] bool keys)
        {
            var engine = create("αβπ", keys);
            type(engine, "αβπ");
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
        }

        [Test]
        public void ALetterItsGroupReadsWaitsForTheRestOfTheGroup()
        {
            var engine = create("éλο");
            type(engine, "é");
            Assert.That((engine.PendingInput, engine.CaretIndex), Is.EqualTo(("é", 0)));
            type(engine, "1ο", 1100);
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
        }

        [Test]
        public void AReplayWithoutTheEraMatchesEachPressAsItIs()
        {
            var engine = create("αο", keys: false);
            type(engine, "ab");
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Wrong));
        }

        [Test]
        public void TheRecordedHeaderReadsTheKeysAgain()
        {
            var live = create("αβο");
            var header = TypeBeatReplayRecorder.HeaderFramesFor(live, 1000, false);
            var watched = create("αβο", keys: false);

            foreach (var frame in new[] { header.Config, header.Extended, header.Third })
                ReplayEngineFeed.Apply(watched, frame);

            Assert.That(watched.PolyglotKeys, Is.True);

            foreach (var (key, i) in "abcο".Select((k, i) => (k, i)))
                ReplayEngineFeed.Apply(watched, new TypeBeatReplayFrame(1000 + i * 100, key));

            Assert.That(watched.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
        }

        [Test]
        public void ALanguageWithoutAMethodIsTypedThroughTheOS()
        {
            var map = create("αβ").Beatmap;
            var russian = new TypingEngine(map, polyglot: true, polyglotLanguage: "russian");
            Assert.That((russian.UsesPolyglotKeys, russian.PolyglotKeys, russian.ReadsPlainKeys), Is.EqualTo((false, false, false)));
            Assert.That(new TypingEngine(map).ReadsPlainKeys, Is.True);
        }
    }
}
