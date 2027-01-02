// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Rulesets.Judgements;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class ArcadeRankAccuracyBarTest
    {
        [Test]
        public void LossAndRewind()
        {
            var (processor, cells) = setup();
            var start = processor.ProjectArcadeFinish();
            Assert.That(start.Accuracy, Is.EqualTo(1));
            Assert.That(start.Rank, Is.EqualTo(ScoreRank.SSS));
            var result = apply(processor, cells[0], HitResult.Ok);
            var projected = processor.ProjectArcadeFinish();
            Assert.That(projected.Accuracy, Is.EqualTo(2800d / 3000).Within(1e-9));
            Assert.That(projected.Rank, Is.EqualTo(ScoreRank.S));
            Assert.That(processor.Accuracy.Value, Is.EqualTo(1d / 3).Within(1e-9));
            processor.RevertResult(result);
            Assert.That(processor.ProjectArcadeFinish(), Is.EqualTo(start));
        }

        [Test]
        public void PrecisionRetypeAndFinish()
        {
            var (processor, cells) = setup("ab");
            processor.Mods.Value = new[] { new TypeBeatModPerfectJudgements() };
            Assert.That(processor.ProjectArcadeFinish().Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.AllJustice));
            var first = new JudgementResult(cells[0], cells[0].CreateJudgement()) { Type = HitResult.Great, JudgedTimeOffset = 51 };
            processor.ApplyResult(first);
            var projected = processor.ProjectArcadeFinish();
            Assert.That(projected.Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.AllPerfect));
            Assert.That(projected.Accuracy, Is.EqualTo(1.005).Within(1e-9));
            Assert.That(projected.Rank, Is.EqualTo(ScoreRank.SSS));
            processor.UpdateCellResult(first, HitResult.Great, 0);
            projected = processor.ProjectArcadeFinish();
            Assert.That(projected.Rank, Is.EqualTo(ScoreRank.EX));
            Assert.That(projected.Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.AllJustice));
            processor.ApplyResult(new JudgementResult(cells[1], cells[1].CreateJudgement()) { Type = HitResult.Great, JudgedTimeOffset = 0 });
            Assert.That(projected.Accuracy, Is.EqualTo(processor.Accuracy.Value).Within(1e-9));
            Assert.That(projected.Rank, Is.EqualTo(processor.Rank.Value));
        }

        [Test]
        public void JusticeRequiresAnUnbrokenCleanRun()
        {
            var (processor, cells) = setup("ab");
            processor.Mods.Value = new[] { new TypeBeatModPerfectJudgements() };
            var ok = apply(processor, cells[0], HitResult.Ok);
            Assert.That(processor.ProjectArcadeFinish().Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.FullCombo));
            processor.RevertResult(ok);
            processor.RecordMistype();
            Assert.That(processor.ProjectArcadeFinish().Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.None));
        }

        [TestCase(1, ScoreRank.S)]
        [TestCase(3, ScoreRank.A)]
        public void MissLimitsUseTheWholeMap(int misses, ScoreRank expected)
        {
            var processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            var projection = processor.ProjectArcadeFinish(new Dictionary<HitResult, int> { [HitResult.Miss] = misses },
                new Dictionary<HitResult, int> { [HitResult.Great] = 100 });
            Assert.That(projection.Accuracy, Is.EqualTo((100 - misses) / 100d).Within(1e-9));
            Assert.That(projection.Rank, Is.EqualTo(expected));
        }

        [Test]
        public void TicksHaveNoPrecisionBonus()
        {
            var processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            processor.Mods.Value = new[] { new TypeBeatModPerfectJudgements() };
            var maxima = new Dictionary<HitResult, int> { [HitResult.Great] = 1, [HitResult.LargeTickHit] = 1 };
            var actual = new Dictionary<HitResult, int>();
            var start = processor.ProjectArcadeFinish(actual, maxima);
            Assert.That(start.Accuracy, Is.EqualTo(333d / 330).Within(1e-9));
            Assert.That(start.Rank, Is.EqualTo(ScoreRank.EX));
            actual[HitResult.LargeTickMiss] = 1;
            var after = processor.ProjectArcadeFinish(actual, maxima);
            Assert.That(after.Accuracy, Is.EqualTo(303d / 330).Within(1e-9));
            Assert.That(after.Rank, Is.EqualTo(ScoreRank.A));
        }

        [Test]
        public void NotchesAndInterpolation()
        {
            double[] cutoffs = { 0, 0.60, 0.75, 0.85, 0.92, 0.98, 1, 1.01 };
            float[] offsets = { 0, 32, 96, 144, 192, 256, 336, 400 };
            for (int i = 0; i < cutoffs.Length; i++)
                Assert.That(ArcadeRankAccuracyBar.TrackPosition(cutoffs[i], cutoffs, 8, offsets), Is.EqualTo(offsets[i]).Within(1e-9));

            Assert.That(ArcadeRankAccuracyBar.TrackPosition(0.99, cutoffs, 8, offsets), Is.EqualTo(296).Within(1e-9));
            Assert.That(ArcadeRankAccuracyBar.TrackPosition(1, cutoffs, 7, offsets), Is.EqualTo(336));
        }

        [TestCase(0, 7, 0)]
        [TestCase(0.919, 7, 3)]
        [TestCase(0.92, 7, 4)]
        [TestCase(0.98, 7, 5)]
        [TestCase(0.99, 4, 4)]
        [TestCase(1, 7, 6)]
        [TestCase(1.009, 6, 6)]
        [TestCase(1.01, 7, 7)]
        public void GrowthRespectsRankLimits(double minimum, int attainable, int expected)
        {
            double[] thresholds = { 0, 0.60, 0.75, 0.85, 0.92, 0.98, 1, 1.01 };
            int earned = ArcadeRankAccuracyBar.EarnedIndex(minimum, thresholds, attainable);
            Assert.That(earned, Is.EqualTo(expected));
        }

        [TestCase(0.92, 0.92, 0.98, 0)]
        [TestCase(0.95, 0.92, 0.98, 0.5)]
        [TestCase(0.98, 0.92, 0.98, 1)]
        [TestCase(0.98, 0.98, 1, 0)]
        [TestCase(0.99, 0.98, 1, 0.5)]
        [TestCase(0.99, 0.92, 0.98, 1)]
        [TestCase(1.005, 1, 1.01, 0.5)]
        public void LayerUsesItsOwnInterval(double accuracy, double lower, double upper, double expected)
        {
            Assert.That(ArcadeRankAccuracyBar.LayerProgress(accuracy, lower, upper), Is.EqualTo(expected).Within(1e-9));
        }

        [TestCase(0.97, 336)]
        [TestCase(0.98, 336)]
        [TestCase(0.99, 187)]
        [TestCase(1.00, 38)]
        [TestCase(1.01, 38)]
        public void LockedSSMovesLeftWhileSRemainsEarned(double earned, int expected)
        {
            double[] thresholds = { 0, 0.60, 0.75, 0.85, 0.92, 0.98, 1, 1.01 };
            Assert.That(ArcadeRankAccuracyBar.EarnedIndex(earned, thresholds, 4), Is.EqualTo(4));
            Assert.That(ArcadeRankAccuracyBar.LockedBadgePosition(earned, 0.98, 1, 0, 336, 38),
                Is.EqualTo((float)expected).Within(0.001));
        }

        [TestCase(192)]
        [TestCase(336)]
        [TestCase(840)]
        public void NextBadgeSlidesRightWithoutOverlap(int width)
        {
            float previous = ArcadeRankAccuracyBar.NextBadgePosition(width, 0);
            Assert.That(previous, Is.EqualTo(38));
            Assert.That(ArcadeRankAccuracyBar.NextBadgePosition(width, 125), Is.EqualTo(38 + (width - 38) * 0.75f));
            for (int elapsed = 10; elapsed <= 250; elapsed += 10)
            {
                float position = ArcadeRankAccuracyBar.NextBadgePosition(width, elapsed);
                Assert.That(position, Is.GreaterThan(previous));
                Assert.That(position, Is.LessThanOrEqualTo((float)width));
                var (lower, upper) = ArcadeRankAccuracyBar.BadgePositions(width, elapsed, true);
                Assert.That(upper, Is.EqualTo((float)width));
                Assert.That(lower, Is.LessThan(width - previous));
                Assert.That(upper - lower, Is.GreaterThanOrEqualTo(38f));
                previous = position;
            }

            Assert.That(previous, Is.EqualTo((float)width));
            Assert.That(ArcadeRankAccuracyBar.NextBadgePosition(width, 800), Is.EqualTo((float)width));
        }

        [Test]
        public void MinimumAndStreakFollowJudgements()
        {
            var (processor, cells) = setup("abc");
            Assert.That(processor.ProjectArcadeFinish().Minimum, Is.Zero);
            apply(processor, cells[0], HitResult.Great);
            var ap = processor.ProjectArcadeFinish();
            Assert.That(ap.Minimum, Is.EqualTo(1d / 3).Within(1e-9));
            Assert.That(ap.Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.AllPerfect));
            apply(processor, cells[1], HitResult.Ok);
            Assert.That(processor.ProjectArcadeFinish().Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.FullCombo));
            var miss = apply(processor, cells[2], HitResult.Miss);
            var final = processor.ProjectArcadeFinish();
            Assert.That(final.Minimum, Is.EqualTo(400d / 900).Within(1e-9));
            Assert.That(final.Minimum, Is.EqualTo(final.Accuracy));
            Assert.That(final.Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.None));
            processor.RevertResult(miss);
            processor.RecordMistype();
            Assert.That(processor.ProjectArcadeFinish().Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.None));
        }

        [Test]
        public void MinimumCountsOnlyEarnedTicksAndPerfectBonuses()
        {
            var processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            processor.Mods.Value = new[] { new TypeBeatModPerfectJudgements() };
            var maxima = new Dictionary<HitResult, int> { [HitResult.Great] = 2, [HitResult.LargeTickHit] = 2 };
            var actual = new Dictionary<HitResult, int> { [HitResult.Perfect] = 1, [HitResult.LargeTickHit] = 1 };
            var projected = processor.ProjectArcadeFinish(actual, maxima);
            Assert.That(projected.Minimum, Is.EqualTo(333d / 660).Within(1e-9));
            Assert.That(projected.Accuracy, Is.EqualTo(666d / 660).Within(1e-9));
            actual[HitResult.LargeTickMiss] = 1;
            var lost = processor.ProjectArcadeFinish(actual, maxima);
            Assert.That(lost.Streak, Is.EqualTo(TypeBeatScoreProcessor.ArcadeStreak.None));
            Assert.That(lost.Minimum, Is.EqualTo(projected.Minimum));
            Assert.That(lost.Accuracy, Is.EqualTo(636d / 660).Within(1e-9));
        }

        [Test]
        public void EasingIsOptionalAndFrameRateIndependent()
        {
            Assert.That(ArcadeRankAccuracyBar.Approach(0, 1, 10, false), Is.EqualTo(1));
            double half = ArcadeRankAccuracyBar.Approach(0, 1, 10, true);
            Assert.That(half, Is.InRange(0.01, 0.99));
            Assert.That(ArcadeRankAccuracyBar.Approach(half, 1, 10, true),
                Is.EqualTo(ArcadeRankAccuracyBar.Approach(0, 1, 20, true)).Within(1e-9));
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
    }
}
