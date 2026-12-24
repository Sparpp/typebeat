// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using osu.Framework.Development;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Difficulty;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking.Statistics;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The statistics beside the results are worked out for the score they are opened on.
    /// </summary>
    [TestFixture]
    public partial class TestSceneResultsStatistics : OsuTestScene
    {
        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [Test]
        public void OpeningThePanelWorksOutTheSelectedScoreOnly()
        {
            var worked = new List<ScoreInfo>();
            StatisticsPanel panel = null!;
            ScoreInfo last = null!;

            AddStep("create", () => Child = panel = new CountingPanel(worked) { RelativeSizeAxes = Axes.Both });
            AddUntilStep("loaded", () => panel.IsLoaded);

            // Each is given the time to have its map ready, as it has when a player goes through the list.
            for (int i = 0; i < 5; i++)
            {
                AddStep("select a score", () => panel.Score.Value = last = new ScoreInfo(new BeatmapInfo(), new TypeBeatRuleset().RulesetInfo));
                AddWaitStep("wait", 2);
            }

            AddStep("open the panel", () => panel.Show());
            AddUntilStep("the selected score is worked out", () => worked.Contains(last));
            AddWaitStep("wait", 2);
            AddAssert("and no other", () => worked, () => Is.EqualTo(new[] { last }));
        }

        [Test]
        public void ContentIsCreatedInTheBackground()
        {
            bool? onUpdateThread = null;

            AddStep("open the panel on a score", () =>
            {
                var panel = new CountingPanel(new List<ScoreInfo>(), () => onUpdateThread = ThreadSafety.IsUpdateThread)
                {
                    RelativeSizeAxes = Axes.Both,
                    Score = { Value = new ScoreInfo(new BeatmapInfo(), new TypeBeatRuleset().RulesetInfo) },
                };
                Child = panel;
                panel.Show();
            });
            AddUntilStep("content created", () => onUpdateThread != null);
            AddAssert("not on the update thread", () => onUpdateThread, () => Is.False);
        }

        [Test]
        public void FullComboOfAJapanesePolyglotPlayIsItsShortestSpelling()
        {
            var ruleset = new TypeBeatRuleset();
            var attributes = new DifficultyAttributes { MaxCombo = 4 };

            ScoreInfo play(BeatmapLanguage language, params Mod[] mods) => new ScoreInfo(new BeatmapInfo { Metadata = new BeatmapMetadata { Language = language } }, ruleset.RulesetInfo)
            {
                Mods = mods,
                MaxCombo = 4,
                MaximumStatistics = new Dictionary<HitResult, int> { [HitResult.Great] = 6 },
            };

            Assert.Multiple(() =>
            {
                Assert.That(ruleset.GetMaximumAchievableCombo(play(BeatmapLanguage.Japanese, new TypeBeatModPolyglot()), attributes), Is.EqualTo(4));
                Assert.That(ruleset.GetMaximumAchievableCombo(play(BeatmapLanguage.Japanese, new TypeBeatModPolyglot()), null), Is.EqualTo(6), "a map that is not here");
                Assert.That(ruleset.GetMaximumAchievableCombo(play(BeatmapLanguage.Japanese), attributes), Is.EqualTo(6), "the romanized lyrics");
                Assert.That(ruleset.GetMaximumAchievableCombo(play(BeatmapLanguage.Russian, new TypeBeatModPolyglot()), attributes), Is.EqualTo(6), "another language");
            });
        }

        private partial class CountingPanel : StatisticsPanel
        {
            private readonly List<ScoreInfo> worked;
            private readonly Action? contentCreated;

            public CountingPanel(List<ScoreInfo> worked, Action? contentCreated = null)
            {
                this.worked = worked;
                this.contentCreated = contentCreated;
            }

            protected override IEnumerable<StatisticItem> CreateStatisticItems(ScoreInfo newScore, IBeatmap playableBeatmap)
            {
                worked.Add(newScore);
                return new[]
                {
                    new StatisticItem(string.Empty, () =>
                    {
                        contentCreated?.Invoke();
                        return new Container();
                    })
                };
            }
        }
    }
}
