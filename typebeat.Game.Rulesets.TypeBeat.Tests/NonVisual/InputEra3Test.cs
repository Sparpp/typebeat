// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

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
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The rules of <see cref="TypingEngine.InputEra3"/>, each beside what a replay stored before the era still does. An
    /// engine is put on an era by the headers a replay opens with, as playback does it: the third header or none.
    /// </summary>
    [TestFixture]
    public class InputEra3Test
    {
        #region Fixtures

        private static TimedUnit unit(string text, double start, double end, params WordHold[] holds) => new TimedUnit
        {
            Text = text,
            StartTime = start,
            EndTime = end,
            Source = TimingSource.Explicit,
            Objects = new WordObjects { Holds = holds },
        };

        private static LyricLine line(double start, double end, TimedUnit unit)
            => new LyricLine { RawText = unit.Text, StartTime = start, EndTime = end, SingEndTime = unit.EndTime, Units = new[] { unit } };

        private static TypeBeatBeatmap beatmapOf(params LyricLine[] lines)
        {
            var beatmap = new TypeBeatBeatmap();

            for (int i = 0; i < lines.Length; i++)
                beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = lines[i].StartTime, LineIndex = i, Line = lines[i], Granularity = TimingGranularity.Word });

            foreach (var hitObject in beatmap.HitObjects)
                hitObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty(), CancellationToken.None);

            return beatmap;
        }

        /// <summary>The engine a stored replay is played on, after the headers of a play with Manual Newlines off.</summary>
        private static TypingEngine engineFor(TypeBeatBeatmap map, bool era, params Mod[] mods)
        {
            var engine = TypeBeatReplayScorer.CreateEngine(map, map.HitObjects.OfType<TypeBeatHitObject>().ToList(), mods, RateWindowRule.ScaledByRate);

            ReplayEngineFeed.Apply(engine, TypeBeatReplayFrame.CreateConfigFrame(0, allowWrongInput: true, syllableTiming: true, wrongInputOnWordGaps: true, strictSpaces: true, flexibleLines: true,
                charTimedStretch: true, boundedRush: true, firstCharTiming: true, wallClockFrames: false, backDatedSealBreak: true, losslessSkipReclaim: true, foldsDisplacedClaim: true, firstLineLeadIn: true));
            ReplayEngineFeed.Apply(engine, TypeBeatReplayFrame.CreateExtendedConfigFrame(0, rushCapCostsAccuracy: true, inputEra2: true, authoredSyllablesOnly: true, alignSubdivisionTargets: true,
                earlyFinish: true, keyTimeJudgement: true, bestRetypeJudgement: true, stacksDisplacedClaims: true, holdLeadIn: true));

            if (era)
                ReplayEngineFeed.Apply(engine, TypeBeatReplayFrame.CreateThirdConfigFrame(0, inputEra3: true));

            Assert.That(engine.InputEra3, Is.EqualTo(era));
            return engine;
        }

        private static void press(TypingEngine engine, char key, double time)
        {
            engine.Update(time);
            Assert.That(engine.ProcessKey(key, time), Is.True, $"'{key}' @ {time}");
        }

        #endregion

        #region Letting a held letter go early

        private static Mod speed(string mod, double rate) => mod switch
        {
            "DT" => new TypeBeatModDoubleTime { SpeedChange = { Value = rate } },
            "NC" => new TypeBeatModNightcore { SpeedChange = { Value = rate } },
            "HT" => new TypeBeatModHalfTime { SpeedChange = { Value = rate } },
            _ => new TypeBeatModDaycore { SpeedChange = { Value = rate } },
        };

        /// <summary>
        /// "say" with its 'y' held over [1500, 1900], let go so many milliseconds of real time before the end. 80 of them
        /// are Great at every speed. Before the era they were milliseconds of the song: 40 real ones at 2.00x, 160 at 0.50x.
        /// </summary>
        [TestCase("DT", 2, 78, JudgementType.Meh)]
        [TestCase("NC", 1.5, 78, JudgementType.Meh)]
        [TestCase("HT", 0.5, 78, JudgementType.Great)]
        [TestCase("HT", 0.5, 82, JudgementType.Great)]
        [TestCase("DC", 0.5, 158, JudgementType.Great)]
        public void AHeldLetterMayBeLetGoEightyMillisecondsEarlyInRealTime(string mod, double rate, double early, JudgementType before)
        {
            Assert.Multiple(() =>
            {
                Assert.That(tail(era: true), Is.EqualTo(early <= 80 ? JudgementType.Great : JudgementType.Ok));
                Assert.That(tail(era: false), Is.EqualTo(before), "a replay from before the era");
            });

            JudgementType tail(bool era) => letGo(era, 1900 - early * rate, speed(mod, rate)).tail;
        }

        [TestCase(1821, JudgementType.Great)]
        [TestCase(1819, JudgementType.Ok)]
        public void AtNormalSpeedNothingChanges(double release, JudgementType expected)
        {
            Assert.That(letGo(true, release).tail, Is.EqualTo(expected));
            Assert.That(letGo(false, release).tail, Is.EqualTo(expected));
        }

        /// <summary>At 2.00x the hold's second tick is inside the slack: let go in time, the hold was held through it.</summary>
        [Test]
        public void ATickInsideTheSlackCountsAsHeld()
        {
            Assert.That(letGo(true, 1745, speed("DT", 2)).ticks, Is.EqualTo(new[] { true, true }));
            Assert.That(letGo(false, 1745, speed("DT", 2)).ticks, Is.EqualTo(new[] { true, false }), "a replay from before the era");
            Assert.That(letGo(true, 1700, speed("DT", 2)).ticks, Is.EqualTo(new[] { true, false }), "let go before the slack, it was not");
        }

        private static (JudgementType tail, bool[] ticks) letGo(bool era, double release, params Mod[] mods)
        {
            var hold = new WordHold(2, 1500, 1900) { Ticks = new[] { 1600.0, 1800.0 } };
            var engine = engineFor(beatmapOf(line(1000, 60000, unit("say", 1000, 2000, hold))), era, mods);
            var tails = new List<JudgementType>();
            var ticks = new List<bool>();
            engine.HoldTailJudged += t => tails.Add(t.Type);
            engine.HoldTickJudged += t => ticks.Add(t.Hit);

            press(engine, 's', 1000);
            press(engine, 'a', 1200);
            press(engine, 'y', 1500);
            engine.Update(release);
            Assert.That(engine.ProcessRelease(release), Is.True);
            engine.Update(2500);

            return (tails.Single(), ticks.ToArray());
        }

        #endregion

        #region Back into a finished line

        /// <summary>"ab" over [1000, 7000], and "cd", which may be typed from 5500 on.</summary>
        private static TypingEngine backInTheFinishedLine(bool era)
        {
            var engine = engineFor(beatmapOf(line(1000, 7000, unit("ab", 1000, 2000)), line(7000, 60000, unit("cd", 8000, 9000))), era);

            press(engine, 'a', 1000);
            press(engine, 'b', 1500);
            engine.Update(5600);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)), "the song took the caret on");

            Assert.That(engine.ProcessBackspace(), Is.True);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((0, 2)), "and the backspace took it back up");
            Assert.That(engine.CaretStaysOnFinishedLine, Is.EqualTo(era));
            return engine;
        }

        [Test]
        public void ABackspaceIntoAFinishedLineStaysThereUntilTheLineCloses()
        {
            var engine = backInTheFinishedLine(era: true);

            engine.Update(6999);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((0, 2)));

            engine.Update(7000);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)));
            Assert.That(engine.CaretStaysOnFinishedLine, Is.False);
        }

        [Test]
        public void BeforeTheEraTheNextFrameTookTheCaretOnAgain()
        {
            var engine = backInTheFinishedLine(era: false);

            engine.Update(5601);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)));
        }

        /// <summary>Typing on leaves the line, by the next letter or by the space or Enter of a newline.</summary>
        [TestCase('c', 1)]
        [TestCase(' ', 0)]
        [TestCase('\n', 0)]
        public void ThePlayerTypesOn(char key, int caret)
        {
            var engine = backInTheFinishedLine(era: true);
            engine.Update(5700);

            Assert.That(key == '\n' ? engine.ProcessEnter(5700) : engine.ProcessKey(key, 5700), Is.True);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, caret)));
            Assert.That(engine.Lines[1].Cells[0].State, Is.EqualTo(caret == 1 ? CellState.Correct : CellState.Untyped));
            Assert.That(engine.CaretStaysOnFinishedLine, Is.False);

            engine.Update(5800);
            Assert.That(engine.ActiveLineIndex, Is.EqualTo(1));
        }

        /// <summary>What they came back for: the last letter erased and typed again, after which the line is left as any other.</summary>
        [Test]
        public void ALetterCorrectedThereEndsTheStay()
        {
            var engine = backInTheFinishedLine(era: true);
            engine.Update(5700);

            Assert.That(engine.ProcessBackspace(), Is.True);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((0, 1)));
            engine.Update(5800);
            Assert.That(engine.ActiveLineIndex, Is.Zero, "an unfinished line keeps its caret");

            press(engine, 'b', 5900);
            engine.Update(5901);
            Assert.That((engine.ActiveLineIndex, engine.CaretIndex), Is.EqualTo((1, 0)));
        }

        #endregion

        #region A hold that opens its syllable late

        /// <summary>"lonely" with its second syllable from 1800 on and that one's 'l' held, if at all, from <paramref name="heldFrom"/>.</summary>
        private static LyricLine lonely(double? heldFrom) => line(1000, 60000, new TimedUnit
        {
            Text = "lonely",
            StartTime = 1000,
            EndTime = 3000,
            Source = TimingSource.Explicit,
            SyllableBoundaries = new[] { 1800.0 },
            SyllableSplits = new[] { 4 },
            Objects = heldFrom is double start ? new WordObjects { Holds = new[] { new WordHold(4, start, 2600) } } : WordObjects.None,
        });

        /// <summary>The letter is shown due where its hold starts, 300 ms after its syllable.</summary>
        [TestCase(2100, 0, 300)]
        [TestCase(2050, -50, 250)]
        [TestCase(1800, -300, 0)]
        public void AHeldFirstLetterIsJudgedAtItsHoldsStart(double time, double delta, double before)
        {
            Assert.That(judged(true), Is.EqualTo(delta));
            Assert.That(judged(false), Is.EqualTo(before), "a replay from before the era");

            double? judged(bool era)
            {
                var engine = engineFor(beatmapOf(lonely(2100)), era);
                Assert.That(engine.Lines[0].Cells[4].TargetTime, Is.EqualTo(2100));
                return deltaOfTheHeldLetter(engine, time);
            }
        }

        /// <summary>A hold that starts with its syllable or before it, and a letter that is not held, stay on the syllable's start.</summary>
        [TestCase(1800)]
        [TestCase(1750)]
        [TestCase(null)]
        public void OnlyAHoldThatStartsLaterMovesTheMoment(double? heldFrom)
            => Assert.That(deltaOfTheHeldLetter(engineFor(beatmapOf(lonely(heldFrom)), era: true), 1840), Is.EqualTo(40));

        private static double? deltaOfTheHeldLetter(TypingEngine engine, double time)
        {
            for (int i = 0; i < 4; i++)
                press(engine, "lone"[i], 1000 + 200 * i);

            press(engine, 'l', time);
            return engine.Lines[0].Cells[4].JudgedDelta;
        }

        [Test]
        public void AutoplayHitsItsHoldsStart()
        {
            var map = beatmapOf(lonely(2100));
            var frames = new TypeBeatModAutoplay().CreateReplayData(map, Array.Empty<Mod>()).Replay.Frames.Cast<TypeBeatReplayFrame>().ToList();

            Assert.That(frames.Where(f => f.IsConfigThird).Select(f => f.InputEra3), Is.Not.Empty.And.All.True);
            Assert.That(frames.Last(f => f.Character == 'l').Time, Is.EqualTo(2100));

            var engine = TypeBeatReplayScorer.CreateEngine(map, map.HitObjects.OfType<TypeBeatHitObject>().ToList(), Array.Empty<Mod>(), RateWindowRule.ScaledByRate);
            engine.SyllableTiming = engine.CharTimedStretch = engine.FirstCharTiming = true;

            foreach (var frame in frames)
                ReplayEngineFeed.Apply(engine, frame);

            Assert.That(engine.InputEra3, Is.True);
            Assert.That(engine.Lines[0].Cells.Select(c => c.JudgedDelta), Is.All.EqualTo(0).Within(1.0));
        }

        #endregion
    }
}
