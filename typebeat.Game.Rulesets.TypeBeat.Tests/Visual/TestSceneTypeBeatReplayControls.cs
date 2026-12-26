// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.PlayerSettings;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>What a watcher sees after stepping and seeking about in a stored replay.</summary>
    [HeadlessTest]
    public partial class TestSceneTypeBeatReplayControls : PlayerTestScene
    {
        protected override bool HasCustomSteps => true;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        private LyricLine[] map = null!;
        private ReplayPlayer watcher = null!;

        private DrawableTypeBeatRuleset watched => watcher.ChildrenOfType<DrawableTypeBeatRuleset>().Single();

        private int typed => watched.Engine.Lines.Sum(l => l.Cells.Count(c => c.State == CellState.Correct));

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = map.Select((l, i) => (Rulesets.Objects.HitObject)new TypeBeatHitObject { StartTime = l.StartTime, LineIndex = i, Line = l, Granularity = TimingGranularity.Word }).ToList(),
            };
            beatmap.BeatmapInfo.Ruleset = ruleset;
            return beatmap;
        }

        /// <summary>
        /// A Conductor replay stores its keys on the wall clock, here seconds away from where they play in the song. One step is
        /// still one key.
        /// </summary>
        [Test]
        public void TestConductorReplayStepsKeyByKey()
        {
            AddStep("map", () => map = new[] { line("abc", 0, 12000, 2000, 8000), line("def", 12000, 30000, 20000, 26000) });
            watch(() => replay(wallClock: true, (2200, 'a'), (3100, 'b'), (18100, 'c'), (31000, 'd'), (32500, 'e'), (34000, 'f')), new TypeBeatModPuppeteer());
            seekTo(0);

            for (int i = 1; i <= 6; i++)
                stepTo(1, i);

            for (int i = 5; i >= 1; i--)
                stepTo(-1, i);

            void stepTo(int direction, int count)
            {
                AddStep(direction > 0 ? "step forward" : "step back", () => watcher.StepFrame(direction));
                AddUntilStep($"{count} typed", () => typed, () => Is.EqualTo(count));
            }
        }

        /// <summary>A replay also holds the keys themselves going down and up. They change nothing in the play, so a step passes them.</summary>
        [Test]
        public void TestStepsPassTheFramesOfTheKeys()
        {
            const char down = TypeBeatReplayFrame.KEY_DOWN;
            const char up = TypeBeatReplayFrame.KEY_UP;

            AddStep("map", () => map = new[] { line("abc", 0, 12000, 2000, 8000) });
            watch(() => replay(false, (2200, down), (2201, 'a'), (2300, up), (3100, down), (3101, 'b'), (3200, up), (4000, down), (4001, 'c'), (4100, up)));
            seekTo(0);

            foreach ((int direction, int typedThen) in new[] { (1, 1), (1, 2), (1, 3), (-1, 2), (-1, 1) })
            {
                AddStep(direction > 0 ? "step forward" : "step back", () => watcher.StepFrame(direction));
                AddUntilStep($"{typedThen} typed", () => typed, () => Is.EqualTo(typedThen));
            }
        }

        /// <summary>
        /// A failed run shows as failed once its keys are used up. The Conductor's stored stamps lie past the end of this
        /// map, while its keys play within the first line.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestFailedRunShowsAsFailed(bool conductor)
        {
            AddStep("map", () => map = Enumerable.Range(0, 5).Select(i => line(new string('a', 20), i * 8000, (i + 1) * 8000, i * 8000 + 2000, i * 8000 + 6000)).ToArray());
            watch(() => replay(conductor, Enumerable.Range(0, 20).Select(i => ((conductor ? 60000 : 2000) + i * 150.0, 'z')).ToArray()),
                conductor ? new Mod[] { new TypeBeatModPuppeteer() } : Array.Empty<Mod>());

            seekTo(3000);
            AddAssert("not failed while keys are left", () => watcher.GameplayState.HealthProcessor.HasFailed, () => Is.False);
            seekTo(26000);
            AddAssert("out of health", () => watcher.GameplayState.HealthProcessor.Health.Value, () => Is.Zero);
            AddAssert("failed", () => watcher.GameplayState.HealthProcessor.HasFailed);
            AddAssert("rank is F", () => watcher.GameplayState.Score.ScoreInfo.Rank, () => Is.EqualTo(ScoreRank.F));
        }

        /// <summary>
        /// After a seek back that lands behind them, judged holds look as they did when they were watched: a full one, one
        /// let go early (its last tick missed) and one never pressed. Also on a row built again for the seek.
        /// </summary>
        [Test]
        public void TestJudgedHoldsKeepTheirLookAfterSeekingBack()
        {
            string watchedLook = null!;

            AddStep("map", () => map = Enumerable.Range(0, 12).Select(i => i > 0
                ? line("next", i * 8000, (i + 1) * 8000, i * 8000 + 1000, i * 8000 + 3000)
                : new LyricLine
                {
                    RawText = "ho ha hi", StartTime = 0, EndTime = 8000, SingEndTime = 7000,
                    Units = new[] { held("ho", 1000, 2500), held("ha", 3000, 4500), held("hi", 5000, 6500) },
                }).ToArray());
            watch(() => replay(false, (1000, 'h'), (1500, 'o'), (2500, TypeBeatReplayFrame.RELEASE), (2800, ' '),
                (3000, 'h'), (3500, 'a'), (4100, TypeBeatReplayFrame.RELEASE), (4800, ' '), (5000, 'h')));

            seekTo(4500);
            AddStep("remember the first line", () => watchedLook = look());
            AddAssert("its first two holds are judged", () => stage.DisplayAt(0)!.HoldBarAt(1)!.Fill == 1 && stage.DisplayAt(0)!.HoldBarAt(4)!.Fill is > 0.5f and < 0.7f);
            seekTo(7000);
            seekTo(4700);
            AddAssert("same after stepping back on the line", look, () => Is.EqualTo(watchedLook));

            seekTo(10000);
            AddStep("remember it from the next line", () => watchedLook = look());
            seekTo(12000);
            seekTo(10000);
            AddAssert("same after stepping back on the next line", look, () => Is.EqualTo(watchedLook));

            seekTo(90000);
            AddUntilStep("its row is gone", () => stage.ChildrenOfType<LyricLineDisplay>().All(d => d.Line != watched.Engine.Lines[0]));
            seekTo(10000);
            AddAssert("same on a new row", look, () => Is.EqualTo(watchedLook));

            seekTo(1200);
            AddAssert("empty before the holds", () => new[] { 1, 4, 7 }.All(c => stage.DisplayAt(0)!.HoldBarAt(c)!.Fill == 0));

            // Every box of every bar: its width to a twentieth (the drawn fill can be a frame past the release) and its colour.
            string look() => string.Join('\n', new[] { 1, 4, 7 }.SelectMany(c => stage.DisplayAt(0)!.HoldBarAt(c)!.ChildrenOfType<Box>())
                                                                .Select(b => $"{Math.Round(b.Width * 20)} {b.Colour}"));

            static TimedUnit held(string word, double start, double end) => new TimedUnit
            {
                Text = word, StartTime = start, EndTime = end, Source = TimingSource.Explicit,
                Objects = new WordObjects { Holds = new[] { new WordHold(1, start + 500, end) { Ticks = new[] { start + 750, start + 1250 } } } },
            };
        }

        /// <summary>However a watcher moves about in a Conductor replay, it goes on at the speed the run had there.</summary>
        [Test]
        public void TestConductorReplayGoesOnAfterSeeking()
        {
            watchConductorGap();

            AddStep("seek ahead", () => watcher.Seek(40000));
            AddUntilStep("there", () => watched.FrameStableClock.CurrentTime, () => Is.GreaterThanOrEqualTo(40000));
            assertSpeed(1);

            AddStep("seek back", () => watcher.Seek(15000));
            AddUntilStep("there", () => watched.FrameStableClock.CurrentTime, () => Is.LessThan(17000));
            assertSpeed(1);
        }

        [Test]
        public void TestConductorReplayGoesOnAfterAPause()
        {
            watchConductorIntro();
            assertSpeed(1);

            AddStep("pause", () => watcher.ChildrenOfType<GameplayClockContainer>().First().Stop());
            waitInRealTime(3000);
            AddStep("resume", () => watcher.ChildrenOfType<GameplayClockContainer>().First().Start());
            assertSpeed(1);
        }

        [Test]
        public void TestConductorReplayPlaysAtTheSpeedSet()
        {
            watchConductorIntro();

            foreach (double speed in new[] { 0.5, 2, 1 })
            {
                AddStep($"set {speed}x", () => ((MasterGameplayClockContainer)watcher.ChildrenOfType<GameplayClockContainer>().First()).UserPlaybackRate.Value = speed);
                assertSpeed(speed);
            }
        }

        /// <summary>A Conductor replay between two lines, playing in real time as the mod measures it, not in the scene's.</summary>
        private void watchConductorGap()
        {
            AddStep("map", () => map = new[] { line("abc", 0, 8000, 2000, 5000), line("def", 8000, 90000, 80000, 83000) });
            AddStep("real time", () => realTime = new FramedClock(new StopwatchClock(true)));
            watch(() => replay(wallClock: true, (2200, 'a'), (3100, 'b'), (4000, 'c'), (81000, 'd'), (81500, 'e'), (82000, 'f')), new TypeBeatModPuppeteer());
            seekTo(9000);
            AddStep("play", () => watcher.ChildrenOfType<GameplayClockContainer>().First().Start());
        }

        /// <summary>The same before the first line, where a seek has never been an effort.</summary>
        private void watchConductorIntro()
        {
            AddStep("map", () => map = new[] { line("abc", 60000, 80000, 62000, 65000) });
            AddStep("real time", () => realTime = new FramedClock(new StopwatchClock(true)));
            watch(() => replay(wallClock: true, (62200, 'a'), (63100, 'b'), (64000, 'c')), new TypeBeatModPuppeteer());
            seekTo(9000);
            AddStep("play", () => watcher.ChildrenOfType<GameplayClockContainer>().First().Start());
        }

        /// <summary>How fast the song goes over a second and a half, to a quarter of <paramref name="speed"/>.</summary>
        private void assertSpeed(double speed)
        {
            double song = 0;

            AddStep("measure", () => song = watched.FrameStableClock.CurrentTime);
            var wall = waitInRealTime(1500);
            AddAssert($"song plays at {speed}x", () => (watched.FrameStableClock.CurrentTime - song) / wall.ElapsedMilliseconds, () => Is.EqualTo(speed).Within(speed / 4));
        }

        private Stopwatch waitInRealTime(int ms)
        {
            var wall = new Stopwatch();

            AddStep("start waiting", () => wall.Restart());
            AddUntilStep($"wait {ms} ms", () => wall.ElapsedMilliseconds, () => Is.GreaterThan(ms));
            return wall;
        }

        /// <summary>Set by a test whose map has to play in real time.</summary>
        private FramedClock? realTime;

        [SetUp]
        public void SetUp() => realTime = null;

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
            => new ClockBackedTestWorkingBeatmap(beatmap, storyboard, realTime ?? (IFrameBasedClock)Clock, Audio);

        protected override void Update()
        {
            realTime?.ProcessFrame();
            base.Update();
        }

        [Test]
        public void TestCollapsingThePlaybackGroupIsRemembered()
        {
            AddStep("map", () => map = new[] { line("abc", 0, 12000, 2000, 8000) });
            AddStep("expanded", () => LocalConfig.SetValue(OsuSetting.ReplayPlaybackControlsExpanded, true));
            watch(() => replay(false, (2200, 'a')));

            AddStep("after a while", () =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            });
            AddStep("collapse it", () => playback.Expanded.Toggle());
            AddAssert("remembered", () => LocalConfig.Get<bool>(OsuSetting.ReplayPlaybackControlsExpanded), () => Is.False);
            AddStep("leave", () => watcher.Exit());
            AddUntilStep("left", () => Stack.CurrentScreen != watcher);

            watch(() => replay(false, (2200, 'a')));
            AddAssert("still collapsed in the next replay", () => playback.Expanded.Value, () => Is.False);
            AddStep("back to the default", () => LocalConfig.GetBindable<bool>(OsuSetting.ReplayPlaybackControlsExpanded).SetDefault());
        }

        private PlaybackSettings playback => watcher.ChildrenOfType<PlaybackSettings>().Single();

        private LyricStage stage => watched.ChildrenOfType<LyricStage>().Single();

        private static LyricLine line(string text, double start, double end, double sungFrom, double sungTo) => new LyricLine
        {
            RawText = text, StartTime = start, EndTime = end, SingEndTime = sungTo,
            Units = new[] { new TimedUnit { Text = text, StartTime = sungFrom, EndTime = sungTo } },
        };

        private static Replay replay(bool wallClock, params (double time, char character)[] keys)
        {
            var config = TypeBeatReplayFrame.CreateConfigFrame(wallClock ? -2000 : 0, true, true, true, true, true, true, flexibleLines: true, boundedRush: true, firstCharTiming: true, wallClockFrames: wallClock);
            var result = new Replay();
            result.Frames.Add(config);
            result.Frames.AddRange(keys.Select(k => new TypeBeatReplayFrame(k.time, k.character)));
            return result;
        }

        private void watch(Func<Replay> replay, params Mod[] mods)
        {
            AddStep("watch", () =>
            {
                var ruleset = CreatePlayerRuleset();
                Ruleset.Value = ruleset.RulesetInfo;
                Beatmap.Value = CreateWorkingBeatmap(CreateBeatmap(ruleset.RulesetInfo));
                SelectedMods.Value = mods;
                LoadScreen(watcher = new ReplayPlayer(new Score { Replay = replay(), ScoreInfo = new ScoreInfo { Mods = mods } }, new PlayerConfiguration { ShowResults = false }));
            });
            AddUntilStep("watching", () => watcher.IsLoaded && watcher.IsCurrentScreen() && watcher.Alpha == 1);
            AddStep("hold the clock", () => watcher.ChildrenOfType<GameplayClockContainer>().First().Stop());
        }

        private void seekTo(double time)
        {
            AddStep($"seek to {time}", () => watcher.Seek(time));
            // A Conductor replay takes on its speed at the new time, and Windows' audio offset follows the speed.
            AddUntilStep("there", () => Math.Abs(watched.FrameStableClock.CurrentTime - time) < FramedBeatmapClock.WINDOWS_BASE_AUDIO_OFFSET);
        }
    }
}
