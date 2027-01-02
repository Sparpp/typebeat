// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using osu.Framework.Timing;
using osuTK;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking.Expanded.Accuracy;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    [HeadlessTest]
    public partial class TestScenePassingRankCycle : OsuTestScene
    {
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private bool previousCycle;

        [SetUpSteps]
        public void SaveSetting() => AddStep("save rank settings", () =>
        {
            previousCycle = config.Get<bool>(OsuSetting.CyclePassingRanks);
        });

        [TearDownSteps]
        public void RestoreSetting() => AddStep("restore rank settings", () => setOptions(previousCycle));

        private void setOptions(bool cycle)
        {
            config.SetValue(OsuSetting.CyclePassingRanks, cycle);
        }

        [TestCase(0.55, 0, ScoreRank.D, "D")]
        [TestCase(0.60, 0, ScoreRank.C, "D C")]
        [TestCase(0.79, 0, ScoreRank.B, "D C B")]
        [TestCase(0.82, 0, ScoreRank.B, "D C B")]
        [TestCase(0.88, 0, ScoreRank.A, "D C B A")]
        [TestCase(0.92, 0, ScoreRank.S, "D C B A S")]
        [TestCase(0.99, 1, ScoreRank.S, "D C B A S")]
        [TestCase(0.96, 3, ScoreRank.A, "D C B A")]
        [TestCase(0.99, 0, ScoreRank.X, "D C B A S SS")]
        [TestCase(1.00, 0, ScoreRank.SSS, "D C B A S SS SSS")]
        [TestCase(1.005, 0, ScoreRank.SSS, "D C B A S SS SSS")]
        [TestCase(1.01, 0, ScoreRank.EX, "D C B A S SS SSS X")]
        public void EachLetterAppearsInOrder(double accuracy, int misses, ScoreRank rank, string progression)
        {
            var clock = new ManualClock();
            var score = new ScoreInfo(ruleset: new TypeBeatRuleset().RulesetInfo)
            {
                Accuracy = accuracy,
                Rank = rank,
                Statistics = new Dictionary<HitResult, int>
                {
                    [HitResult.Perfect] = rank == ScoreRank.EX ? 100 : accuracy > 1 ? 50 : 0,
                    [HitResult.Great] = rank == ScoreRank.EX ? 0 : accuracy > 1 ? 50 : 100 - misses,
                    [HitResult.Miss] = misses,
                },
            };
            if (accuracy > 1)
                score.Mods = new Mod[] { new TypeBeatModPerfectJudgements() };

            AccuracyCircle wheel = null!;
            AddStep("enable cycle", () => setOptions(true));
            AddStep("show result", () => Child = wheel = new AccuracyCircle(score)
            {
                Clock = new FramedClock(clock),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Size = new Vector2(230),
            });

            var labels = progression.Split(' ');
            var timing = PassingRankCycle.Steps(rank, accuracy > 1 ? 800 : null);
            for (int i = 0; i < labels.Length; i++)
            {
                string label = labels[i];
                double time = label switch
                {
                    "SSS" => accuracy > 1 ? 900 : 2600,
                    "X" => 3000,
                    _ => timing[i].Time + 20,
                };
                AddStep($"reach {label}", () => clock.CurrentTime = AccuracyCircle.ACCURACY_TRANSFORM_DELAY + time);
                AddUntilStep($"only {label} in the centre", () => visibleLetters().SequenceEqual(new[] { label }));
            }

            AddStep("finish", () => clock.CurrentTime = 6000);
            AddAssert("stays at earned label", () => visibleLetters().SequenceEqual(new[] { labels[^1] }));
            AddAssert("letter fits inside wheel", () => wheel.ChildrenOfType<RankText>().Single(r => r.Alpha > 0)
                .ChildrenOfType<GlowingSpriteText>().Single().DrawWidth is > 0 and < 172);
            AddAssert("stored grade and accuracy unchanged", () => score.Rank == rank && score.Accuracy == accuracy);
            AddAssert("badge matches", () => wheel.ChildrenOfType<RankBadge>()
                .Any(b => b.Rank == rank && b.Alpha > 0 && b.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == labels[^1])));

            IEnumerable<string> visibleLetters() => wheel.ChildrenOfType<RankText>().Where(r => r.Alpha > 0)
                .SelectMany(r => r.ChildrenOfType<GlowingSpriteText>()).Select(t => t.Text.ToString());
        }

        [TestCase(true, "A")]
        [TestCase(false, "A")]
        public void SkippingLeavesOnlyTheFinalGrade(bool enable, string expected)
        {
            AccuracyCircle wheel = null!;
            AddStep("set cycle", () => setOptions(enable));
            AddStep("show A", () => Child = wheel = new AccuracyCircle(new ScoreInfo(ruleset: new TypeBeatRuleset().RulesetInfo)
            {
                Rank = ScoreRank.A,
                Accuracy = 0.91,
                Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 91, [HitResult.Miss] = 9 },
            }) { Size = new Vector2(230) });
            AddStep("skip results", () => wheel.FinishTransforms(true));
            AddAssert("final label", () => wheel.ChildrenOfType<RankText>().Single(r => r.Alpha > 0)
                .ChildrenOfType<GlowingSpriteText>().Single().Text.ToString() == expected);
            AddAssert("one badge per grade", () => wheel.ChildrenOfType<RankBadge>().Single(b => b.Rank == ScoreRank.A)
                .ChildrenOfType<OsuSpriteText>().Single().Text.ToString() == expected);
            AddAssert("B badge keeps its earned letters", () => wheel.ChildrenOfType<RankBadge>().Single(b => b.Rank == ScoreRank.B)
                .ChildrenOfType<OsuSpriteText>().Single().Text.ToString() == "B");
        }
    }
}
