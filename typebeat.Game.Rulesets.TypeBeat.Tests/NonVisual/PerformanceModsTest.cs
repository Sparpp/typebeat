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
            Assert.That(tw.Ranked, Is.False);
            var calculator = new TypeBeatScoreMultiplierCalculator(new ScoreMultiplierContext(new BeatmapDifficulty()));
            Assert.That(calculator.CalculateFor(new Mod[] { tw }), Is.EqualTo(1.04).Within(1e-9));
            Assert.That(calculator.CalculateFor(new Mod[] { tw, new TypeBeatModPerfectJudgements() }), Is.EqualTo(1.04).Within(1e-9));
            Assert.That(calculator.CalculateFor(new Mod[] { new TypeBeatModPerfectJudgements() }), Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void CompletedLineWaitsForEnterEvenAfterBothLinesExpire()
        {
            var e = engine();
            e.ProcessKey('a', 1000);
            e.ProcessKey('b', 1400);
            e.Update(3100);
            Assert.That(e.IsLineComplete, Is.True);
            Assert.That(e.ProcessKey(' ', 3200), Is.False);
            Assert.That(e.ProcessKey('c', 3300), Is.False);
            Assert.That(e.ActiveLineIndex, Is.Zero);
            Assert.That(e.ProcessEnter(3400), Is.True);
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
            Assert.That(e.ProcessEnter(1470), Is.True);
            Assert.That(e.IsFinished, Is.True);
            Assert.That(e.ModFailed, Is.True);
            Assert.That(e.Lines[1].Cells[1].State, Is.EqualTo(CellState.Missed));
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
        public void CanCatchUpAfterAudioEnds()
        {
            var e = engine();
            var hp = new TypeBeatHealthProcessor();
            using var feed = TypeBeatHealthFeed.Attach(e, () => hp);
            e.ProcessKey('a', 1000);
            e.ProcessKey('b', 1400);
            Assert.That(e.ProcessEnter(4000), Is.True);
            Assert.That(e.ProcessKey('c', 4100), Is.True);
            Assert.That(e.ProcessKey('d', 4200), Is.True);
            e.Update(4201);
            double left = hp.Health.Value;
            e.Update(20000);
            Assert.That(e.IsFinished && !e.ModFailed, Is.True);
            Assert.That(hp.Health.Value, Is.EqualTo(left));
        }

        [TestCase(0, 10000, 0.3375)]
        [TestCase(10000, 20000, 0.5625)]
        [TestCase(49000, 51000, 0.268875)]
        [TestCase(50000, 60000, 1.35)]
        public void LinearRampAndCap(double start, double end, double expected)
            => Assert.That(TypeBeatHealthFeed.TypewriterDrain(start, end, 0, null), Is.EqualTo(expected).Within(1e-10));

        [Test]
        public void SplitAcrossLyricsAndAudio()
        {
            double total = TypeBeatHealthFeed.TypewriterDrain(0, 14000, 2000, 12000);
            Assert.That(total, Is.EqualTo(0.7875).Within(1e-10));
            double split = 0;
            for (int t = 0; t < 14000; t += 37)
                split += TypeBeatHealthFeed.TypewriterDrain(t, System.Math.Min(14000, t + 37), 2000, 12000);
            Assert.That(split, Is.EqualTo(total).Within(1e-10));
            Assert.That(TypeBeatHealthFeed.TypewriterDrain(1000, 2000, 5000, 1000), Is.EqualTo(0.225).Within(1e-10));
        }

        [Test]
        public void OnlyFinalOutroDrainsAndRepeatTicksAreFree()
        {
            var e = engine(30000);
            var hp = new TypeBeatHealthProcessor();
            using var feed = TypeBeatHealthFeed.Attach(e, () => hp);
            e.Update(30000);
            Assert.That(hp.Health.Value, Is.EqualTo(1));
            e.Update(31800);
            e.Update(31800);
            e.Update(31700);
            e.Update(31800);
            Assert.That(hp.Health.Value, Is.EqualTo(1 - 0.023625).Within(1e-9));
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
        public void NoUndoAndImmediateSkipDamage()
        {
            var e = engine();
            Assert.That(e.ProcessKey(' ', 1000), Is.True);
            Assert.That(e.CaretIndex, Is.EqualTo(1));
            Assert.That(e.ProcessBackspace(), Is.False);
            Assert.That(e.ProcessEnter(1100), Is.True);
            Assert.That(e.Lines[0].Cells[0].State, Is.EqualTo(CellState.Wrong));
            Assert.That(e.Lines[0].Cells[1].State, Is.EqualTo(CellState.Missed));
            Assert.That(e.ActiveLineIndex, Is.EqualTo(1));
            Assert.That(e.ProcessBackspace(), Is.False);
        }

        [Test]
        public void EmptyHealthClosesEveryLineOnce()
        {
            var e = engine();
            var hp = new TypeBeatHealthProcessor();
            using var feed = TypeBeatHealthFeed.Attach(e, () => hp);
            int seals = 0, finishes = 0, failures = 0;
            e.LineSealed += _ => seals++;
            e.Finished += () => finishes++;
            e.ModFailure += () => failures++;
            e.ProcessKey('a', 1000);
            e.Update(4000);
            Assert.That(e.ModFailed, Is.False);
            e.Update(8500);
            e.Update(9000);
            Assert.That(hp.HasFailed, Is.True);
            Assert.That((seals, finishes, failures), Is.EqualTo((2, 1, 1)));
            Assert.That(e.IsFinished, Is.True);
            Assert.That(e.Lines[0].Cells[0].State, Is.EqualTo(CellState.Correct));
            Assert.That(e.Lines.SelectMany(l => l.Cells).Skip(1).All(c => c.State == CellState.Missed), Is.True);
        }

        [Test]
        public void EnterSpamCannotPassAtTheDeadline()
        {
            var e = engine();
            e.ProcessEnter(3998);
            e.ProcessEnter(3999);
            Assert.That(e.ModFailed && e.IsFinished, Is.True);
            Assert.That(e.Lines.SelectMany(l => l.Cells).All(c => c.State == CellState.Missed), Is.True);
        }

        [TestCase(1)]
        [TestCase(1.5)]
        public void AudioEndStartsSuddenDeathOnLastLine(double rate)
        {
            var e = engine();
            var hp = new TypeBeatHealthProcessor();
            using var feed = TypeBeatHealthFeed.Attach(e, () => hp);
            int failures = 0;
            e.ModFailure += () => failures++;
            e.ProcessEnter(1200);
            e.Update(4000, rate);
            double remaining = hp.Health.Value;
            Assert.That(e.ProcessKey('c', 4000), Is.True);
            e.Update(5000, rate);
            Assert.That(hp.Health.Value, Is.EqualTo(remaining - 0.225).Within(1e-9));
            e.Update(9000, rate);
            e.Update(10000, rate);
            Assert.That(failures, Is.EqualTo(1));
        }

        [Test]
        public void FinishingEarlyDoesNotWaitForAudio()
        {
            var e = engine(30000);
            e.ProcessKey('a', 1100);
            e.ProcessKey('b', 1200);
            e.ProcessEnter(1300);
            e.ProcessKey('c', 1400);
            e.ProcessKey('d', 1500);
            e.Update(1501);
            Assert.That(e.IsFinished, Is.True);
            e.Update(32000);
            Assert.That(e.ModFailed, Is.False);
        }
    }
}
