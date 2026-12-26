// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Online.Leaderboards;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class ScoreSortTest
    {
        /// <summary>An uncorrected typo is shown as a miss everywhere, so it counts as one in the order too.</summary>
        [Test]
        public void TheOrderByMissesIsTheOneOfTheMissesShown()
        {
            var ruleset = new TypeBeatRuleset().RulesetInfo;

            ScoreInfo score(int misses, int typos) => new ScoreInfo
            {
                Ruleset = ruleset,
                Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 50, [HitResult.Miss] = misses, [TypeBeatResultMapping.UNFIXED_TYPO] = typos },
            };

            var typos = score(0, 5);
            var missed = score(1, 0);

            Assert.That(new[] { typos, missed }.OrderByCriteria(LeaderboardSortMode.Misses), Is.EqualTo(new[] { missed, typos }));
            Assert.That(typos.GetDisplayMissCount(), Is.EqualTo(typos.GetStatisticsForDisplay().Single(s => s.Result == HitResult.Miss).Count));
        }
    }
}
