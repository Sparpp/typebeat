// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Rulesets.Judgements;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class TypeBeatScoreProcessorTest
    {
        [TestCase(-50, true)]
        [TestCase(50, true)]
        [TestCase(0, true)]
        [TestCase(50.001, false)]
        [TestCase(-50.001, false)]
        public void PerfectJudgementsWindow(double delta, bool perfect)
        {
            var (processor, cells) = setup("a");
            processor.Mods.Value = new[] { new TypeBeatModPerfectJudgements() };
            var cell = cells[0];
            processor.ApplyResult(new JudgementResult(cell, cell.CreateJudgement()) { Type = HitResult.Great, JudgedTimeOffset = delta });

            Assert.That(processor.Statistics[perfect ? HitResult.Perfect : HitResult.Great], Is.EqualTo(1));
            Assert.That(processor.Accuracy.Value, Is.EqualTo(perfect ? 1.01 : 1));
            Assert.That(processor.TotalScoreWithoutMods.Value, Is.EqualTo(perfect ? 1_010_000 : 1_000_000));
            Assert.That(processor.TotalScore.Value, Is.EqualTo(perfect ? 1_010_000 : 1_000_000));
            Assert.That(processor.Rank.Value, Is.EqualTo(perfect ? ScoreRank.EX : ScoreRank.SSS));
        }

        [Test]
        public void PerfectJudgementsMixedGradesAndRounding()
        {
            var (processor, cells) = setup("ab");
            processor.Mods.Value = new[] { new TypeBeatModPerfectJudgements() };
            processor.ApplyResult(new JudgementResult(cells[0], cells[0].CreateJudgement()) { Type = HitResult.Great, JudgedTimeOffset = 0 });
            processor.ApplyResult(new JudgementResult(cells[1], cells[1].CreateJudgement()) { Type = HitResult.Great, JudgedTimeOffset = 51 });

            Assert.That(processor.Accuracy.Value, Is.EqualTo(1.005).Within(1e-9));
            Assert.That(processor.TotalScoreWithoutMods.Value, Is.EqualTo(1_005_000));
            Assert.That(processor.Rank.Value, Is.EqualTo(ScoreRank.SSS));
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(1.01, processor.Statistics, true), Is.EqualTo(ScoreRank.SSS));
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(1.01, new Dictionary<HitResult, int>(), true), Is.Not.EqualTo(ScoreRank.EX));
        }

        [Test]
        public void PerfectJudgementsOneGreatPreventsX()
        {
            var results = new Dictionary<HitResult, int> { [HitResult.Perfect] = 4999, [HitResult.Great] = 1 };
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(1.009998, results, true), Is.EqualTo(ScoreRank.SSS));
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(1.01, results, true), Is.EqualTo(ScoreRank.SSS));
            Assert.That(ScoreRank.EX.GetLocalisableDescription().ToString(), Is.EqualTo("X"));
            Assert.That(global::typebeat.Game.Online.Leaderboards.DrawableRank.GetRankLetter(ScoreRank.EX), Is.EqualTo("X"));
            Assert.That(global::typebeat.Game.Online.Leaderboards.DrawableRank.GetRankLetter(ScoreRank.X), Is.EqualTo("SS"));
            Assert.That(global::typebeat.Game.Online.Leaderboards.DrawableRank.GetRankLetter(ScoreRank.XH), Is.EqualTo("SS"));
            Assert.That(global::typebeat.Game.Online.Leaderboards.DrawableRank.GetRankLetter(ScoreRank.SSS), Is.EqualTo("SSS"));
        }

        [Test]
        public void PerfectJudgementsRetypingPreservesCombo()
        {
            var (processor, cells) = setup("ab");
            processor.Mods.Value = new[] { new TypeBeatModPerfectJudgements() };
            var result = new JudgementResult(cells[0], cells[0].CreateJudgement()) { Type = HitResult.Great, JudgedTimeOffset = 60 };
            processor.ApplyResult(result);
            processor.UpdateCellResult(result, HitResult.Great, 20);
            Assert.That(processor.Statistics[HitResult.Perfect], Is.EqualTo(1));
            Assert.That(processor.HitEvents.Single().Result, Is.EqualTo(HitResult.Perfect));
            Assert.That(processor.MaximumAccuracy.Value, Is.EqualTo(1.01).Within(1e-9));
            Assert.That(processor.Combo.Value, Is.EqualTo(1));
            processor.UpdateCellResult(result, HitResult.Great, 60);
            Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
            Assert.That(processor.Rank.Value, Is.EqualTo(ScoreRank.SSS));
        }

        [Test]
        public void PerfectHoldTicksAreNotRequiredForX()
        {
            var results = new Dictionary<HitResult, int>
            {
                [HitResult.Perfect] = 2,
                [HitResult.LargeTickHit] = 10,
            };

            // The two Perfect judgements contribute 606 points and ticks contribute 300.
            const double accuracy = 906d / 900;
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(accuracy, results, true), Is.EqualTo(ScoreRank.EX));
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(accuracy, results), Is.EqualTo(ScoreRank.SSS));

            results[HitResult.Great] = 1;
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(accuracy, results, true), Is.EqualTo(ScoreRank.SSS));
            results.Remove(HitResult.Perfect);
            results.Remove(HitResult.Great);
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(1, results, true), Is.Not.EqualTo(ScoreRank.EX));
        }

        [TestCase(HitResult.Miss)]
        [TestCase(TypeBeatResultMapping.UNFIXED_TYPO)]
        public void PrecisionBonusCannotHideAMiss(HitResult miss)
        {
            var results = new Dictionary<HitResult, int> { [HitResult.Perfect] = 1000, [miss] = 1 };
            Assert.That(TypeBeatScoreProcessor.RankFromStatistics(1010d / 1001, results, true), Is.EqualTo(ScoreRank.S));
        }

        [Test]
        public void PerfectJudgementsSavedRanks()
        {
            var ruleset = new TypeBeatRuleset();
            var score = new ScoreInfo(new BeatmapInfo(), ruleset.RulesetInfo)
            {
                Rank = ScoreRank.SSS,
                Mods = new[] { new TypeBeatModPerfectJudgements() },
                Accuracy = 1.01,
                Statistics = new Dictionary<HitResult, int> { [HitResult.Perfect] = 1000 },
            };

            Assert.That(ruleset.GetDisplayRankForScore(score), Is.EqualTo(ScoreRank.EX));
            score.Statistics[HitResult.Miss] = 1;
            score.Accuracy = 1010d / 1001;
            Assert.That(ruleset.GetDisplayRankForScore(score), Is.EqualTo(ScoreRank.S));
            score.Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 1 };
            score.Accuracy = 1;
            Assert.That(ruleset.GetDisplayRankForScore(score), Is.EqualTo(ScoreRank.SSS));
            score.Passed = false;
            Assert.That(ruleset.GetDisplayRankForScore(score), Is.EqualTo(ScoreRank.F));
        }

        [Test]
        public void PerfectJudgementsOptIn()
        {
            var ruleset = new TypeBeatRuleset();
            var mod = ruleset.AllMods.Single(m => m.Acronym == "PF");
            Assert.That(mod, Is.TypeOf<TypeBeatModPerfectJudgements>());
            Assert.That(((TypeBeatModPerfectJudgements)mod).HasImplementation, Is.True);
            Assert.That(ruleset.GetHitResultsForDisplay().Any(r => r.result == HitResult.Perfect), Is.False);
            Assert.That(ruleset.GetHitResultsForDisplay(new[] { (TypeBeatModPerfectJudgements)mod }).Any(r => r.result == HitResult.Perfect), Is.True);
            var (processor, cells) = setup("a");
            processor.ApplyResult(new JudgementResult(cells[0], cells[0].CreateJudgement()) { Type = HitResult.Great, JudgedTimeOffset = 0 });
            Assert.That(processor.Accuracy.Value, Is.EqualTo(1));
            Assert.That(processor.Rank.Value, Is.EqualTo(ScoreRank.SSS));
        }

        [TestCase(1, 0, ScoreRank.SSS)]
        [TestCase(1.005, 0, ScoreRank.SSS)]
        [TestCase(1.005, 0.001, ScoreRank.S)]
        [TestCase(0.999999, 0, ScoreRank.X)]
        [TestCase(0.98, 0, ScoreRank.X)]
        [TestCase(0.979999, 0, ScoreRank.S)]
        [TestCase(1, 0.001, ScoreRank.S)]
        [TestCase(0.92, 0.029999, ScoreRank.S)]
        [TestCase(0.92, 0.03, ScoreRank.A)]
        [TestCase(0.99, 0.03, ScoreRank.A)]
        [TestCase(0.919999, 0, ScoreRank.A)]
        [TestCase(0.85, 0.15, ScoreRank.A)]
        [TestCase(0.849999, 0, ScoreRank.B)]
        [TestCase(0.75, 0.25, ScoreRank.B)]
        [TestCase(0.749999, 0, ScoreRank.C)]
        [TestCase(0.60, 0.4, ScoreRank.C)]
        [TestCase(0.599999, 0, ScoreRank.D)]
        [TestCase(0, 1, ScoreRank.D)]
        public void GradeBoundaries(double accuracy, double missedFraction, ScoreRank expected)
            => Assert.That(TypeBeatScoreProcessor.RankFromAccuracy(accuracy, missedFraction), Is.EqualTo(expected));

        [Test]
        public void SloppyTimingDoesNotEarnSSForFullCompletion()
        {
            var results = new Dictionary<HitResult, int> { [HitResult.Meh] = 100 };
            var processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            Assert.That(processor.RankFromScore(1 / 6.0, results), Is.EqualTo(ScoreRank.D));
        }

        [Test]
        public void RawMistypesAndLineContainersDoNotDiluteMissFraction()
        {
            var results = new Dictionary<HitResult, int>
            {
                [HitResult.Great] = 97,
                [HitResult.Miss] = 2,
                [TypeBeatResultMapping.UNFIXED_TYPO] = 1,
                [TypeBeatScoreProcessor.MISTYPE_RESULT] = 1000,
                [HitResult.IgnoreHit] = 1000,
                [HitResult.IgnoreMiss] = 1000,
            };
            var processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            Assert.That(processor.RankFromScore(0.97, results), Is.EqualTo(ScoreRank.A), "exactly 3% missed denies S");
            results[TypeBeatResultMapping.UNFIXED_TYPO] = 0;
            results[HitResult.Great] = 98;
            Assert.That(processor.RankFromScore(0.98, results), Is.EqualTo(ScoreRank.S), "2% missed permits S, denies SS");
        }

        [TestCase(ScoreRank.EX, 1.01)]
        [TestCase(ScoreRank.SSS, 1)]
        [TestCase(ScoreRank.X, 0.98)]
        [TestCase(ScoreRank.XH, 0.98)]
        [TestCase(ScoreRank.S, 0.92)]
        [TestCase(ScoreRank.SH, 0.92)]
        [TestCase(ScoreRank.A, 0.85)]
        [TestCase(ScoreRank.B, 0.75)]
        [TestCase(ScoreRank.C, 0.60)]
        [TestCase(ScoreRank.D, 0)]
        public void GradeGaugeUsesNewAccuracyBands(ScoreRank rank, double cutoff)
        {
            var processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            Assert.That(processor.AccuracyCutoffFromRank(rank), Is.EqualTo(cutoff));
            Assert.That(processor.GradeProgress(new ScoreInfo { Accuracy = 0.92 }), Is.EqualTo(0.92));
        }

        private static (TypeBeatScoreProcessor processor, List<TypeBeatCharObject> cells) setup(string text = "abcdefghij")
        {
            var hitObject = new TypeBeatHitObject
            {
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = 1000,
                    EndTime = 4000,
                    SingEndTime = 4000,
                    Units = new[] { new TimedUnit { Text = text, StartTime = 1000, EndTime = 4000 } },
                },
                StartTime = 1000,
                LineIndex = 0,
                Granularity = TimingGranularity.Line,
            };
            hitObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());
            var beatmap = new Beatmap<TypeBeatHitObject> { BeatmapInfo = new BeatmapInfo() };
            beatmap.HitObjects.Add(hitObject);
            var processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            processor.ApplyBeatmap(beatmap);
            return (processor, hitObject.NestedHitObjects.OfType<TypeBeatCharObject>().ToList());
        }

        private static JudgementResult apply(TypeBeatScoreProcessor processor, TypeBeatCharObject cell, HitResult type)
        {
            var result = new JudgementResult(cell, cell.CreateJudgement()) { Type = type };
            processor.ApplyResult(result);
            return result;
        }

        [Test]
        public void RevertingMissRestoresLiveGradeAndPartialScore()
        {
            var (processor, cells) = setup();
            for (int i = 0; i < 9; i++)
                apply(processor, cells[i], HitResult.Great);
            long partial = processor.TotalScore.Value;
            var miss = apply(processor, cells[9], HitResult.Miss);
            Assert.That(processor.Rank.Value, Is.EqualTo(ScoreRank.A));
            Assert.That(processor.TotalScore.Value, Is.Not.EqualTo(partial));
            processor.RevertResult(miss);
            Assert.That(processor.Rank.Value, Is.EqualTo(ScoreRank.SSS));
            Assert.That(processor.TotalScore.Value, Is.EqualTo(partial));
        }

        [Test]
        public void ReplayHeaderRecomputesSameScoreAndGrade()
        {
            var (live, cells) = setup();
            live.Mods.Value = new[] { new TypeBeatModNoFail() };
            for (int i = 0; i < cells.Count; i++)
                apply(live, cells[i], i == 0 ? HitResult.Miss : HitResult.Great);
            live.RecordMistype();
            var score = new ScoreInfo();
            live.PopulateScore(score);
            var frame = new ReplayFrame { Header = new FrameHeader(score, live.GetScoreProcessorStatistics()) };
            var (replay, _) = setup();
            replay.Mods.Value = live.Mods.Value;
            replay.ResetFromReplayFrame(frame);
            Assert.That(replay.TotalScore.Value, Is.EqualTo(live.TotalScore.Value));
            Assert.That(replay.TotalScoreWithoutMods.Value, Is.EqualTo(live.TotalScoreWithoutMods.Value));
            Assert.That(replay.Accuracy.Value, Is.EqualTo(live.Accuracy.Value));
            Assert.That(replay.Rank.Value, Is.EqualTo(live.Rank.Value));
            Assert.That(replay.Mistypes, Is.EqualTo(1));
        }

        [Test]
        public void ScoreInfoCompletionStillUsesWholeMapDenominator()
        {
            var score = new ScoreInfo
            {
                Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 38, [HitResult.Miss] = 2 },
                MaximumStatistics = new Dictionary<HitResult, int> { [HitResult.Great] = 100 },
            };
            Assert.That(TypeBeatScoreProcessor.ComputeCompletion(score), Is.EqualTo(0.38).Within(1e-9));
        }
    }
}
