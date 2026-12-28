using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class PerformanceModsTest
    {
        private static LyricLine line(string text, double start) => new LyricLine
        {
            RawText = text, StartTime = start, EndTime = start + 800, SingEndTime = start + 800,
            Units = new[] { new TimedUnit { Text = text, StartTime = start, EndTime = start + 800 } }
        };

        private static TypingEngine engine(double secondStart = 2000)
        {
            var e = new TypingEngine(new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", FolderPath = "", AudioFileName = "a.mp3" },
                Lines = new[] { line("ab", 1000), line("cd", secondStart) },
                Granularity = TimingGranularity.Word,
            }) { AudioEndTime = secondStart + 2000, SpaceSkipsWord = true, NewlineOnTypedLetter = true };
            new TypeBeatModTypewriter().ApplyToEngine(e);
            e.Update(1000);
            return e;
        }

        [Test]
        public void RegistrationAndMultiplier()
        {
            var all = new TypeBeatRuleset().AllMods;
            Assert.That(all.Single(m => m.Acronym == "TW"), Is.TypeOf<TypeBeatModTypewriter>());
            Assert.That(all.Any(m => m.Acronym == "KR"), Is.False);
            var tw = new TypeBeatModTypewriter();
            var calculator = new TypeBeatScoreMultiplierCalculator(new ScoreMultiplierContext(new BeatmapDifficulty()));
            Assert.That(calculator.CalculateFor(new Mod[] { tw }), Is.EqualTo(1.04).Within(1e-9));
        }

        [Test]
        public void CompletedLineWaitsForEnterEvenAfterBothLinesExpire()
        {
            var e = engine();
            e.ProcessKey('a', 1000);
            e.ProcessKey('b', 1400);
            e.Update(8100);
            Assert.That(e.IsLineComplete, Is.True);
            Assert.That(e.ProcessKey(' ', 8200), Is.False);
            Assert.That(e.ProcessKey('c', 8300), Is.False);
            Assert.That(e.ActiveLineIndex, Is.Zero);
            Assert.That(e.ProcessEnter(8400), Is.True);
            Assert.That(e.ActiveLineIndex, Is.EqualTo(1));
            Assert.That(e.CaretIndex, Is.Zero);
        }

        [Test]
        public void EnterImmediatelyOpensDistantLine()
        {
            var e = engine(30000);
            e.BoundedRush = true;
            e.ProcessKey('a', 1000);
            e.ProcessKey('b', 1400);
            Assert.That(e.ProcessEnter(1450), Is.True);
            Assert.That(e.ActiveLineIndex, Is.EqualTo(1));
            Assert.That(e.AwaitingEntry, Is.False);
            Assert.That(e.ProcessKey('c', 1460), Is.True);
            Assert.That(e.CaretIndex, Is.EqualTo(1));
            Assert.That(e.ProcessEnter(1470), Is.False);
        }

        [Test]
        public void MainAndKeypadEnterWorkButRepeatAndSpaceDoNot()
        {
            var e = engine();
            e.ProcessKey('a', 1000);
            e.ProcessKey('b', 1400);
            var play = TypeBeatKeyPlay.Of(e, false);
            var state = TypeBeatKeyLine.Of(e, 1500, false);
            TypeBeatKeyOutcome route(Key key, bool repeat = false)
                => TypeBeatKeyGate.Decide(play, state, new TypeBeatKeyPress(key, repeat, false, false, false, false,
                    key == Key.Space ? null : TypeBeatAction.SkipLine));
            Assert.That(route(Key.Enter), Is.EqualTo(TypeBeatKeyOutcome.NewLine));
            Assert.That(route(Key.KeypadEnter), Is.EqualTo(TypeBeatKeyOutcome.NewLine));
            Assert.That(route(Key.Enter, true), Is.EqualTo(TypeBeatKeyOutcome.Swallow));
            Assert.That(route(Key.Space), Is.EqualTo(TypeBeatKeyOutcome.Swallow));
        }

        [Test]
        public void WaitingForEnterStillHasFirstDeadline()
        {
            var e = engine();
            e.ProcessKey('a', 1000);
            e.ProcessKey('b', 1400);
            Assert.That(e.ProcessEnter(9000), Is.False);
            Assert.That(e.ModFailed, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReplayUsesRecordedLineMode(bool manual)
        {
            var e = engine();
            ReplayEngineFeed.Apply(e, TypeBeatReplayFrame.CreateConfigFrame(1000, true, flexibleLines: true, manualNewlines: manual));
            ReplayEngineFeed.Apply(e, new TypeBeatReplayFrame(1100, 'a'));
            ReplayEngineFeed.Apply(e, new TypeBeatReplayFrame(1400, 'b'));
            Assert.That(e.ActiveLineIndex, Is.EqualTo(manual ? 0 : 1));
            if (manual)
                ReplayEngineFeed.Apply(e, new TypeBeatReplayFrame(1500, TypeBeatReplayFrame.ENTER));
            Assert.That(e.ActiveLineIndex, Is.EqualTo(1));
        }

        [Test]
        public void NoUndoOrSkip()
        {
            var e = engine();
            Assert.That(e.ProcessKey(' ', 1000), Is.True);
            Assert.That(e.CaretIndex, Is.EqualTo(1));
            Assert.That(e.ProcessBackspace(), Is.False);
            Assert.That(e.ProcessEnter(1100), Is.False);
            Assert.That(e.Lines[0].Cells[0].State, Is.EqualTo(CellState.Wrong));
        }

        [Test]
        public void CutoffUsesRealSecondsAndChecksKeyTimestamps()
        {
            var e = engine();
            e.Update(13999, 2);
            Assert.That(e.ModFailed, Is.False);
            Assert.That(e.ProcessKey('a', 14000), Is.False);
            Assert.That(e.ModFailed, Is.True);
        }

        [Test]
        public void BehindOnFirstLineFailsOnceAtFiveSeconds()
        {
            var e = engine();
            int failures = 0;
            e.ModFailure += () => failures++;
            e.Update(8999);
            Assert.That(e.ActiveLineIndex, Is.Zero);
            Assert.That(e.ModFailed, Is.False);
            e.Update(9000);
            e.Update(9500);
            Assert.That(failures, Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LastLineBonus(bool finish)
        {
            var e = engine();
            e.Update(8100);
            e.ProcessKey('a', 8200);
            e.ProcessKey('b', 8300);
            Assert.That(e.ProcessEnter(8500), Is.True);
            e.Update(13999);
            Assert.That(e.ActiveLineIndex, Is.EqualTo(1));
            Assert.That(e.ModFailed, Is.False);
            if (finish)
            {
                e.ProcessKey('c', 13999);
                e.ProcessKey('d', 13999);
            }
            e.Update(14000);
            Assert.That(e.ModFailed, Is.EqualTo(!finish));
            Assert.That(e.IsFinished, Is.EqualTo(finish));
        }
    }
}
