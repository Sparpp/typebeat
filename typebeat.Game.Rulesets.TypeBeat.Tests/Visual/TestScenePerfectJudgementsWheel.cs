// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking.Expanded.Accuracy;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    [TestFixture]
    public partial class TestScenePerfectJudgementsWheel : OsuTestScene
    {
        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [Test]
        public void OrdinaryResultKeepsSecretsHidden()
        {
            AccuracyCircle wheel = null!;
            AddStep("show SS", () => Child = wheel = new AccuracyCircle(new ScoreInfo(new BeatmapInfo(), new TypeBeatRuleset().RulesetInfo)
            {
                Accuracy = 0.99,
                Rank = ScoreRank.X,
                Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 98, [HitResult.Ok] = 2 },
            }) { Size = new Vector2(230) });
            AddUntilStep("SS appears", () => wheel.ChildrenOfType<RankBadge>().Any(b => b.Rank == ScoreRank.X && b.Alpha == 1));
            AddAssert("no secret badges", () => !wheel.ChildrenOfType<RankBadge>().Any(b => b.Rank is ScoreRank.SSS or ScoreRank.EX));
        }

        [TestCase(0, false)]
        [TestCase(0, true)]
        [TestCase(50, true)]
        [TestCase(99, true)]
        [TestCase(100, true)]
        public void PrecisionLap(int perfect, bool pf)
        {
            AccuracyCircle wheel = null!;
            AddStep("show result", () =>
            {
                var score = new ScoreInfo(new BeatmapInfo(), new TypeBeatRuleset().RulesetInfo)
                {
                    Accuracy = 1 + perfect / 10000d,
                    Rank = perfect == 100 ? ScoreRank.EX : ScoreRank.SSS,
                    Mods = pf ? new Mod[] { new TypeBeatModPerfectJudgements() } : Array.Empty<Mod>(),
                    Statistics = new Dictionary<HitResult, int> { [HitResult.Perfect] = perfect, [HitResult.Great] = 100 - perfect },
                };
                Child = wheel = new AccuracyCircle(score)
                {
                    Size = new Vector2(230),
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                };
            });

            AddUntilStep("rank is visible", () => wheel.ChildrenOfType<RankText>().Any(r => r.Alpha > 0));
            AddUntilStep("base circle fills", () => wheel.ChildrenOfType<CircularProgress>().Single(c => c.Name == "Accuracy circle").Progress > 0.9999);
            AddAssert("correct bonus arc", () =>
            {
                var ring = wheel.ChildrenOfType<CircularProgress>().SingleOrDefault(c => c.Name == "Precision ring");
                return perfect == 0 ? ring == null : ring != null && Math.Abs(ring.Progress - perfect / 100d) < 0.00001;
            });
            AddUntilStep("SSS earned from 100%", () => wheel.ChildrenOfType<RankBadge>().Single(b => b.Rank == ScoreRank.SSS).Alpha == 1);
            AddUntilStep("X lights only at 101%", () =>
            {
                var badge = wheel.ChildrenOfType<RankBadge>().SingleOrDefault(b => b.Rank == ScoreRank.EX);
                return perfect == 100 ? badge?.Alpha == 1 : badge == null;
            });
            AddAssert("flash only on X", () => wheel.ChildrenOfType<CircularProgress>().Any(c => c.Name == "Precision flash") == (perfect == 100));
            AddAssert("letters fit inside the wheel", () =>
                wheel.ChildrenOfType<RankText>().Single().ChildrenOfType<GlowingSpriteText>().Single().DrawWidth < 172);
        }
    }
}
