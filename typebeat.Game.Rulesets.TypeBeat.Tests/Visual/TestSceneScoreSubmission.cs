// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Online.Solo;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Ranking;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A finished play is on this computer before the server is asked to take it and holds what the server answered afterwards.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneScoreSubmission : PlayerTestScene
    {
        private const long online_id = 4321;

        protected override bool HasCustomSteps => true;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new TestPlayer(false, true);

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private ScoreManager scores { get; set; } = null!;

        private DummyAPIAccess api => (DummyAPIAccess)API;

        private readonly List<SubmitSoloScoreRequest> sent = new List<SubmitSoloScoreRequest>();
        private Guid beatmapId;

        [Test]
        public void ThePlayIsStoredBeforeTheServerAnswers()
        {
            play(_ => { });

            AddUntilStep("stored", () => stored().Count, () => Is.EqualTo(1));
            AddAssert("with its replay, without an online id", () => stored().Single().OnlineID <= 0 && replayOnlineId() <= 0);
            AddAssert("the results wait for the answer", () => Stack.CurrentScreen, () => Is.InstanceOf<Player>());

            AddStep("the server answers", () => succeed(sent.Single()));
            assertRecorded();
        }

        [Test]
        public void APlayLeftJustAsItEndsIsStoredWithTheAnswer()
        {
            start(_ => { });
            finish();
            AddUntilStep("it counts as passed", () => Player.GameplayState.HasPassed);
            AddStep("retry at once", () => Player.Restart(true));

            AddUntilStep("play sent", () => sent.Count == 1);
            AddUntilStep("stored", () => stored().Count, () => Is.EqualTo(1));
            AddStep("the server answers", () => succeed(sent.Single()));
            assertStoredWithTheAnswer();
        }

        [Test]
        public void AQuitPlayIsSentButNotStored()
        {
            start(succeed);
            AddStep("quit", () => Stack.Exit());

            AddUntilStep("play sent", () => sent.Count == 1);
            AddWaitStep("wait", 10);
            AddAssert("not stored", () => stored(), () => Is.Empty);
        }

        [Test]
        public void ARefusedPlayStaysStored()
        {
            play(r => r.TriggerFailure(new APIException("invalid token", null, HttpStatusCode.UnprocessableEntity)));

            AddUntilStep("results shown", () => Stack.CurrentScreen is ResultsScreen);
            AddAssert("stored once, without an online id", () => stored().Single().OnlineID, () => Is.LessThanOrEqualTo(0));
            AddWaitStep("wait", 10);
            AddAssert("sent once", () => sent.Count, () => Is.EqualTo(1));
        }

        private void assertStoredWithTheAnswer()
        {
            AddUntilStep("stored with the online id", () => stored().Single().OnlineID, () => Is.EqualTo(online_id));
            AddAssert("and the pp", () => stored().Single().PP, () => Is.EqualTo(12.5));
            AddAssert("in the replay too", () => replayOnlineId(), () => Is.EqualTo(online_id));
        }

        private void assertRecorded()
        {
            assertStoredWithTheAnswer();
            AddUntilStep("results shown", () => Stack.CurrentScreen is ResultsScreen);
            AddAssert("they know it", () => ((ResultsScreen)Stack.CurrentScreen).Score!.OnlineID, () => Is.EqualTo(online_id));
            AddAssert("and its file", () => ((ResultsScreen)Stack.CurrentScreen).Score!.Hash, () => Is.EqualTo(stored().Single().Hash));
        }

        private void play(Action<SubmitSoloScoreRequest> onSent)
        {
            start(onSent);
            finish();
            AddUntilStep("play sent", () => sent.Count > 0);
        }

        private void finish() => AddUntilStep("play over", () => Player.ScoreProcessor.HasCompleted.Value);

        private void start(Action<SubmitSoloScoreRequest> onSent)
        {
            AddStep("server", () =>
            {
                sent.Clear();
                api.HandleRequest = req =>
                {
                    switch (req)
                    {
                        case CreateSoloScoreRequest token:
                            token.TriggerSuccess(new APIScoreToken { ID = 5 });
                            return true;

                        case SubmitSoloScoreRequest submission:
                            sent.Add(submission);
                            onSent(submission);
                            return true;
                    }

                    return false;
                };
            });
            AddStep("load", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddUntilStep("line sung", () => Player.GameplayClockContainer.CurrentTime > 700);
            AddStep("type a", () => InputManager.Key(Key.A));
        }

        private static void succeed(SubmitSoloScoreRequest request) => request.TriggerSuccess(new MultiplayerScore { ID = online_id, Position = 3, PP = 12.5 });

        private List<ScoreInfo> stored() => realm.Run(r =>
        {
            r.Refresh();
            return r.All<ScoreInfo>().ToList().Where(s => s.BeatmapInfo?.ID == beatmapId).Select(s => s.Detach()).ToList();
        });

        private long replayOnlineId() => scores.GetScore(stored().Single())!.ScoreInfo.OnlineID;

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var line = new LyricLine
            {
                RawText = "a",
                StartTime = 500,
                EndTime = 3000,
                SingEndTime = 2500,
                Units = new[] { new TimedUnit { Text = "a", StartTime = 500, EndTime = 2500, Source = TimingSource.Explicit } },
            };

            var beatmap = new Beatmap { HitObjects = { new TypeBeatHitObject { StartTime = 500, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word } } };
            var info = beatmap.BeatmapInfo;

            info.Ruleset = ruleset;
            info.OnlineID = 77;
            info.MD5Hash = Guid.NewGuid().ToString("N");
            info.Hash = Guid.NewGuid().ToString("N");
            info.Status = BeatmapOnlineStatus.Ranked;
            beatmapId = info.ID;

            realm.Write(r =>
            {
                var set = new BeatmapSetInfo { Hash = Guid.NewGuid().ToString("N") };
                set.Beatmaps.Add(new BeatmapInfo(r.Find<RulesetInfo>(ruleset.ShortName)!, new BeatmapDifficulty(), new BeatmapMetadata { Artist = "a", Title = "t" })
                {
                    ID = info.ID,
                    OnlineID = info.OnlineID,
                    MD5Hash = info.MD5Hash,
                    Hash = info.Hash,
                    BeatmapSet = set,
                });
                r.Add(set);
            });

            return beatmap;
        }
    }
}
