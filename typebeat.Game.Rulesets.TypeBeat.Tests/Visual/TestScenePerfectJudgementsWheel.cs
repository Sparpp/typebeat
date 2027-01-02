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
using typebeat.Game.Online.Leaderboards;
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
            if (pf)
            {
                double expectedProgress = perfect == 100 ? 1 : 0.06 + 0.93 * perfect / 100d;
                AddUntilStep("precision ring reaches the expected arc", () =>
                    wheel.ChildrenOfType<CircularProgress>().Any(c => c.Name == "Precision ring"
                        && c.Alpha > 0 && Math.Abs(c.Progress - expectedProgress) < 0.00001));
            }
            else
                AddAssert("no precision ring without PF", () => !wheel.ChildrenOfType<CircularProgress>().Any(c => c.Name == "Precision ring"));

            var expected = perfect == 100 ? ScoreRank.EX : ScoreRank.SSS;
            AddUntilStep("final badge appears", () => wheel.ChildrenOfType<RankBadge>().Any(b => b.Rank == expected && b.Alpha == 1));
            if (expected == ScoreRank.EX)
            {
                AddUntilStep("X replaces SSS", () => wheel.ChildrenOfType<RankBadge>().Single(b => b.Rank == ScoreRank.SSS).Alpha == 0);
                AddUntilStep("X covers the full inner ring", () =>
                    wheel.ChildrenOfType<GradedCircles>().Single().ChildrenOfType<CircularProgress>()
                         .All(c => c.Name == "X inner ring" ? c.Progress == 1 && c.Rotation == 0 : c.Progress == 0));
            }
            else
                AddAssert("X stays hidden", () => !wheel.ChildrenOfType<RankBadge>().Any(b => b.Rank == ScoreRank.EX));

            AddUntilStep("final rank fits inside the wheel", () =>
            {
                var visible = wheel.ChildrenOfType<RankText>().Where(r => r.Alpha > 0).ToArray();
                return visible.Length == 1 && visible[0].ChildrenOfType<GlowingSpriteText>().Any(text =>
                    text.Text.ToString() == DrawableRank.GetRankLetter(expected) && text.DrawWidth > 0 && text.DrawWidth < 172);
            });
        }
    }
}
