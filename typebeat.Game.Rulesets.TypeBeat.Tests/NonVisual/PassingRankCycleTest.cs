// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking.Expanded.Accuracy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class PassingRankCycleTest
    {
        [TestCase(0, 0, "D")]
        [TestCase(0.59999, 0, "D")]
        [TestCase(0.60, 0, "C")]
        [TestCase(0.75, 0, "B")]
        [TestCase(0.78999, 0, "B")]
        [TestCase(0.79, 0, "B")]
        [TestCase(0.81999, 0, "B")]
        [TestCase(0.82, 0, "B")]
        [TestCase(0.84999, 0, "B")]
        [TestCase(0.85, 0, "A")]
        [TestCase(0.87999, 0, "A")]
        [TestCase(0.88, 0, "A")]
        [TestCase(0.89999, 0, "A")]
        [TestCase(0.90, 0, "A")]
        [TestCase(0.91999, 0, "A")]
        [TestCase(0.92, 0, "S")]
        [TestCase(0.96, 0.03, "A")]
        [TestCase(0.98, 0.01, "S")]
        [TestCase(0.98, 0, "SS")]
        [TestCase(1.005, 0.001, "S")]
        public void CycleStopsAtEarnedGrade(double accuracy, double missedFraction, string expected)
        {
            var earned = TypeBeatScoreProcessor.RankFromAccuracy(accuracy, missedFraction);
            var steps = PassingRankCycle.Steps(earned);
            string[] order = { "D", "C", "B", "A", "S", "SS" };
            Assert.That(steps.Select(s => s.Letters), Is.EqualTo(order.TakeWhile(s => s != expected).Append(expected)));
            Assert.That(steps[^1].Rank, Is.EqualTo(earned));
            Assert.That(steps.Select(s => s.Time), Is.Ordered.Ascending);
            Assert.That(steps.Select(s => s.Time), Is.Unique);

        }

        [TestCase(ScoreRank.SH, "S")]
        [TestCase(ScoreRank.XH, "SS")]
        [TestCase(ScoreRank.SSS, "SS")]
        [TestCase(ScoreRank.EX, "SS")]
        public void StandardCycleHandsOffToTakeovers(ScoreRank earned, string last)
        {
            var steps = PassingRankCycle.Steps(earned);
            Assert.That(steps[^1].Letters, Is.EqualTo(last));
            Assert.That(steps.Select(s => s.Letters), Is.Unique);
            Assert.That(steps.Select(step => step.Time), Is.Ordered.Ascending);
            Assert.That(PassingRankCycle.BadgeTime(steps, earned), Is.EqualTo(steps[^1].Time));
        }

        [TestCase(null)]
        [TestCase(800.0)]
        public void AllGradesFinishOnTheSameBeat(double? firstLapDuration)
        {
            var extra = PassingRankCycle.Steps(ScoreRank.EX, firstLapDuration);
            Assert.That(extra.Select(s => s.Letters), Is.EqualTo(new[] { "D", "C", "B", "A", "S", "SS" }));
            Assert.That(extra[^1].Time, Is.EqualTo(firstLapDuration * 6 / 7 ?? 900).Within(0.0001));
            Assert.That(extra.Select(s => s.Time), Is.Ordered.Ascending);
            Assert.That(extra.Select(s => s.Time), Is.Unique);
        }

        [Test]
        public void FailDoesNotCycle() => Assert.That(PassingRankCycle.Steps(ScoreRank.F), Is.Empty);
    }
}
