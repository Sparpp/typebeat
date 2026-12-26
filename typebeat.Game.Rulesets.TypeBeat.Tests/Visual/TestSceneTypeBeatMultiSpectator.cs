// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Tests.Visual.OnlinePlay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Spectate;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.HUD;
using Account = typebeat.Game.Rulesets.TypeBeat.Tests.Visual.TestSceneTypeBeatSpectator.Account;
using MatchType = typebeat.Game.Online.Rooms.MatchType;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Watching a room's match: the multi-spectator screen shows a type!beat playfield per player, and each one ends with
    /// exactly the judgements and the score a straight playback of that player's complete replay gives. Each player is
    /// watched from the session's first frame, as in solo spectating (<see cref="TestSceneTypeBeatSpectator"/>), so the
    /// streams are sent only once the screen is waiting for them, and in bundles that interleave the two players.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneTypeBeatMultiSpectator : MultiplayerTestScene
    {
        private const int beatmap_online_id = 951_754;

        private static readonly APIUser player_1 = new APIUser { Id = PLAYER_1_ID, Username = "First player" };
        private static readonly APIUser player_2 = new APIUser { Id = PLAYER_2_ID, Username = "Second player" };

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private BeatmapInfo beatmapInfo = null!;
        private WatchingScreen spectatorScreen = null!;
        private MultiplayerRoomUser[] players = Array.Empty<MultiplayerRoomUser>();

        // The two players play the map differently: the first types every line, with a rejected wrong key and half of
        // line 1 left for its seal to miss; the second leaves a word on each of the first two lines untyped.
        private readonly Dictionary<int, Func<IEnumerable<LegacyReplayFrame>>> streams = new Dictionary<int, Func<IEnumerable<LegacyReplayFrame>>>
        {
            [PLAYER_1_ID] = TestSceneTypeBeatSpectator.stream,
            [PLAYER_2_ID] = TestSceneTypeBeatSpectator.pausedStream,
        };

        private readonly Dictionary<int, Account> straight = new Dictionary<int, Account>();

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("save the map", () => beatmapInfo = saveMap());
            AddStep("set the map", () =>
            {
                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmapInfo);
                Ruleset.Value = beatmapInfo.Ruleset;
            });
        }

        /// <summary>
        /// The watcher is in the room before either player's first keystroke, so both streams arrive live.
        /// </summary>
        [Test]
        public void TestEachPlayfieldReachesItsPlayersScore() => watchTheMatch(bundlesBeforeWatching: 0);

        /// <summary>
        /// The watcher opens the screen with most of both plays already sent: the server replays each session's backlog
        /// first, and the rest follows live.
        /// </summary>
        [Test]
        public void TestALateWatcherSeesEachPlayersScore() => watchTheMatch(bundlesBeforeWatching: 3);

        /// <summary>
        /// Each player's results are shown once the map's storyboard has ended, which here is after the last lyrics.
        /// </summary>
        [Test]
        public void TestResultsShowAfterAStoryboardThatOutlastsTheLyrics()
        {
            AddStep("give the map a storyboard", () =>
            {
                realm.Write(r =>
                {
                    var metadata = r.Find<BeatmapInfo>(beatmapInfo.ID)!.Metadata;
                    metadata.Artist = "Artist";
                    metadata.Title = "Title";
                });

                string filename = $"Artist - Title ({beatmapInfo.Metadata.Author.Username}).osb".GetValidFilename();

                beatmaps.AddFile(beatmapInfo.BeatmapSet!, new MemoryStream(Encoding.UTF8.GetBytes("[Events]\nSample,8500,0,\"outro.wav\",100\n")), filename);

                beatmapInfo = realm.Run(r => r.Find<BeatmapInfo>(beatmapInfo.ID)!.Detach());
                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmapInfo, true);
            });
            AddAssert("which outlasts the lyrics", () => beatmaps.GetWorkingBeatmap(beatmapInfo).Storyboard.LatestEventTime, () => Is.EqualTo(8500));
            AddStep("show storyboards", () => config.SetValue(OsuSetting.ShowStoryboard, true));

            watchTheMatch(bundlesBeforeWatching: 0);

            AddUntilStep("both players' results are shown", () => spectatorScreen.ChildrenOfType<MultiSpectatorResultsScreen>().Count(), () => Is.EqualTo(2));
        }

        /// <summary>
        /// Once the match is over, the leaderboard still tells the players who finished from the one who quit.
        /// </summary>
        [Test]
        public void TestOnlyAPlayerWhoQuitIsShownAsQuit()
        {
            watchTheMatch(bundlesBeforeWatching: 0);

            AddStep("one player goes back to the room", () => MultiplayerClient.ChangeUserState(PLAYER_1_ID, MultiplayerUserState.Idle));
            AddStep("the other finishes and has results", () =>
            {
                MultiplayerClient.ChangeUserState(PLAYER_2_ID, MultiplayerUserState.FinishedPlay);
                MultiplayerClient.ChangeUserState(PLAYER_2_ID, MultiplayerUserState.Results);
            });
            AddUntilStep("neither is playing", () => !MultiplayerClient.CurrentMatchPlayingUserIds.Any());

            AddUntilStep("both are on the leaderboard", () => leaderboardScores().Length, () => Is.EqualTo(2));
            AddAssert("only the first is shown as quit", () => leaderboardScores().Where(s => s.HasQuit.Value).Select(s => s.User!.OnlineID), () => Is.EqualTo(new[] { PLAYER_1_ID }));
        }

        /// <summary>
        /// The screen of a room's next match opens while the players are still known to have passed the last one, as something else
        /// (here the test) is still watching them.
        /// </summary>
        [Test]
        public void TestTheNextMatchIsWatchedToo()
        {
            AddStep("watch both players elsewhere", watchBothPlayers);
            watchTheMatch(bundlesBeforeWatching: 0);
            leaveTheScreen();
            AddAssert("both are known to have passed", () => new[] { PLAYER_1_ID, PLAYER_2_ID }.All(id => SpectatorClient.WatchedUserStates[id].State == SpectatedUserState.Passed));

            loadTheScreen();
            AddWaitStep("give the screen time to react", 5);
            AddStep("both players start the next match", startBothPlayers);
            watchBothPlays(bundlesBeforeWatching: 0);
        }

        /// <summary>
        /// The screen ends its own watches of the players and nobody else's, those of players who finished included.
        /// </summary>
        [Test]
        public void TestLeavingAFinishedMatchEndsNoOtherWatch()
        {
            AddStep("watch both players elsewhere", watchBothPlayers);
            watchTheMatch(bundlesBeforeWatching: 0);

            AddStep("both players have results", () =>
            {
                MultiplayerClient.ChangeUserState(PLAYER_1_ID, MultiplayerUserState.Results);
                MultiplayerClient.ChangeUserState(PLAYER_2_ID, MultiplayerUserState.Results);
            });
            AddUntilStep("neither is playing", () => !MultiplayerClient.CurrentMatchPlayingUserIds.Any());
            leaveTheScreen();

            AddAssert("both players are still watched", () => new[] { PLAYER_1_ID, PLAYER_2_ID }.All(id => SpectatorClient.WatchedUserStates.ContainsKey(id)));
        }

        private void watchBothPlayers()
        {
            SpectatorClient.WatchUser(PLAYER_1_ID);
            SpectatorClient.WatchUser(PLAYER_2_ID);
        }

        private DrawableGameplayLeaderboardScore[] leaderboardScores() => spectatorScreen.ChildrenOfType<DrawableGameplayLeaderboardScore>().ToArray();

        private void watchTheMatch(int bundlesBeforeWatching)
        {
            playStraight(PLAYER_1_ID, streams[PLAYER_1_ID]);
            playStraight(PLAYER_2_ID, streams[PLAYER_2_ID]);
            AddAssert("the two plays score differently", () => straight[PLAYER_1_ID].TotalScore, () => Is.Not.EqualTo(straight[PLAYER_2_ID].TotalScore));

            AddStep("join a room on the map", () => JoinRoom(new Room
            {
                Name = "Watched room",
                Type = MatchType.HeadToHead,
                Playlist = [new PlaylistItem(beatmapInfo) { RulesetID = beatmapInfo.Ruleset.OnlineID }]
            }));
            WaitForJoined();

            AddStep("both players start playing", () =>
            {
                players = new[] { player_1, player_2 }.Select(u => MultiplayerClient.AddUser(new MultiplayerRoomUser(u.Id) { User = u }, true)).ToArray();
                startBothPlayers();
            });

            var bundles = streams.ToDictionary(s => s.Key, s => s.Value().Chunk(4).ToArray());

            for (int i = 0; i < bundlesBeforeWatching; i++)
                sendBundles(bundles, i);

            loadTheScreen();
            watchBothPlays(bundlesBeforeWatching);
        }

        private void startBothPlayers()
        {
            foreach (var player in players)
                SpectatorClient.SendStartPlay(player.UserID, beatmap_online_id);
        }

        private void loadTheScreen()
        {
            AddStep("load the multi-spectator screen", () => LoadScreen(spectatorScreen = new WatchingScreen(MultiplayerClient.ClientAPIRoom!, players)));
            AddUntilStep("screen loaded", () => spectatorScreen.IsLoaded);
        }

        private void leaveTheScreen()
        {
            AddStep("leave the screen", () => spectatorScreen.Exit());
            AddUntilStep("the screen is gone", () => spectatorScreen.Disposed);
            AddWaitStep("let its watches end", 3);
        }

        /// <summary>
        /// Sends the rest of both plays, whose start has been sent, and compares what is watched with the complete replays.
        /// </summary>
        private void watchBothPlays(int bundlesBeforeWatching)
        {
            var bundles = streams.ToDictionary(s => s.Key, s => s.Value().Chunk(4).ToArray());

            if (bundlesBeforeWatching == 0)
            {
                AddWaitStep("give the screen time to react", 5);
                AddAssert("no player before the streams open", () => spectatorScreen.ChildrenOfType<MultiSpectatorPlayer>().Any(), () => Is.False);
            }

            for (int i = bundlesBeforeWatching; i < bundles.Values.Max(b => b.Length); i++)
                sendBundles(bundles, i);

            AddUntilStep("both players loaded", () => spectatorScreen.AllPlayersLoaded && spectatorScreen.ChildrenOfType<MultiSpectatorPlayer>().Count() == 2);
            AddAssert("both are type!beat playfields", () => spectatorScreen.ChildrenOfType<MultiSpectatorPlayer>().All(p => p.ChildrenOfType<TypeBeatPlayfield>().Count() == 1));
            AddAssert("both are judged under the recorded header, not the watcher's settings", () => spectatorScreen.ChildrenOfType<MultiSpectatorPlayer>()
                                                                                                                       .All(p => !engineOf(p).AllowWrongInput));

            AddStep("both players pass", () =>
            {
                SpectatorClient.SendEndPlay(PLAYER_1_ID, SpectatedUserState.Passed);
                SpectatorClient.SendEndPlay(PLAYER_2_ID, SpectatedUserState.Passed);
            });

            foreach (int userId in new[] { PLAYER_1_ID, PLAYER_2_ID })
            {
                Account spectated = null!;

                AddUntilStep($"player {userId}'s play completed", () =>
                {
                    var player = playerOf(userId);

                    if (player?.GameplayState.HasCompleted != true)
                        return false;

                    spectated = Account.Of(engineOf(player), player.GameplayState.ScoreProcessor);
                    return true;
                });

                AddAssert($"player {userId}: same judgements, cell by cell", () => spectated.Cells, () => Is.EqualTo(straight[userId].Cells));
                AddAssert($"player {userId}: same statistics", () => spectated.Statistics, () => Is.EqualTo(straight[userId].Statistics));
                AddAssert($"player {userId}: same total score", () => spectated.TotalScore, () => Is.EqualTo(straight[userId].TotalScore));
                AddAssert($"player {userId}: same accuracy", () => spectated.Accuracy, () => Is.EqualTo(straight[userId].Accuracy));
                AddAssert($"player {userId}: same max combo", () => spectated.MaxCombo, () => Is.EqualTo(straight[userId].MaxCombo));
                AddAssert($"player {userId}: same mistypes", () => spectated.Mistypes, () => Is.EqualTo(straight[userId].Mistypes));
            }
        }

        private void sendBundles(Dictionary<int, LegacyReplayFrame[][]> bundles, int index) => AddStep($"send bundle {index + 1} of each stream", () =>
        {
            foreach ((int userId, var userBundles) in bundles)
            {
                if (index < userBundles.Length)
                    SpectatorClient.SendFrames(userId, userBundles[index]);
            }
        });

        private MultiSpectatorPlayer? playerOf(int userId)
            => spectatorScreen.ChildrenOfType<PlayerArea>().SingleOrDefault(a => a.UserId == userId)?.ChildrenOfType<MultiSpectatorPlayer>().SingleOrDefault();

        private static Gameplay.TypingEngine engineOf(Player player) => player.ChildrenOfType<TypeBeatPlayfield>().Single().Engine;

        /// <summary>
        /// The complete replay played back straight, the reference the watched play is compared to.
        /// </summary>
        private void playStraight(int userId, Func<IEnumerable<LegacyReplayFrame>> frames)
        {
            ReplayPlayer replayPlayer = null!;

            AddStep($"play player {userId}'s complete replay straight", () =>
            {
                var score = new Score
                {
                    ScoreInfo = new ScoreInfo { BeatmapInfo = beatmapInfo, Ruleset = beatmapInfo.Ruleset, User = userId == PLAYER_1_ID ? player_1 : player_2, Mods = Array.Empty<Mod>() },
                    Replay = new Replay { Frames = frames().Select(TestSceneTypeBeatSpectator.fromLegacy).Cast<Rulesets.Replays.ReplayFrame>().ToList() },
                };

                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmapInfo);
                LoadScreen(replayPlayer = new ReplayPlayer(score, new PlayerConfiguration { ShowResults = false }));
            });

            // Loading alone can take most of one step's time limit on a busy machine, so it is waited for on its own.
            AddUntilStep("straight playback loaded", () => replayPlayer.IsLoaded);
            AddUntilStep("straight playback completed", () =>
            {
                if (!replayPlayer.GameplayState.HasCompleted)
                    return false;

                straight[userId] = Account.Of(engineOf(replayPlayer), replayPlayer.GameplayState.ScoreProcessor);
                return true;
            });

            AddStep("exit straight playback", () => replayPlayer.Exit());
            AddUntilStep("straight playback exited", () => Stack.CurrentScreen == null);
        }

        private BeatmapInfo saveMap()
        {
            var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var working = beatmaps.CreateNew(ruleset, API.LocalUser.Value);

            var content = new TypeBeatBeatmap { BeatmapInfo = working.BeatmapInfo };

            TestSceneTypeBeatSpectator.addLine(content, 0, ("ab", 500, 900), ("cd", 1000, 1400));
            TestSceneTypeBeatSpectator.addLine(content, 1, ("ef", 2500, 2900), ("gh", 3000, 3400));
            TestSceneTypeBeatSpectator.addLine(content, 2, ("ij", 4500, 4900), ("kl", 5000, 5400));

            beatmaps.Save(working.BeatmapInfo, content);

            Guid id = working.BeatmapInfo.ID;

            realm.Write(r =>
            {
                // A map with this online id left by an earlier test would make the lookup ambiguous.
                foreach (var stale in r.All<BeatmapInfo>().Where(b => b.OnlineID == beatmap_online_id).ToList())
                    stale.OnlineID = -1;

                r.Find<BeatmapInfo>(id)!.OnlineID = beatmap_online_id;
            });

            return realm.Run(r => r.Find<BeatmapInfo>(id)!.Detach());
        }

        private partial class WatchingScreen : MultiSpectatorScreen
        {
            public bool Disposed { get; private set; }

            public WatchingScreen(Room room, MultiplayerRoomUser[] users)
                : base(room, users)
            {
            }

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);
                Disposed = true;
            }
        }
    }
}
