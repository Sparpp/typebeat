// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio.Track;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The review copy in the running game: fetched as the package download through the API (performed, with its progress
    /// shown), opened through <see cref="BeatmapManager"/> like any imported map (chart, track and background), and timed
    /// with the reviewer's per-map offset by the beatmap clock even though it has no realm row.
    /// </summary>
    public partial class TestSceneReviewCopy : OsuTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private string directory = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("start from no copies", () =>
            {
                dummyApi.HandleRequest = null;
                storage.DeleteDirectory(ReviewCopyCache.DIRECTORY);
                directory = Path.Combine(Path.GetTempPath(), "typebeat-review-copy-scene-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
            });
        }

        [TearDownSteps]
        public void TearDownSteps()
        {
            AddStep("remove the packages", () =>
            {
                try { Directory.Delete(directory, true); } catch { }
            });
        }

        [Test]
        public void TestTheCopyOpensLikeAnyBeatmap()
        {
            string normal = Chart(NORMAL_ID, @"Normal", @"hullo");
            string hard = Chart(HARD_ID, @"Hard", @"goodbye");
            var listing = Listing(2, (NORMAL_ID, normal), (HARD_ID, hard));

            ReviewCopySource source = null!;
            TestDownload? download = null;
            ReviewCopy? copy = null;
            string package = null!;
            int setsBefore = 0;

            AddStep("serve the upload", () =>
            {
                package = Package(Path.Combine(directory, @"download.osz"), Media().Concat(new[] { (NORMAL_FILE, Bytes(normal)), (HARD_FILE, Bytes(hard)) }));
                download = null;
                copy = null;

                dummyApi.HandleRequest = request =>
                {
                    if (request is not TestDownload d)
                        return false;

                    download = d;
                    return true;
                };

                setsBefore = database.Run(r => r.All<BeatmapSetInfo>().Count());

                source = new ReviewCopySource(new ReviewCopyBuilder(database, storage, rulesets.GetRuleset), new ReviewCopyCache(storage), new TestFetcher(API),
                    (_, _) => Task.FromResult(listing), action => ((IAPIProvider)API).Schedule(action));
            });

            AddStep("ask for the copy", () => source.Ensure(listing, c => copy = c));
            AddUntilStep("the package is being downloaded", () => download != null && source.State.Value.Phase == ReviewCopyPhase.Fetching);
            AddStep("half of it arrives", () => download!.Report(0.5f));
            AddUntilStep("the progress shows", () => source.State.Value.Progress, () => Is.EqualTo(0.5f));
            AddStep("the rest arrives", () => download!.Finish(package));
            AddUntilStep("the copy is ready", () => copy != null);

            AddAssert("idle again", () => source.State.Value, () => Is.EqualTo(ReviewCopyState.IDLE));
            AddAssert("the download was read and deleted", () => File.Exists(package), () => Is.False);
            AddAssert("no set was added to realm", () => database.Run(r => r.All<BeatmapSetInfo>().Count()), () => Is.EqualTo(setsBefore));

            WorkingBeatmap working = null!;

            AddStep("open its first difficulty", () => working = beatmaps.GetWorkingBeatmap(copy!.Difficulties[0].BeatmapInfo));
            AddAssert("the copy's own difficulty", () => copy!.Holds(working.BeatmapInfo) && working.BeatmapInfo.OnlineID == NORMAL_ID);
            AddAssert("its chart decodes", () => working.Beatmap.HitObjects.OfType<TypeBeatHitObject>().Single().Line.RawText, () => Is.EqualTo(@"hullo world"));
            AddAssert("its track is the upload's audio", () => working.LoadTrack(), () => Is.Not.InstanceOf<TrackVirtual>());
            AddUntilStep("and loads", () => working.Track.IsLoaded && working.Track.Length > 0);
            AddAssert("its background loads", () => working.GetBackground(), () => Is.Not.Null);

            AddStep("open the other difficulty", () => working = beatmaps.GetWorkingBeatmap(copy!.Difficulties[1].BeatmapInfo));
            AddAssert("its chart decodes", () => working.Beatmap.HitObjects.OfType<TypeBeatHitObject>().Single().Line.RawText, () => Is.EqualTo(@"goodbye world"));

            AddStep("let go of the source", () => source.Dispose());
        }

        [Test]
        public void TestTheClockKeepsTheOffsetOfABeatmapNeverImported()
        {
            FramedBeatmapClock clock = null!;
            double baseline = 0;

            loadClock(() => withOffset(CreateWorkingBeatmap(Ruleset.Value), 0), c => clock = c);
            AddStep("note the other offsets", () => baseline = clock.TotalAppliedOffset);

            loadClock(() => withOffset(CreateWorkingBeatmap(Ruleset.Value), 40), c => clock = c);
            AddAssert("the beatmap's own offset applies", () => clock.TotalAppliedOffset, () => Is.EqualTo(baseline + 40));
        }

        [Test]
        public void TestTheClockStillFollowsRealmForAnImportedBeatmap()
        {
            FramedBeatmapClock clock = null!;
            double baseline = 0;
            BeatmapInfo stale = null!;

            loadClock(() => withOffset(CreateWorkingBeatmap(Ruleset.Value), 0), c => clock = c);
            AddStep("note the other offsets", () => baseline = clock.TotalAppliedOffset);

            AddStep("an imported beatmap, held from before its offset was set", () =>
            {
                // A row written directly: an import would also run the online metadata lookup.
                Guid id = Guid.Empty;

                database.Write(r =>
                {
                    var set = new BeatmapSetInfo();
                    var beatmap = new BeatmapInfo(r.Find<RulesetInfo>(@"typebeat")!, new BeatmapDifficulty(), new BeatmapMetadata()) { BeatmapSet = set };
                    set.Beatmaps.Add(beatmap);
                    r.Add(set);
                    id = beatmap.ID;
                });

                stale = database.Run(r => r.Find<BeatmapInfo>(id)!.Detach());
                database.Write(r => r.Find<BeatmapInfo>(id)!.UserSettings.Offset = 25);
            });

            loadClock(() =>
            {
                var beatmap = CreateBeatmap(Ruleset.Value);
                beatmap.BeatmapInfo = stale;
                return CreateWorkingBeatmap(beatmap);
            }, c => clock = c);

            AddAssert("the stored offset wins over the held one", () => clock.TotalAppliedOffset, () => Is.EqualTo(baseline + 25));

            AddStep("change it in realm", () => database.Write(r => r.Find<BeatmapInfo>(stale.ID)!.UserSettings.Offset = 60));
            AddUntilStep("the clock follows", () => clock.TotalAppliedOffset, () => Is.EqualTo(baseline + 60));

            AddStep("remove the row", () =>
            {
                Child = Empty();
                database.Write(r =>
                {
                    var beatmap = r.Find<BeatmapInfo>(stale.ID)!;
                    var set = beatmap.BeatmapSet!;

                    r.Remove(beatmap.Metadata);
                    r.Remove(beatmap);
                    r.Remove(set);
                });
            });
        }

        private void loadClock(Func<WorkingBeatmap> working, Action<FramedBeatmapClock> loaded)
        {
            FramedBeatmapClock clock = null!;

            AddStep("load a beatmap clock", () =>
            {
                Beatmap.Value = working();
                Child = clock = new FramedBeatmapClock(applyOffsets: true, requireDecoupling: true);
                loaded(clock);
            });
            AddUntilStep("clock loaded", () => clock.IsLoaded);
        }

        private static WorkingBeatmap withOffset(WorkingBeatmap working, double offset)
        {
            working.BeatmapInfo.UserSettings.Offset = offset;
            return working;
        }

        private class TestFetcher : PackageReviewCopyFetcher
        {
            public TestFetcher(IAPIProvider api)
                : base(api)
            {
            }

            protected override DownloadBeatmapSetRequest CreateRequest(long setId) => new TestDownload(setId);
        }

        private class TestDownload : DownloadBeatmapSetRequest
        {
            public TestDownload(long setId)
                : base(new APIBeatmapSet { OnlineID = (int)setId }, true)
            {
            }

            public void Report(float progress) => SetProgress(progress);

            public void Finish(string path) => TriggerSuccess(path);
        }
    }
}
