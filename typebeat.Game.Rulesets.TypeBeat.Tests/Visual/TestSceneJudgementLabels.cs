// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.HUD.JudgementCounter;
using typebeat.Game.Screens.Ranking.Expanded.Statistics;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    [HeadlessTest]
    public partial class TestSceneJudgementLabels : OsuTestScene
    {
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private readonly Dictionary<OsuSetting, bool> previous = new Dictionary<OsuSetting, bool>();

        [TearDownSteps]
        public void RestoreOptions() => AddStep("restore judgement names", () =>
        {
            foreach (var (key, enabled) in previous)
                config.SetValue(key, enabled);
        });

        [TestCase(true, true, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, true)]
        [TestCase(false, false, false)]
        public void JudgementLabelsMatchCountersAndResults(bool justice, bool good, bool bad)
        {
            var ruleset = new TypeBeatRuleset();
            var expected = new Dictionary<HitResult, string>
            {
                [HitResult.Perfect] = justice ? "Justice" : "Perfect",
                [HitResult.Great] = "Great",
                [HitResult.Ok] = good ? "Good" : "OK",
                [HitResult.Meh] = bad ? "Bad" : "Meh",
                [HitResult.Miss] = "Miss",
            };

            var score = new ScoreInfo(ruleset: ruleset.RulesetInfo)
            {
                Mods = new[] { new TypeBeatModPerfectJudgements() },
                Statistics = new Dictionary<HitResult, int>
                {
                    [HitResult.Perfect] = 7,
                    [HitResult.Ok] = 5,
                    [HitResult.Meh] = 3,
                    [TypeBeatResultMapping.UNFIXED_TYPO] = 2,
                    [HitResult.Miss] = 1,
                }
            };

            JudgementCountController counter = null!;
            AddStep("load HUD with labels", () =>
            {
                Ruleset.Value = ruleset.RulesetInfo;
                set(OsuSetting.ShowJusticeJudgement, justice);
                set(OsuSetting.ShowGoodJudgement, good);
                set(OsuSetting.ShowBadJudgement, bad);

                var processor = new TypeBeatScoreProcessor(ruleset);
                processor.Mods.Value = score.Mods;
                Child = new DependencyProvidingContainer
                {
                    CachedDependencies = new (Type, object)[] { (typeof(ScoreProcessor), processor) },
                    Child = counter = new JudgementCountController(),
                };
            });
            AddUntilStep("HUD loaded", () => counter.IsLoaded);
            AddAssert("each label still refers to its original hit result", () => expected.All(pair =>
                counter.Counters.Single(c => c.Types.Contains(pair.Key)).DisplayName.ToString() == pair.Value));

            AddStep("show results", () => Children = score.GetStatisticsForDisplay().Select(s => new HitResultStatistic(s)).ToArray());
            AddUntilStep("result headings match the HUD", () => expected.All(pair => this.ChildrenOfType<HitResultStatistic>()
                .Single(s => s.Result == pair.Key).ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString().Equals(pair.Value, StringComparison.OrdinalIgnoreCase))));
            AddAssert("OK and typo counts stay separate", () => score.GetStatisticsForDisplay().Single(s => s.Result == HitResult.Ok).Count == 5
                                                             && score.GetStatisticsForDisplay().Single(s => s.Result == HitResult.Miss).Count == 3
                                                             && score.Statistics[TypeBeatResultMapping.UNFIXED_TYPO] == 2);

            void set(OsuSetting key, bool enabled)
            {
                previous[key] = config.Get<bool>(key);
                config.SetValue(key, enabled);
            }
        }
    }
}
