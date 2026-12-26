// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Settings.Sections.Maintenance;
using typebeat.Game.Scoring;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Only one write to the database runs at a time, and the update thread writes too, so a write that waits for the server freezes the game.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneServerLookupsOutsideWrites : OsuTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private BeatmapDifficultyCache difficultyCache { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        private Guid setId;
        private ManualResetEventSlim asked = null!;
        private ManualResetEventSlim release = null!;
        private bool answered;
        private int userLookups;
        private Task work = null!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("a map and a slow server", () =>
            {
                asked = new ManualResetEventSlim();
                release = new ManualResetEventSlim();
                answered = false;
                userLookups = 0;

                realm.Write(r =>
                {
                    foreach (var other in r.All<BeatmapSetInfo>())
                        other.DeletePending = true;

                    var set = new BeatmapSetInfo { OnlineID = 7, Hash = Guid.NewGuid().ToString(), Status = BeatmapOnlineStatus.Ranked };
                    set.Beatmaps.Add(new BeatmapInfo(r.Find<RulesetInfo>("typebeat")!, new BeatmapDifficulty(), new BeatmapMetadata { Artist = "a", Title = "t" })
                    {
                        OnlineID = 9,
                        Hash = Guid.NewGuid().ToString(),
                        MD5Hash = Guid.NewGuid().ToString("N"),
                        BeatmapSet = set,
                    });
                    setId = r.Add(set).ID;
                });

                ((DummyAPIAccess)API).HandleRequest = req =>
                {
                    switch (req)
                    {
                        case GetBeatmapRequest get:
                            wait();
                            get.TriggerSuccess(new APIBeatmap { OnlineID = 9, OnlineBeatmapSetID = 7, Checksum = "newer", Status = BeatmapOnlineStatus.Ranked, LastUpdated = DateTimeOffset.Now });
                            return true;

                        case GetUserRequest:
                            userLookups++;
                            wait();
                            req.Fail(new WebException("timeout", WebExceptionStatus.Timeout));
                            return true;
                    }

                    return false;
                };
            });

            void wait()
            {
                asked.Set();
                // Bounded, so a write that waits for this fails the test instead of hanging it.
                release.Wait(5000);
                answered = true;
            }
        }

        [Test]
        public void ProcessingAMap()
        {
            AddStep("the server announces a new version", () => work = Task.Run(() =>
            {
                using var updater = new BeatmapUpdater(beatmaps, difficultyCache, API, LocalStorage);
                realm.Run(r => updater.Process(r.Find<BeatmapSetInfo>(setId)!, MetadataLookupScope.OnlineFirst));
            }));
            assertWritesGoThrough();
            AddAssert("the answer was written", () => onlineHash(), () => Is.EqualTo("newer"));
        }

        [Test]
        public void UpdateAllBeatmaps()
        {
            BeatmapSettings settings = null!;

            AddStep("open the settings", () => Child = settings = new BeatmapSettings());
            AddStep("check every map", () => work = (Task)typeof(BeatmapSettings).GetMethod("checkAll", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(settings, null)!);
            assertWritesGoThrough();
            AddAssert("the answer was written", () => onlineHash(), () => Is.EqualTo("newer"));
        }

        /// <summary>
        /// The server answers a few hundred lookups at once and refuses more until some time has passed.
        /// </summary>
        [Test]
        public void UpdateAllBeatmapsAsksAgainWhenTheServerRefuses()
        {
            BeatmapSettings settings = null!;
            int lookups = 0;

            AddStep("the server refuses the first lookup", () =>
            {
                lookups = 0;
                ((DummyAPIAccess)API).HandleRequest = req =>
                {
                    if (req is not GetBeatmapRequest get)
                        return false;

                    if (++lookups == 1)
                        get.Fail(new WebException("TooManyRequests"));
                    else
                        get.TriggerSuccess(new APIBeatmap { OnlineID = 9, OnlineBeatmapSetID = 7, Checksum = "newer", Status = BeatmapOnlineStatus.Ranked, LastUpdated = DateTimeOffset.Now });

                    return true;
                };
            });
            AddStep("open the settings", () => Child = settings = new BeatmapSettings());
            AddStep("check every map", () => work = (Task)typeof(BeatmapSettings).GetMethod("checkAll", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(settings, null)!);
            AddUntilStep("done", () => work.IsCompletedSuccessfully);
            AddAssert("asked again", () => lookups, () => Is.EqualTo(2));
            AddAssert("the answer was written", () => onlineHash(), () => Is.EqualTo("newer"));
        }

        [Test]
        public void ImportingTheirOwnPlay()
        {
            Guid id = Guid.Empty;

            AddStep("import a finished play", () =>
            {
                var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(setId)!.Detach()).Beatmaps[0];
                var score = new ScoreInfo(beatmap, beatmap.Ruleset) { User = API.LocalUser.Value, TotalScore = 5, Hash = Guid.NewGuid().ToString() };
                id = score.ID;
                work = Task.Run(() => new ScoreImporter(rulesets, () => beatmaps, LocalStorage, realm, API).ImportModel(score));
            });
            AddUntilStep("imported", () => work.IsCompletedSuccessfully);
            AddAssert("without asking who that is", () => userLookups, () => Is.Zero);
            AddAssert("under their name", () => realm.Run(r => r.Find<ScoreInfo>(id)!.RealmUser.Username), () => Is.EqualTo(API.LocalUser.Value.Username));
        }

        private void assertWritesGoThrough()
        {
            AddUntilStep("the server was asked", () => asked.IsSet);
            AddStep("write something else", () => realm.Write(r => r.Find<BeatmapSetInfo>(setId)!.IntroPoolInclusion = false));
            AddAssert("without waiting for the answer", () => answered, () => Is.False);
            AddStep("the server answers", () => release.Set());
            AddUntilStep("done", () => work.IsCompletedSuccessfully);
        }

        private string onlineHash() => realm.Run(r =>
        {
            r.Refresh();
            return r.Find<BeatmapSetInfo>(setId)!.Beatmaps[0].OnlineMD5Hash;
        });
    }
}
