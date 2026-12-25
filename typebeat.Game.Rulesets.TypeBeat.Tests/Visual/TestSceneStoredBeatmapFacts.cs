// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Scoring;
using typebeat.Game.Scoring.Legacy;
using typebeat.Game.Screens.Play;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 335: the stored target WPM and intro beatdrop (<see cref="StoredBeatmapFacts"/>) are written where the
    /// map is decoded anyway. An editor save writes them (through <see cref="BeatmapUpdater.Process"/>, the path
    /// import takes too), and <see cref="BackgroundDataStoreProcessor"/> backfills a row still marked unprocessed,
    /// which is what a library migrated to realm schema 59 starts as.
    /// </summary>
    [TestFixture]
    public partial class TestSceneStoredBeatmapFacts : OsuTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        // The processor sleeps while anyone might be playing, and reads a missing play-state provider as "playing".
        [Cached(typeof(ILocalUserPlayInfo))]
        private readonly NotPlaying notPlaying = new NotPlaying();

        [TearDownSteps]
        public void TearDownSteps() => AddStep("not playing", () => notPlaying.PlayingState.Value = LocalUserPlayingState.NotPlaying);

        private Guid plainId;
        private Guid droppedId;

        [Test]
        public void SaveWritesAndBackgroundPassBackfills()
        {
            double headline = 0;

            AddStep("save a map without and a map with a beatdrop", () =>
            {
                plainId = save(map(null));
                droppedId = save(map(4000));

                // Read back from the SAVED file, which is what every later decode sees: the round trip through the
                // native encoder re-derives some timings, so the in-memory fixture's own figure is not the one.
                var working = beatmaps.GetWorkingBeatmap(realm.Run(r => r.Find<BeatmapInfo>(plainId)!.Detach()));
                headline = ((IHasTypingPace)working.GetPlayableBeatmap(working.BeatmapInfo.Ruleset)).GetTypingPace()!.TargetWpm;
            });

            AddAssert("fixture has a pace", () => headline, () => Is.GreaterThan(0));
            AddAssert("save stored the target", () => stored(plainId).wpm, () => Is.EqualTo(headline).Within(1e-9));
            AddAssert("save stored no beatdrop", () => stored(plainId).drop, () => Is.False);
            AddAssert("save stored the beatdrop", () => stored(droppedId).drop, () => Is.True);

            AddStep("mark both unprocessed, as the migration does", () => realm.Write(r =>
            {
                foreach (var id in new[] { plainId, droppedId })
                {
                    var b = r.Find<BeatmapInfo>(id)!;
                    b.TargetWpm = StoredBeatmapFacts.UNPROCESSED;
                    b.HasIntroBeatdrop = false;
                }
            }));

            AddAssert("unprocessed", () => stored(plainId).wpm, () => Is.EqualTo(-1));

            TestProcessor processor = null!;

            AddStep("run the background pass", () => Add(processor = new TestProcessor()));

            AddUntilStep("both backfilled", () => stored(plainId).wpm >= 0 && stored(droppedId).wpm >= 0);
            AddAssert("target backfilled", () => stored(plainId).wpm, () => Is.EqualTo(headline).Within(1e-9));
            AddAssert("no beatdrop backfilled", () => stored(plainId).drop, () => Is.False);
            AddAssert("beatdrop backfilled", () => stored(droppedId).drop, () => Is.True);
            AddAssert("same target either way", () => stored(droppedId).wpm, () => Is.EqualTo(headline).Within(1e-9));
            AddAssert("averages backfilled", () => average(plainId) > 0 && average(droppedId) == average(plainId));

            // Let the whole pass finish here rather than leave it running into whichever scene runs next.
            AddUntilStep("pass finished", () => processor.Finished);

            double measured = 0;

            AddStep("take one average away, as the upgrade that added it does", () => realm.Write(r =>
            {
                var b = r.Find<BeatmapInfo>(plainId)!;
                measured = b.AverageWpm;
                b.AverageWpm = StoredBeatmapFacts.UNPROCESSED;
                b.FreestylePercentage = StoredBeatmapFacts.UNPROCESSED;
            }));

            AddStep("run the background pass", () => Add(processor = new TestProcessor()));
            AddUntilStep("it is back", () => average(plainId), () => Is.EqualTo(measured).Within(1e-9));
            AddAssert("so is the freestyle", () => freestyle(plainId), () => Is.Zero);

            // Let the whole pass finish here rather than leave it running into whichever scene runs next.
            AddUntilStep("pass finished", () => processor.Finished);
        }

        [Test]
        public void AMapThatWentAwayDoesNotEndTheStarRatingPass()
        {
            Guid[] ids = null!;
            TestProcessor processor = null!;

            AddStep("maps without a star rating, during a play", () =>
            {
                notPlaying.PlayingState.Value = LocalUserPlayingState.Playing;
                ids = Enumerable.Range(0, 5).Select(_ => save(map(null))).ToArray();

                realm.Write(r =>
                {
                    foreach (var id in ids)
                        r.Find<BeatmapInfo>(id)!.StarRating = -1;
                });
            });

            AddStep("run the background pass", () => Add(processor = new TestProcessor()));
            AddWaitStep("it lists them and waits for the play to end", 20);
            AddStep("an update replaces one of them", () => realm.Write(r => r.Remove(r.Find<BeatmapInfo>(ids[1])!)));
            AddStep("the play ends", () => notPlaying.PlayingState.Value = LocalUserPlayingState.NotPlaying);
            AddUntilStep("pass finished", () => processor.Finished);

            AddAssert("the others have a star rating", () => realm.Run(r =>
            {
                r.Refresh();
                return ids.Where((_, i) => i != 1).Count(id => r.Find<BeatmapInfo>(id)!.StarRating >= 0);
            }), () => Is.EqualTo(4));
        }

        [Test]
        public void SaveKeepsUpWithTheFreestyle()
        {
            AddStep("save a map without any", () => plainId = save(map(null)));
            AddAssert("save stored none", () => freestyle(plainId), () => Is.Zero);

            AddStep("make its first word freestyle", () =>
            {
                var content = map(null);
                var line = content.HitObjects[0].Line;

                content.HitObjects[0].Line = new LyricLine
                {
                    RawText = "&&&&& flame flame flame",
                    StartTime = line.StartTime,
                    EndTime = line.EndTime,
                    SingEndTime = line.SingEndTime,
                    Units = line.Units.Select((u, i) => new TimedUnit { Text = i == 0 ? "&&&&&" : u.Text, StartTime = u.StartTime, EndTime = u.EndTime, Source = u.Source }).ToList(),
                };

                content.BeatmapInfo = realm.Run(r => r.Find<BeatmapInfo>(plainId)!.Detach());
                beatmaps.Save(content.BeatmapInfo, content);
            });
            AddAssert("save stored one word in 48", () => freestyle(plainId), () => Is.EqualTo(100.0 / 48).Within(1e-9));
        }

        [Test]
        public void OldTotalsAreConvertedOnceByTheStartUpPass()
        {
            Guid old = Guid.Empty, recent = Guid.Empty;
            TestProcessor processor = null!;

            AddStep("a play from before the score weighting and one from after", () =>
            {
                plainId = save(map(null));
                old = add("2026.1003.1", 30000018);
                recent = add("2026.1224.0", LegacyScoreEncoder.LATEST_VERSION);
            });

            AddStep("run the background pass", () => Add(processor = new TestProcessor()));
            AddUntilStep("pass finished", () => processor.Finished);
            // 0.6 * 500000 + 0.8 * 500000 * 0.9^5
            AddAssert("the old one is converted", () => total(old), () => Is.EqualTo((536196L, LegacyScoreEncoder.LATEST_VERSION)));
            AddAssert("the recent one stays", () => total(recent), () => Is.EqualTo((500000L, LegacyScoreEncoder.LATEST_VERSION)));

            AddStep("run the background pass", () => Add(processor = new TestProcessor()));
            AddUntilStep("pass finished", () => processor.Finished);
            AddAssert("not converted again", () => total(old).total, () => Is.EqualTo(536196));

            Guid add(string client, int version) => realm.Write(r =>
            {
                var beatmap = r.Find<BeatmapInfo>(plainId)!;

                return r.Add(new ScoreInfo(beatmap, beatmap.Ruleset)
                {
                    ClientVersion = client,
                    TotalScoreVersion = version,
                    Accuracy = 0.9,
                    TotalScore = 500000,
                    TotalScoreWithoutMods = 500000,
                    StatisticsJson = JsonConvert.SerializeObject(new Dictionary<HitResult, int> { [HitResult.Great] = 100 }),
                    MaximumStatisticsJson = JsonConvert.SerializeObject(new Dictionary<HitResult, int> { [HitResult.Great] = 100 }),
                }).ID;
            });

            (long total, int version) total(Guid id) => realm.Run(r =>
            {
                r.Refresh();
                var s = r.Find<ScoreInfo>(id)!;
                return (s.TotalScore, s.TotalScoreVersion);
            });
        }

        /// <summary>
        /// A map with over 30 minutes of lyrics has no star rating. The author's work is saved all the same.
        /// </summary>
        [Test]
        public void MapTooLongToRateIsSaved()
        {
            AddStep("save a map with a line after 31 minutes", () =>
            {
                var content = map(null);
                var late = map(null).HitObjects[0];
                const double at = 31 * 60 * 1000;

                late.StartTime = at;
                late.LineIndex = content.HitObjects.Count;
                late.Line = new LyricLine
                {
                    RawText = late.Line.RawText,
                    StartTime = at,
                    EndTime = at + late.Line.EndTime,
                    SingEndTime = at + late.Line.SingEndTime,
                    Units = late.Line.Units.Select(u => new TimedUnit { Text = u.Text, StartTime = at + u.StartTime, EndTime = at + u.EndTime, Source = u.Source }).ToList(),
                };
                content.HitObjects.Add(late);
                plainId = save(content);
            });
            AddAssert("all lines are in the file", () => beatmaps.GetWorkingBeatmap(realm.Run(r => r.Find<BeatmapInfo>(plainId)!.Detach())).Beatmap.HitObjects.Count, () => Is.EqualTo(13));
            AddAssert("no star rating", () => realm.Run(r => r.Find<BeatmapInfo>(plainId)!.StarRating), () => Is.EqualTo(-1));
            AddAssert("its length is stored", () => realm.Run(r => r.Find<BeatmapInfo>(plainId)!.Length), () => Is.GreaterThan(30 * 60 * 1000));
        }

        private partial class TestProcessor : BackgroundDataStoreProcessor
        {
            public bool Finished => ProcessingTask.IsCompleted;

            // The processor skips its pass under NUnit (upstream osu! #38379), and this test is about that pass.
            protected override bool SkipProcessing => false;

            protected override int TimeToSleepDuringGameplay => 100;
        }

        private class NotPlaying : ILocalUserPlayInfo
        {
            public Bindable<LocalUserPlayingState> PlayingState { get; } = new Bindable<LocalUserPlayingState>(LocalUserPlayingState.NotPlaying);

            IBindable<LocalUserPlayingState> ILocalUserPlayInfo.PlayingState => PlayingState;
        }

        private Guid save(TypeBeatBeatmap content)
        {
            var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var working = beatmaps.CreateNew(ruleset, api.LocalUser.Value);

            content.BeatmapInfo = working.BeatmapInfo;
            beatmaps.Save(working.BeatmapInfo, content);

            return working.BeatmapInfo.ID;
        }

        private double freestyle(Guid id) => realm.Run(r => r.Find<BeatmapInfo>(id)!.FreestylePercentage);

        private double average(Guid id) => realm.Run(r => r.Find<BeatmapInfo>(id)!.AverageWpm);

        private (double wpm, bool drop) stored(Guid id) => realm.Run(r =>
        {
            var b = r.Find<BeatmapInfo>(id)!;
            return (b.TargetWpm, b.HasIntroBeatdrop);
        });

        private static TypeBeatBeatmap map(double? beatdrop)
        {
            var beatmap = new TypeBeatBeatmap
            {
                BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo },
                IntroBeatdropTime = beatdrop,
            };

            for (int i = 0; i < 12; i++)
            {
                double at = i * 2000;
                var units = new List<TimedUnit>();

                for (int w = 0; w < 4; w++)
                    units.Add(new TimedUnit { Text = "flame", StartTime = at + w * 400, EndTime = at + (w + 1) * 400, Source = TimingSource.Explicit });

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = at,
                    Granularity = TimingGranularity.Word,
                    LineIndex = i,
                    Line = new LyricLine
                    {
                        RawText = string.Join(' ', units.Select(u => u.Text)),
                        StartTime = at,
                        EndTime = at + 1800,
                        SingEndTime = at + 1800,
                        Units = units,
                    },
                });
            }

            return beatmap;
        }
    }
}
