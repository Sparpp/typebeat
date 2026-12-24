// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Play.PlayerSettings;
using typebeat.Game.Screens.Ranking.Statistics;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A play in the phone app carries a mark among its mods that no player selected. It is the player's own play with the other mods.
    /// </summary>
    [TestFixture]
    public partial class TestScenePhonePlays : OsuTestScene
    {
        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private SessionStatics statics { get; set; } = null!;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private static IEnumerable<TestCaseData> calibration()
        {
            yield return new TestCaseData(Array.Empty<Mod>(), true).SetArgDisplayNames("no mods");
            yield return new TestCaseData(new Mod[] { new TypeBeatModMobile() }, true).SetArgDisplayNames("phone");
            yield return new TestCaseData(new Mod[] { new TypeBeatModAutoplay() }, false).SetArgDisplayNames("autoplay");
            yield return new TestCaseData(new Mod[] { new TypeBeatModAutoplay(), new TypeBeatModMobile() }, false).SetArgDisplayNames("autoplay on a phone");
        }

        [TestCaseSource(nameof(calibration))]
        public void HitErrorsCalibrateTheOffset(Mod[] mods, bool used)
        {
            SessionAverageHitErrorTracker tracker = null!;
            BeatmapOffsetControl offset = null!;
            ScoreInfo score = null!;

            AddStep("create", () =>
            {
                statics.SetValue<ScoreInfo?>(Static.LastLocalUserScore, null);
                statics.SetValue<ScoreInfo?>(Static.LastAppliedOffsetScore, null);
                Beatmap.Value = CreateWorkingBeatmap(new TypeBeatBeatmap { BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo } });
                Children = new Drawable[]
                {
                    tracker = new SessionAverageHitErrorTracker(),
                    new Container { Width = 400, AutoSizeAxes = Axes.Y, Child = offset = new BeatmapOffsetControl() },
                };
            });
            AddUntilStep("loaded", () => tracker.IsLoaded && offset.IsLoaded);

            AddStep("finish a play 20 ms late", () =>
            {
                score = new ScoreInfo(Beatmap.Value.BeatmapInfo, new TypeBeatRuleset().RulesetInfo) { Mods = mods, HitEvents = lateHits() };
                statics.SetValue<ScoreInfo?>(Static.LastLocalUserScore, score);
                offset.ReferenceScore.Value = score;
            });
            AddAssert("global offset", () => tracker.AverageHitErrorHistory.Count, () => Is.EqualTo(used ? 1 : 0));
            AddUntilStep("offset of the map", () => offset.ChildrenOfType<HitEventTimingDistributionGraph>().Count(), () => Is.EqualTo(used ? 1 : 0));
        }

        [Test]
        public void SelectedModsFindPlaysMadeOnAPhone()
        {
            LeaderboardManager leaderboard = null!;
            BeatmapInfo beatmap = null!;

            AddStep("store four plays", () =>
            {
                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;
                    var map = new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = "phone" }) { Hash = Guid.NewGuid().ToString() };
                    var set = new BeatmapSetInfo();
                    set.Beatmaps.Add(map);
                    map.BeatmapSet = set;
                    r.Add(set);

                    int total = 0;
                    foreach (var mods in new[]
                             {
                                 new Mod[] { new TypeBeatModMobile() },
                                 new Mod[] { new TypeBeatModDoubleTime(), new TypeBeatModMobile() },
                                 new Mod[] { new TypeBeatModDoubleTime() },
                                 Array.Empty<Mod>(),
                             })
                        r.Add(new ScoreInfo(map, ruleset) { BeatmapHash = map.Hash, Mods = mods, TotalScore = ++total });

                    beatmap = map.Detach();
                });
                Child = leaderboard = new LeaderboardManager();
            });
            AddUntilStep("loaded", () => leaderboard.IsLoaded);

            find("no mods", () => Array.Empty<Mod>(), 4, 1);
            find("Double Time", () => new Mod[] { new TypeBeatModDoubleTime() }, 3, 2);
            find("Half Time", () => new Mod[] { new TypeBeatModHalfTime() });

            void find(string name, Func<Mod[]> mods, params long[] totals)
            {
                AddStep(name, () => leaderboard.FetchWithCriteria(new LeaderboardCriteria(beatmap, new TypeBeatRuleset().RulesetInfo, BeatmapLeaderboardScope.Local, mods()), forceRefresh: true));
                AddUntilStep("its plays", () => leaderboard.Scores.Value?.TopScores.Select(s => s.TotalScore).ToArray(), () => Is.EqualTo(totals));
            }
        }

        private static List<HitEvent> lateHits() => Enumerable.Range(0, 60).Select(i =>
        {
            var cell = new TypeBeatCharObject { StartTime = i * 100 };
            cell.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());
            return new HitEvent(20, 1, HitResult.Great, cell, null, null);
        }).ToList();
    }
}
