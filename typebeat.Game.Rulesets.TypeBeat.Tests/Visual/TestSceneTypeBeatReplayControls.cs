// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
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
            AddUntilStep("there", () => Math.Abs(watched.FrameStableClock.CurrentTime - time) < 1);
        }
    }
}
