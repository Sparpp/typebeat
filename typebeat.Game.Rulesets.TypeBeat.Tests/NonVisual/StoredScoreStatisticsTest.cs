// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The startup query for scores that need their maximum statistics filled in, and the screens that show a
    /// score, read counts that came from an imported score file, so no count in one may throw out of them.
    /// </summary>
    [TestFixture]
    public class StoredScoreStatisticsTest
    {
        [Test]
        public void CountsThatOverflowAnIntSumDoNotThrow()
        {
            var score = new ScoreInfo(ruleset: new TypeBeatRuleset().RulesetInfo)
            {
                Statistics = { [HitResult.Great] = int.MaxValue, [HitResult.Ok] = 1 },
            };

            Assert.That(BackgroundDataStoreProcessor.MissesMaximumStatistics(score), Is.True);

            score.MaximumStatistics[HitResult.Great] = int.MaxValue;
            score.MaximumStatistics[HitResult.Ok] = int.MaxValue;

            Assert.That(BackgroundDataStoreProcessor.MissesMaximumStatistics(score), Is.False);
            Assert.That(score.GetMaximumAchievableCombo(), Is.EqualTo(int.MaxValue), "a leaderboard row and the results screen show it");
        }

        [Test]
        public void AScoreWithNoJudgementsNeedsNothing()
            => Assert.That(BackgroundDataStoreProcessor.MissesMaximumStatistics(new ScoreInfo(ruleset: new TypeBeatRuleset().RulesetInfo)), Is.False);
    }
}
