// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

// A held letter that ends its line keeps the caret on that line while the hold is down
// (TypingEngine.CaretWaitsOnHold). The fixture is the reported case, Foo Fighters - The Pretender
// [Falsehoods] (set 1105, beatmap 1790): "so who" with a hold on the last 'o' over
// [186188.74, 186545.01], then "are you" from 186891.83. With the automatic hand-over (Manual
// Newlines off), the press of that 'o' used to roll the caret onto "are you" at once, early or on
// time, so the player was moved on while still holding the letter.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class HeldLastLetterCaretTest
    {
        #region Fixture

        private const double so_start = 185417.83910393325;
        private const double who_start = 185851.36511549394;
        private const double who_end = 186545.00673399106;
        private const double o_hold_start = 186188.74434142213;
        private const double are_start = 186891.8275432396;
        private const double you_start = 187238.64835248815;
        private const double you_end = 187932.28997098526;
        private const double u_hold_start = 187593.10761113613;
        private const double yeah_start = 188245.4370359359;

        /// <summary>The cells of "so who": s, o, gap, w, h, o. The held 'o' is the line's last.</summary>
        private const int held_o = 5;

        private static TimedUnit word(string text, double start, double end, WordHold? hold = null) => new TimedUnit
        {
            Text = text,
            StartTime = start,
            EndTime = end,
            Source = TimingSource.Explicit,
            Objects = hold is WordHold h ? new WordObjects { Holds = new[] { h } } : WordObjects.None,
        };

        /// <summary>The two lines as the decoder builds them: each line's window runs to the next line's start.</summary>
        private static LyricLine[] pretender() => new[]
        {
            new LyricLine
            {
                RawText = "so who", StartTime = so_start, EndTime = are_start, SingEndTime = who_end,
                Units = new[] { word("so", so_start, who_start), word("who", who_start, who_end, new WordHold(2, o_hold_start, who_end)) },
            },
            new LyricLine
            {
                RawText = "are you", StartTime = are_start, EndTime = yeah_start, SingEndTime = you_end,
                Units = new[] { word("are", are_start, you_start), word("you", you_start, you_end, new WordHold(2, u_hold_start, you_end)) },
            },
        };

        /// <summary>
        /// The engine a live play builds (<see cref="DrawableTypeBeatRuleset"/>'s factory, every live era
        /// flag), with the two user settings the playfield applies: Space to Skip off and Manual Newlines as given.
        /// </summary>
        private static TypingEngine liveEngine(LyricLine[] lines, bool manualNewlines)
        {
            var map = new TypeBeatBeatmap();
            map.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;

            for (int i = 0; i < lines.Length; i++)
                map.HitObjects.Add(new TypeBeatHitObject { StartTime = lines[i].StartTime, LineIndex = i, Line = lines[i], Granularity = TimingGranularity.Syllable });

            foreach (var hitObject in map.HitObjects)
                hitObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty(), CancellationToken.None);

            var engine = new DrawableTypeBeatRuleset(new TypeBeatRuleset(), map, Array.Empty<Mod>()).Engine;
            engine.SpaceSkipsWord = false;
            engine.ManualNewlines = manualNewlines;
            engine.NewlineOnTypedLetter = manualNewlines;
            return engine;
        }

        /// <summary>A play driven as the key handler drives it: the engine advanced frame by frame, and to each input's own time first.</summary>
        private sealed class Play
        {
            public readonly TypingEngine Engine;
            public readonly List<HoldTailJudgement> Tails = new List<HoldTailJudgement>();
            public readonly List<CharJudgement> Chars = new List<CharJudgement>();
            public int Breaks;
            private double now;

            public Play(TypingEngine engine, double start)
            {
                Engine = engine;
                now = start;
                engine.HoldTailJudged += Tails.Add;
                engine.CharJudged += Chars.Add;
                engine.ComboBroken += () => Breaks++;
                engine.Update(now);
            }

            public void RunTo(double time)
            {
                for (; now + 16 < time; now += 16)
                    Engine.Update(now);

                now = Math.Max(now, time);
                Engine.Update(now);
            }

            public void Press(char c, double time)
            {
                RunTo(time);
                Assert.That(Engine.ProcessKey(c, time), Is.True, $"'{c}' @ {time}");
            }

            /// <summary>The held key going up, or another key going down ahead of its own press (the key handler's releaseHold).</summary>
            public void Release(double time)
            {
                RunTo(time);
                Engine.ProcessRelease(time);
            }
        }

        /// <summary>
        /// "so wh" on time, then the held 'o' at <paramref name="oPress"/> (the 'h' no later than 20 ms before it,
        /// so an early 'o' is still pressed after it).
        /// </summary>
        private static Play playUpToTheHeldO(TypingEngine engine, double oPress)
        {
            var play = new Play(engine, 185000);
            var cells = engine.Lines[0].Cells;

            for (int i = 0; i < held_o; i++)
                play.Press(cells[i].Expected, Math.Min(Math.Round(cells[i].TargetTime), oPress - 20 * (held_o - i)));

            play.Press('o', oPress);
            return play;
        }

        #endregion

        /// <summary>
        /// THE REPORT: the held 'o' pressed early (and on time, which rolled the caret just the same), then held
        /// with no other key. The caret stays on "so who" until the hold's end, the tail is Great there, and only
        /// then does the caret move on to "are you". Nothing breaks combo.
        /// </summary>
        [TestCase(185900)]
        [TestCase(186000)]
        [TestCase(186150)]
        [TestCase(186200)]
        public void TheCaretStaysOnTheLineWhileItsLastLetterIsHeld(double oPress)
        {
            var engine = liveEngine(pretender(), manualNewlines: false);
            Assert.That(engine.Lines[0].Cells[held_o].TargetTime, Is.EqualTo(o_hold_start), "the fixture: the held 'o' is due at its hold's start");

            var play = playUpToTheHeldO(engine, oPress);

            Assert.Multiple(() =>
            {
                Assert.That(play.Chars.Last().Type, Is.EqualTo(JudgementType.Great), "the 'o' inside its syllable is on time");
                Assert.That(engine.ActiveHold?.CellIndex, Is.EqualTo(held_o), "the hold opened at the press");
                Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((0, 6)), "the caret stays on the line");
                Assert.That(engine.CaretWaitsOnHold, Is.True);
            });

            play.RunTo(Math.Floor(who_end));
            Assert.That((engine.ActiveLineIndex, engine.ActiveHold?.CellIndex), Is.EqualTo((0, (int?)held_o)), "still holding, still on the line, a moment before the end");

            play.RunTo(Math.Ceiling(who_end));

            Assert.Multiple(() =>
            {
                Assert.That(play.Tails.Select(t => (t.LineIndex, t.CellIndex, t.Type)), Is.EqualTo(new[] { (0, held_o, JudgementType.Great) }));
                Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)), "the caret moves on as the hold completes");
                Assert.That(engine.CaretWaitsOnHold, Is.False);
                Assert.That(play.Breaks, Is.Zero);
                Assert.That(engine.Combo, Is.EqualTo(7), "six cells and the tail");
            });
        }

        /// <summary>Let go before the end: the tail is graded at the release, and the caret moves on there.</summary>
        [Test]
        public void ReleasingTheHoldMovesTheCaretOnAtTheRelease()
        {
            var engine = liveEngine(pretender(), manualNewlines: false);
            var play = playUpToTheHeldO(engine, 186000);
            int activations = 0;
            engine.LineActivated += _ => activations++;

            play.Release(186400);

            Assert.Multiple(() =>
            {
                Assert.That(play.Tails.Single().Type, Is.EqualTo(JudgementType.Meh), "held 211 of the 356 ms from the hold's start");
                Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)));
                Assert.That(activations, Is.EqualTo(1));
            });
        }

        /// <summary>
        /// The next line's first letter pressed with the hold still down: the key handler releases the hold first
        /// (another key going down ends it), which grades the tail and moves the caret on, and the letter lands on
        /// "are you". This was the outcome before the caret waited, too: a press always finds the caret where the
        /// immediate roll left it. Released this early the tail is a Miss, so the run breaks on the hold.
        /// </summary>
        [Test]
        public void TheNextLinesLetterAfterTheEarlyReleaseLandsOnTheNextLine()
        {
            var engine = liveEngine(pretender(), manualNewlines: false);
            var play = playUpToTheHeldO(engine, 186000);

            play.Release(186300);
            play.Press('a', 186300);

            Assert.Multiple(() =>
            {
                Assert.That(play.Tails.Single().Type, Is.EqualTo(JudgementType.Miss), "held 111 of 356 ms");
                Assert.That(play.Chars.Last().LineIndex, Is.EqualTo(1));
                Assert.That(play.Chars.Last().CellIndex, Is.Zero);
                Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 1)));
            });
        }

        /// <summary>
        /// A press that reaches the engine with the hold still down and no release before it (a stored run, or a
        /// press whose text resolved after the hold opened): the waiting caret moves on first and the hold stays
        /// down, so the press lands on "are you" and the hold still completes Great, exactly as the immediate
        /// roll played it.
        /// </summary>
        [Test]
        public void AnInputWithTheHoldStillDownFindsTheCaretWhereTheImmediateRollLeftIt()
        {
            var engine = liveEngine(pretender(), manualNewlines: false);
            var play = playUpToTheHeldO(engine, 186000);

            play.Press('a', 186400);

            Assert.Multiple(() =>
            {
                Assert.That((play.Chars.Last().LineIndex, play.Chars.Last().CellIndex), Is.EqualTo((1, 0)));
                Assert.That(engine.ActiveHold?.LineIndex, Is.Zero, "the hold is still down");
            });

            play.RunTo(Math.Ceiling(who_end));

            Assert.That(play.Tails.Single().Type, Is.EqualTo(JudgementType.Great));
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 1)));
        }

        /// <summary>
        /// The line-start snap waits for the hold too. Here the held letter is pressed before the next line's entry
        /// window opens (1500 ms before its cue), so the press could not roll, and the window opens while the hold
        /// is still down: the snap used to take the caret then, mid-hold.
        /// </summary>
        [Test]
        public void TheLineStartSnapWaitsForTheHold()
        {
            var lines = new[]
            {
                new LyricLine
                {
                    RawText = "who", StartTime = 1000, EndTime = 6000, SingEndTime = 5500,
                    Units = new[] { word("who", 1000, 5500, new WordHold(2, 3000, 5500)) },
                },
                new LyricLine { RawText = "are", StartTime = 6000, EndTime = 8000, SingEndTime = 7000, Units = new[] { word("are", 6000, 7000) } },
            };

            var engine = liveEngine(lines, manualNewlines: false);
            var play = new Play(engine, 1000);

            play.Press('w', 1000);
            play.Press('h', 2000);
            play.Press('o', 3000);

            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((0, 3)), "parked: the window opens at 4500");

            play.RunTo(5000);
            Assert.That(engine.ActiveLineIndex, Is.Zero, "the window is open, but the hold is down");

            play.RunTo(5500);

            Assert.Multiple(() =>
            {
                Assert.That(engine.ActiveHold, Is.Null);
                Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)));
            });
        }

        /// <summary>
        /// Manual Newlines (the shipped default) never rolled a finished caret, so a held last letter already kept
        /// the caret on its line, and it still does after the hold: the player's own newline moves it on.
        /// </summary>
        [Test]
        public void UnderManualNewlinesTheCaretWaitsForTheNewlineAsBefore()
        {
            var engine = liveEngine(pretender(), manualNewlines: true);
            var play = playUpToTheHeldO(engine, 186000);

            Assert.That(engine.CaretWaitsOnHold, Is.False, "the setting parks a finished caret anyway");

            play.RunTo(Math.Ceiling(who_end) + 100);

            Assert.Multiple(() =>
            {
                Assert.That(play.Tails.Single().Type, Is.EqualTo(JudgementType.Great));
                Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((0, 6)));
            });

            play.Press(' ', 186700);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)));
        }
    }
}
