// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Difficulty;
using typebeat.Game.Rulesets.Difficulty.Preprocessing;
using typebeat.Game.Rulesets.Difficulty.Skills;
using typebeat.Game.Rulesets.Judgements;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Play.HUD.JudgementCounter;
using typebeat.Game.Skinning;
using typebeat.Game.Skinning.Triangles;
using typebeat.Game.Tests.Beatmaps;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The counters a skin can put on the gameplay screen say what the score itself says.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSkinCounters : OsuTestScene
    {
        private TypeBeatScoreProcessor processor = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [Test]
        public void JudgementCounterCountsEveryKeyOfAJapaneseCharacter()
        {
            JudgementCountController counter = null!;
            JudgementResult result = null!;

            AddStep("create", () =>
            {
                Ruleset.Value = new TypeBeatRuleset().RulesetInfo;
                processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
                var map = lines(1);
                map.BeatmapInfo.Metadata.Language = BeatmapLanguage.Japanese;
                var polyglot = new TypeBeatModPolyglot();
                polyglot.ApplyToBeatmap(map);
                foreach (var hit in map.HitObjects)
                    hit.ApplyDefaults(map.ControlPointInfo, map.Difficulty);
                processor.ApplyBeatmap(map);

                var cell = map.HitObjects.SelectMany(h => h.NestedHitObjects).OfType<TypeBeatCharObject>().First(c => c.JapaneseInputScoring);
                result = new TypeBeatJapaneseJudgementResult(cell, cell.CreateJudgement())
                {
                    Type = HitResult.Great,
                    InputResults = Enumerable.Repeat(HitResult.Great, 6).ToArray(),
                };

                Child = new DependencyProvidingContainer
                {
                    CachedDependencies = new (Type, object)[] { (typeof(ScoreProcessor), processor) },
                    Child = counter = new JudgementCountController(),
                };
            });
            AddUntilStep("loaded", () => counter.IsLoaded);

            AddStep("type it with six keys", () => processor.ApplyResult(result));
            AddAssert("the score has six", () => processor.Statistics[HitResult.Great], () => Is.EqualTo(6));
            AddAssert("the counter has six", () => greats(counter), () => Is.EqualTo(6));
            AddStep("take it back", () => processor.RevertResult(result));
            AddAssert("the counter has none", () => greats(counter), () => Is.Zero);
        }

        [Test]
        public void PpCounterIsForPlaysThatCanEarnIt([Values] bool ranked, [Values] PpCounter skin)
        {
            PerformancePointsCounter counter = null!;
            CountingRuleset ruleset = null!;

            AddStep("create", () => Child = playWith(ruleset = new CountingRuleset(), ranked ? new TypeBeatModDoubleTime() : new TypeBeatModAutoplay(), counter = create(skin)));
            AddUntilStep("loaded", () => counter.IsLoaded);

            if (ranked)
            {
                AddUntilStep("it counts", () => counter.IsValid);
                AddUntilStep("the number is bright", () => counter.DrawableCount.Alpha, () => Is.EqualTo(1));
            }
            else
            {
                AddWaitStep("wait", 3);
                AddAssert("no rating was asked for", () => ruleset.Calculators, () => Is.Zero);
                AddAssert("the number is dimmed", () => counter.DrawableCount.Alpha, () => Is.LessThan(1));
            }
        }

        public enum PpCounter
        {
            Argon,
            Triangles,
            Legacy,
        }

        private static PerformancePointsCounter create(PpCounter skin) => skin switch
        {
            PpCounter.Argon => new ArgonPerformancePointsCounter(),
            PpCounter.Triangles => new TrianglesPerformancePointsCounter(),
            _ => new LegacyPerformancePointsCounter(),
        };

        [Test]
        public void LeavingAPlayStopsTheRatingForItsPpCounter()
        {
            CountingRuleset ruleset = null!;
            var source = new CancellationTokenSource();

            AddStep("leave at the third line", () =>
            {
                ruleset = new CountingRuleset { Rated = n => { if (n == 3) source.Cancel(); } };
                var calculator = ruleset.CreateDifficultyCalculator(new TestWorkingBeatmap(lines(20)));
                Assert.Throws<OperationCanceledException>(() => calculator.CalculateTimed(Array.Empty<Mod>(), source.Token));
            });
            AddAssert("the other lines were not rated", () => ruleset.Ratings, () => Is.EqualTo(3));
        }

        private static int greats(JudgementCountController counter) => counter.Counters.Single(c => c.Types.Contains(HitResult.Great)).ResultCount.Value;

        private Drawable playWith(Ruleset ruleset, Mod mod, Drawable counter)
        {
            processor = new TypeBeatScoreProcessor(new TypeBeatRuleset());
            var map = lines(3);
            return new DependencyProvidingContainer
            {
                RelativeSizeAxes = Axes.Both,
                CachedDependencies = new (Type, object)[]
                {
                    (typeof(ScoreProcessor), processor),
                    (typeof(GameplayState), new GameplayState(map, ruleset, new[] { mod }, scoreProcessor: processor)),
                },
                Child = counter,
            };
        }

        private static TypeBeatBeatmap lines(int count)
        {
            var map = new TypeBeatBeatmap { BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo } };

            for (int i = 0; i < count; i++)
            {
                double start = i * 4000;
                map.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = start,
                    LineIndex = i,
                    Granularity = TimingGranularity.Word,
                    Line = new LyricLine
                    {
                        RawText = "chou", Original = "蝶", StartTime = start, EndTime = start + 4000, SingEndTime = start + 2000,
                        Units = new[] { new TimedUnit { Text = "chou", Original = "蝶", StartTime = start + 1000, EndTime = start + 2000 } },
                    },
                });
            }

            return map;
        }

        private class CountingRuleset : TypeBeatRuleset
        {
            public int Calculators;
            public int Ratings;
            public Action<int>? Rated;

            public override DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap)
            {
                Calculators++;
                return new CountingCalculator(this, beatmap);
            }

            private class CountingCalculator : DifficultyCalculator
            {
                private readonly CountingRuleset ruleset;

                public CountingCalculator(CountingRuleset ruleset, IWorkingBeatmap beatmap)
                    : base(new TypeBeatRuleset().RulesetInfo, beatmap)
                {
                    this.ruleset = ruleset;
                }

                protected override DifficultyAttributes CreateDifficultyAttributes(IBeatmap beatmap, Mod[] mods, Skill[] skills)
                {
                    ruleset.Rated?.Invoke(++ruleset.Ratings);
                    return new DifficultyAttributes(mods, 1);
                }

                protected override IEnumerable<DifficultyHitObject> CreateDifficultyHitObjects(IBeatmap beatmap, Mod[] mods) => Enumerable.Empty<DifficultyHitObject>();

                protected override Skill[] CreateSkills(IBeatmap beatmap, Mod[] mods) => Array.Empty<Skill>();
            }
        }
    }
}
