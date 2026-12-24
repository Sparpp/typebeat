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
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking.Statistics;
using typebeat.Game.Tests.Beatmaps;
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
            Assert.Multiple(() =>
            {
                foreach (var language in new[] { BeatmapLanguage.Japanese, BeatmapLanguage.Unspecified, BeatmapLanguage.Other, BeatmapLanguage.Instrumental })
                {
                    Assert.That(fullCombo(language, "ちょう", 6), Is.EqualTo(4), $"{language}, six keys for three characters");
                    Assert.That(fullCombo(language, "ちょう", 3), Is.EqualTo(3), $"{language}, a score that counted the characters");
                    Assert.That(fullCombo(language, "ちょう", 6, known: false), Is.EqualTo(6), $"{language}, a map that is not here");
                }

                Assert.That(fullCombo(BeatmapLanguage.Japanese, "ちょう", 5, new TypeBeatModDoubleTime()), Is.EqualTo(5), "without Polyglot the score is asked alone");
                Assert.That(fullCombo(BeatmapLanguage.Russian, "чоу", 3), Is.EqualTo(3), "another language");
                Assert.That(fullCombo(BeatmapLanguage.Unspecified, "чоу", 3), Is.EqualTo(3), "another language that is not named");
            });
        }

        /// <summary>The maximum combo shown for a play of one word with <paramref name="keys"/> keys in its maximum statistics, on the map as it is rated.</summary>
        private static int fullCombo(BeatmapLanguage language, string original, int keys, Mod? mod = null, bool known = true)
        {
            var ruleset = new TypeBeatRuleset();
            var map = new TypeBeatBeatmap { BeatmapInfo = { Ruleset = ruleset.RulesetInfo } };
            map.BeatmapInfo.Metadata.Language = language;
            map.HitObjects.Add(new TypeBeatHitObject
            {
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "chou", Original = original, StartTime = 0, EndTime = 4000, SingEndTime = 2000,
                    Units = new[] { new TimedUnit { Text = "chou", Original = original, StartTime = 1000, EndTime = 2000 } },
                },
            });

            Mod[] mods = { mod ?? new TypeBeatModPolyglot() };
            var attributes = known ? ruleset.CreateDifficultyCalculator(new TestWorkingBeatmap(map)).Calculate(mods) : null;

            return ruleset.GetMaximumAchievableCombo(new ScoreInfo(map.BeatmapInfo, ruleset.RulesetInfo)
            {
                Mods = mods,
                MaximumStatistics = new Dictionary<HitResult, int> { [HitResult.Great] = keys },
            }, attributes);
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
