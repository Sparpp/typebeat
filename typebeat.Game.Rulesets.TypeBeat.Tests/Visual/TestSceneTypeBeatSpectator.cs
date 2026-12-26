// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Tests.Visual.Spectator;
using typebeat.Game.Users;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Solo spectating (backlog 521). A spectated stream GROWS while it is watched, where every other
    /// replay this ruleset plays is complete before playback starts, so the question each test here
    /// asks is the same one: does the watcher's engine end with exactly the judgements and the score
    /// a straight playback of the complete replay gives, however the stream arrived? The streams are
    /// fed through a <see cref="TestSpectatorClient"/> exactly as the hub delivers them, bundle by
    /// bundle, with the session's backlog first for a watcher who joins part-way.
    ///
    /// <para>Every bundle carries a statistics header for an EMPTY score, so a watcher that let a
    /// header reset its score processor (upstream's behaviour) would fail every comparison.</para>
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneTypeBeatSpectator : ScreenTestScene
    {
        private const int streaming_user_id = 2345;
        private const int beatmap_online_id = 951753;

        private readonly APIUser streamingUser = new APIUser { Id = streaming_user_id, Username = "Streaming user" };

        [Cached(typeof(SpectatorClient))]
        private readonly TestSpectatorClient spectatorClient = new TestSpectatorClient();

        [Cached(typeof(UserLookupCache))]
        private readonly TestUserLookupCache lookupCache = new TestUserLookupCache();

        /// <summary>The scene's own, so its lookups reach the scene's <see cref="DummyAPIAccess"/>.</summary>
        [Cached]
        private readonly BeatmapLookupCache beatmapLookupCache = new BeatmapLookupCache();

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private LyricFontManager fontManager { get; set; } = null!;

        private BeatmapInfo beatmapInfo = null!;

        private Account straight = null!;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Add(spectatorClient);
            Add(lookupCache);
            Add(beatmapLookupCache);
        }

        [SetUpSteps]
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
        /// The watcher is waiting before the player's first keystroke: the screen waits for the
        /// stream's first frame before it starts anything, and the player attaches the replay EMPTY
        /// and takes the session's CONFIG header from the log afterwards. Each bundle is sent only once
        /// the watcher has caught up with everything before it, so the stream runs dry at every bundle
        /// boundary and playback has to wait on it each time.
        /// </summary>
        [Test]
        public void TestStreamWatchedFromBeforeItsFirstFrame()
        {
            playStraight();

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();

            assertStillWaitingOnTheSpectatorScreen("nothing to start before the first frame");

            var bundles = stream().Chunk(3).ToArray();

            for (int i = 0; i < bundles.Length; i++)
            {
                var bundle = bundles[i];

                AddStep($"send bundle {i + 1} of {bundles.Length}", () => spectatorClient.SendFrames(streaming_user_id, bundle));

                // The header arrived after the replay was attached, and governs every tick from the
                // song's start, not only those after its own time (the first keystroke's).
                if (i == 0)
                {
                    waitForPlayer();
                    AddUntilStep("the header is primed ahead of its own time", () => !engine.AllowWrongInput && frameStableTime < bundle[0].Time);
                }

                AddUntilStep("watcher caught up with the stream", () => waitingOnFrames && frameStableTime >= bundle[^1].Time);
            }

            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// The watcher joins with most of the session already played: the server replays the whole
        /// backlog straight after the playing state, long before a player exists to take it, and the
        /// rest of the stream follows live.
        /// </summary>
        [Test]
        public void TestLateWatcherGetsTheBacklogFirst()
        {
            playStraight();

            var frames = stream().ToArray();
            int backlog = frames.Length - 4;

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays most of the map", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(backlog), bundleSize: 2));

            loadSpectatorScreen();
            waitForPlayer();

            AddAssert("the whole backlog was taken", () => spectatedReplay.Frames.Count, () => Is.EqualTo(backlog));
            AddAssert("from the session's first frame", () => ((TypeBeatReplayFrame)spectatedReplay.Frames[0]).IsConfig);

            AddUntilStep("watcher caught up with the backlog", () => waitingOnFrames && frameStableTime >= frames[backlog - 1].Time);
            AddStep("user plays the rest", () => spectatorClient.SendFrames(streaming_user_id, frames.Skip(backlog)));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// A stream that stops mid-line holds the watcher where it stopped. The song is paused at the
        /// newest frame, and the line it stopped in is NOT sealed, even though its end passes in real
        /// time while the watcher waits. A stream that stops altogether, ticks included, is a network
        /// delay: a player who merely stopped typing still streams ticks
        /// (<see cref="TestTicksCarryTheWatcherThroughATypingPause"/>), and judging a stalled stream as
        /// a pause would hand the watcher misses the player never took. When the rest arrives the play
        /// finishes exactly as a straight playback does.
        /// </summary>
        [Test]
        public void TestWaitingForFramesPausesRatherThanMisjudging()
        {
            playStraight();

            var frames = stream().ToArray();

            // The header, 'a' and 'b': the stream stops inside line 0, which seals at 2000.
            int sent = 4;
            double stall = frames[sent - 1].Time;

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(sent)));

            loadSpectatorScreen();
            waitForPlayer();

            // The replay handler stops the clock ON the newest frame (the key there is applied), and
            // the clock it reports may sit a sub-step past it, where the song was when it paused.
            double heldAt = 0;

            AddUntilStep("watcher holds at the newest frame", () => waitingOnFrames && frameStableTime >= stall);
            AddStep("note where it holds", () => heldAt = frameStableTime);
            AddAssert("within a sub-step of the newest frame", () => heldAt - stall, () => Is.LessThan(2 * ReplayEngineFeed.FRAME_MS));
            AddAssert("the newest key was applied", () => engine.Lines[0].Cells[1].State, () => Is.EqualTo(CellState.Correct));

            var realTime = new Stopwatch();
            AddStep("start the real-time stopwatch", () => realTime.Restart());
            AddUntilStep("line 0's end passes in real time", () => realTime.ElapsedMilliseconds > 2500);

            AddAssert("still waiting", () => waitingOnFrames);
            AddAssert("the clock did not move", () => frameStableTime, () => Is.EqualTo(heldAt));
            AddAssert("the song is paused", () => !gameplayClockContainer.IsRunning);
            AddAssert("line 0 is not sealed", () => engine.NextUnsealedLineIndex, () => Is.Zero);
            AddAssert("no cell was missed", () => engine.Lines.SelectMany(l => l.Cells).Any(c => c.State == CellState.Missed), () => Is.False);
            AddAssert("no miss was judged", () => player.GameplayState.ScoreProcessor.Statistics.GetValueOrDefault(HitResult.Miss), () => Is.Zero);

            AddStep("user plays the rest", () => spectatorClient.SendFrames(streaming_user_id, frames.Skip(sent)));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// A passed play goes on to the spectator results screen, which takes the watcher on to the user's
        /// next play by itself, as upstream's does. Where upstream's goes on the begin, this one waits for
        /// the next play's first frame, then goes at once, and that play is watched from it. The map
        /// finishes early, on its last keystroke, and the stream ticks on past it while the player's own
        /// results come up, so a watcher who kept up with the stream reaches the results before the play's
        /// end arrives (the player's client ends the session once the score is submitted); the session
        /// being watched is then still the user's latest and still in progress, and is not taken for their
        /// next play.
        /// </summary>
        [Test]
        public void TestTheResultsFollowTheUserIntoTheirNextPlay()
        {
            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, stream()));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            loadSpectatorScreen();

            // The session is over, and the server dropped its buffer, by the time this watcher arrives:
            // nothing to watch until the next play.
            AddWaitStep("give the screen time to react", 10);
            AddAssert("still on the spectator screen", () => Stack.CurrentScreen is SoloSpectatorScreen);

            // The recorder's next tick after the last keystroke (at 5300).
            var tick = new TypeBeatReplayFrame(5300 + TypeBeatReplayRecorder.STREAM_TICK_INTERVAL_MS, TypeBeatReplayFrame.STREAM_TICK).ToLegacy(new TypeBeatBeatmap());

            AddStep("user starts another play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the whole map, and the stream ticks on", () => spectatorClient.SendFrames(streaming_user_id, stream().Append(tick)));
            waitForPlayer();
            waitForResults();

            AddWaitStep("give the screens time to react", 10);
            AddAssert("the results stay up while the watched play is still the user's latest", () => Stack.CurrentScreen is SpectatorResultsScreen);

            SpectatorResultsScreen? results = null;

            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            AddStep("user starts another play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));

            AddWaitStep("give the screens time to react", 10);
            AddAssert("the results stay up until that play's first frame", () => Stack.CurrentScreen is SpectatorResultsScreen);
            AddStep("note the results", () => results = (SpectatorResultsScreen)Stack.CurrentScreen);

            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, stream().Take(4)));
            assertLeftAtOnce(() => results);
            waitForNextPlayer();
            AddAssert("the next play is watched from its first frame", () => ((TypeBeatReplayFrame)spectatedReplay.Frames[0]).IsConfig);
            AddAssert("all of it", () => spectatedReplay.Frames.Count, () => Is.EqualTo(4));
        }

        /// <summary>
        /// A watcher plays from the song's start, so one who joined late is still behind when the user
        /// passes and begins their next play. The watch is not cut short: the watcher finishes the play
        /// exactly as a straight playback does and sees its results, and the next play's stored score
        /// never reaches it. The next play has sent nothing yet when the watcher gets to the results, so
        /// they stay up; once its stream opens, it is watched from its own first frame.
        /// </summary>
        /// <param name="storedWhileBehind">
        /// A later play is stored while the watcher is still in this one (this play was stored too, and
        /// the results must present that score), or only once the watcher is on the results (this play
        /// was never stored, and the results must not present the later one as it). What the stored
        /// score is gated on is which session is the user's latest when its id arrives, not that
        /// session's frames, so the next play stands in for the later one before it has sent any.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void TestALateWatcherFinishesThePlayTheUserMovedOnFrom(bool storedWhileBehind)
        {
            const long stored_score_id = 4243;
            const long next_score_id = 4244;

            playStraight();

            var frames = stream().ToArray();
            int sent = 4;

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(sent)));

            loadSpectatorScreen();
            waitForPlayer();

            AddUntilStep("watcher holds at the newest frame", () => waitingOnFrames && frameStableTime >= frames[sent - 1].Time);

            AddStep("the user finishes, and begins their next play while the watcher is behind", () =>
            {
                spectatorClient.SendFrames(streaming_user_id, frames.Skip(sent));

                if (storedWhileBehind)
                    ((ISpectatorClient)spectatorClient).UserScoreProcessed(streaming_user_id, stored_score_id);

                spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed);

                spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id);

                if (storedWhileBehind)
                    ((ISpectatorClient)spectatorClient).UserScoreProcessed(streaming_user_id, next_score_id);
            });

            assertSameAccountAsStraightPlayback();
            waitForResults();

            if (!storedWhileBehind)
                AddStep("the server stores a later play", () => ((ISpectatorClient)spectatorClient).UserScoreProcessed(streaming_user_id, next_score_id));

            AddWaitStep("give the screens time to react", 10);
            AddAssert("the results stay up while the next play has sent nothing", () => Stack.CurrentScreen is SpectatorResultsScreen);
            AddAssert(storedWhileBehind ? "presented as this play's stored score" : "not presented as the later play's",
                () => ((SpectatorResultsScreen)Stack.CurrentScreen).Score?.OnlineID, () => storedWhileBehind ? Is.EqualTo(stored_score_id) : Is.Not.EqualTo(next_score_id));

            AddStep("the next play's stream opens", () => spectatorClient.SendFrames(streaming_user_id, frames));
            waitForNextPlayer();
            AddAssert("the next play is watched from its first frame", () => ((TypeBeatReplayFrame)spectatedReplay.Frames[0]).IsConfig);
            AddAssert("all of it", () => spectatedReplay.Frames.Count, () => Is.EqualTo(frames.Length));

            AddStep("user passes the next play", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// A late watcher who is still behind when the user's next play has begun and streamed its
        /// first frames finishes the play and sees its results, and is taken straight on to that play,
        /// from its first frame, as soon as they are up.
        /// </summary>
        [Test]
        public void TestArrivingAtTheResultsWithTheNextPlayReadyFollowsItAtOnce()
        {
            playStraight();

            var frames = stream().ToArray();
            int sent = 4;
            SpectatorResultsScreen? results = null;

            ScreenChangedDelegate onPushed = (_, screen) => results ??= screen as SpectatorResultsScreen;

            AddStep("note the results being shown", () => Stack.ScreenPushed += onPushed);

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(sent)));

            loadSpectatorScreen();
            waitForPlayer();
            AddUntilStep("watcher holds at the newest frame", () => waitingOnFrames && frameStableTime >= frames[sent - 1].Time);

            AddStep("the user finishes, and streams their next play while the watcher is behind", () =>
            {
                spectatorClient.SendFrames(streaming_user_id, frames.Skip(sent));
                spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed);

                spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id);
                spectatorClient.SendFrames(streaming_user_id, frames);
            });

            assertSameAccountAsStraightPlayback();

            // The results are current from their push, but only look for the next play once loaded.
            AddUntilStep("the results are up", () => results?.IsLoaded == true);
            assertLeftAtOnce(() => results);

            waitForNextPlayer();
            AddAssert("the next play is watched from its first frame", () => ((TypeBeatReplayFrame)spectatedReplay.Frames[0]).IsConfig);
            AddAssert("all of it", () => spectatedReplay.Frames.Count, () => Is.EqualTo(frames.Length));

            AddStep("user passes the next play", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            assertSameAccountAsStraightPlayback();

            AddStep("stop noting", () => Stack.ScreenPushed -= onPushed);
        }

        /// <summary>
        /// The user's next play quits while a late watcher is still in the play before it: that end is
        /// the next play's, and the watch goes on to the end of its own. The next play is not followed
        /// from the results (it has ended, so there is nothing left to watch in it), and leaving them
        /// starts nothing.
        /// </summary>
        [Test]
        public void TestTheNextPlayQuittingLeavesTheWatchAlone()
        {
            playStraight();

            var frames = stream().ToArray();
            int sent = 4;

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(sent)));

            loadSpectatorScreen();
            waitForPlayer();
            AddUntilStep("watcher holds at the newest frame", () => waitingOnFrames && frameStableTime >= frames[sent - 1].Time);

            AddStep("the user finishes, then starts the next play and quits it, while the watcher is behind", () =>
            {
                spectatorClient.SendFrames(streaming_user_id, frames.Skip(sent));
                spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed);

                spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id);
                spectatorClient.SendFrames(streaming_user_id, stream().Take(sent));
                spectatorClient.SendEndPlay(streaming_user_id);
            });

            assertSameAccountAsStraightPlayback();
            waitForResults();

            AddWaitStep("give the screens time to react", 10);
            AddAssert("the results stay up", () => Stack.CurrentScreen is SpectatorResultsScreen);

            AddStep("leave the results", () => Stack.CurrentScreen.Exit());
            AddUntilStep("back on the spectator screen", () => Stack.CurrentScreen is SoloSpectatorScreen);
            assertStillWaitingOnTheSpectatorScreen("the next play ended");
        }

        /// <summary>
        /// The user's next play begins, delivers its first frames and ends all in one frame of the
        /// watcher's, as an early quit can (the player's client sends the frames it holds, then ends the
        /// session). The frames make the play ready for a moment, but it has ended by the time the results
        /// could leave for it, so they stay up rather than leave the watcher on a spectator screen that
        /// never starts it; the play after it, the user's latest, is followed once its stream opens.
        /// </summary>
        [Test]
        public void TestAPlayEndingAsItsFirstFramesArriveIsNotFollowedButTheNextIs()
        {
            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, stream()));
            waitForPlayer();
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            waitForResults();

            AddStep("user starts another play, plays the start and quits it, all at once", () =>
            {
                spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id);
                spectatorClient.SendFrames(streaming_user_id, stream().Take(4));
                spectatorClient.SendEndPlay(streaming_user_id);
            });

            AddWaitStep("give the screens time to react", 10);
            AddAssert("the results stay up", () => Stack.CurrentScreen is SpectatorResultsScreen);

            AddStep("user starts a third play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, stream().Take(4)));
            waitForNextPlayer();
            AddAssert("the third play is watched from its first frame", () => ((TypeBeatReplayFrame)spectatedReplay.Frames[0]).IsConfig);
            AddAssert("all of it", () => spectatedReplay.Frames.Count, () => Is.EqualTo(4));
        }

        /// <summary>
        /// The watcher's own connection drops part-way through a watch and comes back while the play
        /// goes on. The server answers the watch on the new connection with the session's playing state
        /// and its whole backlog, from the first frame, which used to restart the watch from the song's
        /// start. The watch carries on instead: the same player, every frame once (the ones sent while
        /// the watcher was disconnected included), and the play ends as a straight playback does.
        /// </summary>
        [Test]
        public void TestAWatcherWhoseConnectionBlipsWatchesOn()
        {
            playStraight();

            var frames = stream().ToArray();
            int sent = 4;
            int whileDisconnected = 4;

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(sent)));

            loadSpectatorScreen();
            waitForPlayer();

            SoloSpectatorPlayer watching = null!;
            AddStep("note the player", () => watching = player);
            AddUntilStep("watcher holds at the newest frame", () => waitingOnFrames && frameStableTime >= frames[sent - 1].Time);

            AddStep("the watcher's connection drops", () => ((IStatefulUserHubClient)spectatorClient).DisconnectRequested());
            AddUntilStep("disconnected", () => !spectatorClient.IsConnected.Value);
            AddStep("user plays on meanwhile", () => spectatorClient.SendFrames(streaming_user_id, frames.Skip(sent).Take(whileDisconnected)));

            AddStep("the connection comes back", () => spectatorClient.Reconnect());
            AddUntilStep("the watch has what was sent meanwhile", () => spectatedReplay.Frames.Count, () => Is.EqualTo(sent + whileDisconnected));

            AddWaitStep("give the screens time to react", 10);
            AddAssert("still the same player", () => Stack.CurrentScreen, () => Is.SameAs(watching));
            AddAssert("every frame once", () => spectatedReplay.Frames.Count, () => Is.EqualTo(sent + whileDisconnected));

            AddStep("user plays the rest", () => spectatorClient.SendFrames(streaming_user_id, frames.Skip(sent + whileDisconnected)));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// The watcher's connection drops, and while it is gone the play ends and the user begins
        /// another. What the server sends on the new connection is that other session, which differs
        /// from the watched one at its first frames: the play being watched can never be finished, so
        /// the watcher moves on to the new one and watches it from its start.
        /// </summary>
        [Test]
        public void TestAWatcherWhoseConnectionDropsAcrossTheNextPlayWatchesThatFromItsStart()
        {
            playStraight(pausedStream);

            var first = stream().Take(6).ToArray();

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, first));

            loadSpectatorScreen();
            waitForPlayer();
            AddUntilStep("watcher holds at the newest frame", () => waitingOnFrames && frameStableTime >= first[^1].Time);

            AddStep("the watcher's connection drops", () => ((IStatefulUserHubClient)spectatorClient).DisconnectRequested());
            AddUntilStep("disconnected", () => !spectatorClient.IsConnected.Value);

            AddStep("user quits, and plays again meanwhile", () =>
            {
                spectatorClient.SendEndPlay(streaming_user_id);
                spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id);
                spectatorClient.SendFrames(streaming_user_id, pausedStream());
            });

            AddStep("the connection comes back", () => spectatorClient.Reconnect());
            waitForNextPlayer();
            AddAssert("the new play is watched from its first frame", () => ((TypeBeatReplayFrame)spectatedReplay.Frames[0]).IsConfig);
            AddAssert("all of it, and nothing of the old one", () => spectatedReplay.Frames.Count, () => Is.EqualTo(pausedStream().Count()));

            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// The watcher's connection drops, and the play ends before it is back. The server has nothing to
        /// send for a play that is over, so the watch used to hold at its newest frame for good. It ends
        /// instead, and the user's next play is watched as any other.
        /// </summary>
        [TestCase(SpectatedUserState.Passed)]
        [TestCase(SpectatedUserState.Quit)]
        public void TestAPlayThatEndsWhileTheWatcherIsDisconnectedEndsTheWatch(SpectatedUserState how)
        {
            var first = stream().Take(6).ToArray();

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, first));

            loadSpectatorScreen();
            waitForPlayer();
            AddUntilStep("watcher holds at the newest frame", () => waitingOnFrames && frameStableTime >= first[^1].Time);

            AddStep("the watcher's connection drops", () => ((IStatefulUserHubClient)spectatorClient).DisconnectRequested());
            AddUntilStep("disconnected", () => !spectatorClient.IsConnected.Value);
            AddStep("the play ends meanwhile", () => spectatorClient.SendEndPlay(streaming_user_id, how));
            AddAssert("still in the player", () => Stack.CurrentScreen is SoloSpectatorPlayer);

            AddStep("the connection comes back", () => spectatorClient.Reconnect());
            AddUntilStep("back on the spectator screen", () => Stack.CurrentScreen is SoloSpectatorScreen);
            AddAssert("the user is not playing any more", () => spectatorClient.WatchedUserStates[streaming_user_id].State, () => Is.EqualTo(SpectatedUserState.Quit));

            AddStep("user starts another play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, first));
            waitForPlayer();
        }

        /// <summary>
        /// A bundle with no frames is not one the game sends, and has no time to place its statistics
        /// header at: the live score (the multiplayer leaderboard's) ignores it rather than throwing on
        /// the update thread, and follows the stream on.
        /// </summary>
        [Test]
        public void TestTheLiveScoreIgnoresABundleWithNoFrames()
        {
            SpectatorScoreProcessor processor = null!;

            AddStep("watch the user's live score", () =>
            {
                Add(processor = new SpectatorScoreProcessor(streaming_user_id));
                spectatorClient.WatchUser(streaming_user_id);
            });

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("a bundle with no frames arrives", () => ((ISpectatorClient)spectatorClient).UserSentFrames(streaming_user_id,
                new FrameDataBundle(new ScoreInfo { TotalScore = 1000 }, new ScoreProcessor(new TypeBeatRuleset()), Array.Empty<LegacyReplayFrame>())));
            AddWaitStep("give the score time to update", 5);

            AddStep("user plays on", () => spectatorClient.SendFramesFromUser(streaming_user_id, 10));
            AddUntilStep("the live score follows", () => processor.TotalScore.Value, () => Is.GreaterThan(0));

            AddStep("stop watching", () =>
            {
                spectatorClient.StopWatchingUser(streaming_user_id);
                Remove(processor, true);
            });
        }

        /// <summary>
        /// The play quitting part-way takes the watcher back to the spectator screen.
        /// </summary>
        [Test]
        public void TestQuitReturnsToTheSpectatorScreen()
        {
            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();

            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, stream().Take(4)));
            waitForPlayer();
            AddStep("user quits", () => spectatorClient.SendEndPlay(streaming_user_id));

            AddUntilStep("back on the spectator screen", () => Stack.CurrentScreen is SoloSpectatorScreen);
        }

        /// <summary>
        /// The server's view of a player whose connection dropped mid-play: the session ends as Quit,
        /// and the client resumes the stream on its next connection as a NEW session with the rest of
        /// the play, without the header and without the frames sent before the drop
        /// (<see cref="TestAPlayWhoseConnectionDropsStreamsOnAsANewSession"/>). The watcher does not
        /// play such a session at all, since it would judge the tail as if the song had started with
        /// it, and it keeps waiting for the user's next play, which it watches normally.
        /// </summary>
        [Test]
        public void TestAStreamPickedUpPartWayIsNotWatched()
        {
            playStraight();

            var frames = stream().ToArray();

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();

            AddStep("user plays the start of line 0", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(4)));
            waitForPlayer();

            AddStep("the user's connection drops", () => spectatorClient.SendEndPlay(streaming_user_id));
            AddUntilStep("back on the spectator screen", () => Stack.CurrentScreen is SoloSpectatorScreen);

            AddStep("the rest of the play arrives as a new session", () =>
            {
                spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id);
                spectatorClient.SendFrames(streaming_user_id, frames.Skip(4));
            });

            assertStillWaitingOnTheSpectatorScreen("a session without its header is not watched");

            AddStep("that session ends", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            AddStep("user starts the next play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, stream()));
            waitForPlayer();
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// The same part-way session as <see cref="TestAStreamPickedUpPartWayIsNotWatched"/>, arriving
        /// while the watcher is on the results of the play before it. The spectator screen would not
        /// start it, so the results do not follow it: they stay up, and the user's next play after it is
        /// followed as usual.
        /// </summary>
        [Test]
        public void TestTheResultsDoNotFollowAStreamPickedUpPartWay()
        {
            var frames = stream().ToArray();

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, frames));
            waitForPlayer();
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            waitForResults();

            AddStep("the rest of a play arrives as a new session", () =>
            {
                spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id);
                spectatorClient.SendFrames(streaming_user_id, frames.Skip(4));
            });

            AddWaitStep("give the screens time to react", 10);
            AddAssert("the results stay up", () => Stack.CurrentScreen is SpectatorResultsScreen);

            AddStep("that session ends", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            AddStep("user starts the next play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, frames.Take(4)));
            waitForNextPlayer();
            AddAssert("the next play is watched from its first frame", () => ((TypeBeatReplayFrame)spectatedReplay.Frames[0]).IsConfig);
            AddAssert("all of it", () => spectatedReplay.Frames.Count, () => Is.EqualTo(4));
        }

        /// <summary>
        /// The player's side of the same drop. The play's session is over on the server, so nothing
        /// queued for it is sent and nothing is collected while disconnected; on the next connection the
        /// play begins a NEW session with the same token and state and streams on from there, without
        /// the frames from before the drop (no solo watcher judges it,
        /// <see cref="TestAStreamPickedUpPartWayIsNotWatched"/>, but the multiplayer leaderboard reads
        /// its headers, and froze without them), and ending the play ends that session.
        /// </summary>
        [Test]
        public void TestAPlayWhoseConnectionDropsStreamsOnAsANewSession()
        {
            var received = new List<LegacyReplayFrame>();
            int began = 0;
            int ended = 0;

            Action<int, FrameDataBundle> onFrames = null!;
            Action<int, SpectatorState> onBegan = null!;
            Action<int, SpectatorState> onEnded = null!;

            GameplayState state = null!;

            // The test client loops the local user's own stream straight back to them, so what it
            // receives is what the server would be sent.
            AddStep("listen to the local user's stream", () =>
            {
                int local = API.LocalUser.Value.Id;

                spectatorClient.OnNewFrames += onFrames = (user, bundle) =>
                {
                    if (user == local) received.AddRange(bundle.Frames);
                };
                spectatorClient.OnUserBeganPlaying += onBegan = (user, _) =>
                {
                    if (user == local) began++;
                };
                spectatorClient.OnUserFinishedPlaying += onEnded = (user, _) =>
                {
                    if (user == local) ended++;
                };
            });

            AddStep("begin playing", () =>
            {
                state = localGameplayState(out var score);
                spectatorClient.BeginPlaying(null, state, score);

                foreach (var frame in stream().Take(3).Select(fromLegacy))
                    spectatorClient.HandleFrame(frame);
            });

            AddUntilStep("the start of the play was streamed", () => received, () => Has.Count.EqualTo(3));

            AddStep("the connection drops", () => ((IStatefulUserHubClient)spectatorClient).DisconnectRequested());
            AddUntilStep("disconnected", () => !spectatorClient.IsConnected.Value);
            AddUntilStep("not streaming", () => !spectatorClient.IsStreaming);

            AddStep("the play goes on while disconnected", () => spectatorClient.HandleFrame(new TypeBeatReplayFrame(700, 'b')));
            AddWaitStep("give the client time to send", 10);

            AddStep("the connection comes back", () => spectatorClient.Reconnect());
            AddUntilStep("connected", () => spectatorClient.IsConnected.Value);
            AddUntilStep("streaming again", () => spectatorClient.IsStreaming);
            AddAssert("the play was begun again", () => began, () => Is.EqualTo(2));

            AddStep("the play goes on", () => spectatorClient.HandleFrame(new TypeBeatReplayFrame(950, ' ')));
            AddUntilStep("streamed in the new session", () => received, () => Has.Count.EqualTo(4));

            AddAssert("only what was played after the connection came back", () => received.Skip(3).Select(f => $"{(char)(f.MouseX ?? 0)}@{f.Time}"),
                () => Is.EqualTo(new[] { " @950" }));

            AddStep("the play ends", () => spectatorClient.EndPlaying(null, state));
            AddUntilStep("the new session was ended", () => ended, () => Is.EqualTo(1));

            AddWaitStep("give the client time to send", 10);
            AddAssert("nothing else was streamed", () => received, () => Has.Count.EqualTo(4));
            AddAssert("no longer streaming", () => spectatorClient.IsStreaming, () => Is.False);

            AddStep("stop listening", () =>
            {
                spectatorClient.OnNewFrames -= onFrames;
                spectatorClient.OnUserBeganPlaying -= onBegan;
                spectatorClient.OnUserFinishedPlaying -= onEnded;
            });
        }

        /// <summary>
        /// A play begun while the connection is away is streamed from when it is back, like one it dropped
        /// under (<see cref="TestAPlayWhoseConnectionDropsStreamsOnAsANewSession"/>).
        /// </summary>
        [Test]
        public void TestAPlayBegunWhileDisconnectedIsStreamedOnceConnected()
        {
            var (own, stream) = addOwnClient();
            GameplayState state = null!;

            AddStep("the connection drops", () => ((IStatefulUserHubClient)own()).DisconnectRequested());
            AddUntilStep("disconnected", () => !own().IsConnected.Value);
            AddStep("begin playing", () =>
            {
                state = localGameplayState(out var score);
                own().BeginPlaying(null, state, score);
            });
            AddWaitStep("give the client time to react", 5);
            AddAssert("not streaming", () => !own().IsStreaming);
            AddStep("play while disconnected", () => own().HandleFrame(new TypeBeatReplayFrame(700, 'a')));

            AddStep("the connection comes back", () => own().Reconnect());
            AddUntilStep("streaming", () => own().IsStreaming);
            AddStep("the play goes on", () => own().HandleFrame(new TypeBeatReplayFrame(950, 'b')));
            AddUntilStep("streamed from there", () => stream, () => Is.EqualTo(new[] { "began", "b@950" }));

            AddStep("the play ends", () => own().EndPlaying(null, state));
            AddUntilStep("its session was ended", () => stream, () => Is.EqualTo(new[] { "began", "b@950", "ended" }));
        }

        /// <summary>
        /// The begin of a play whose connection drops during the call fails late, once the play is being
        /// streamed again on the next connection: that failure is of the old connection and stops nothing.
        /// </summary>
        [Test]
        public void TestALateFailureToBeginDoesNotStopAResumedStream()
        {
            var (own, stream) = addOwnClient();
            var answer = new TaskCompletionSource<bool>();

            AddStep("begin playing, without an answer yet", () =>
            {
                var state = localGameplayState(out var score);
                own().BeginAnswer = answer.Task;
                own().BeginPlaying(null, state, score);
            });
            AddUntilStep("the server was asked", () => own().BeginAnswer == null);

            AddStep("the connection drops", () => ((IStatefulUserHubClient)own()).DisconnectRequested());
            AddUntilStep("not streaming", () => !own().IsStreaming);
            AddStep("the connection comes back", () => own().Reconnect());
            AddUntilStep("streaming again", () => own().IsStreaming);

            AddStep("the first begin fails", () => answer.SetResult(false));
            AddWaitStep("give the client time to react", 10);
            AddStep("the play goes on", () => own().HandleFrame(new TypeBeatReplayFrame(950, 'b')));
            AddUntilStep("still streamed", () => stream, () => Is.EqualTo(new[] { "began", "b@950" }));
        }

        /// <summary>
        /// A play the server itself refused is not begun again when the connection drops and comes back.
        /// </summary>
        [Test]
        public void TestARefusedPlayIsNotBegunAgain()
        {
            var (own, stream) = addOwnClient();

            AddStep("begin playing, and be refused", () =>
            {
                var state = localGameplayState(out var score);
                own().BeginAnswer = Task.FromResult(false);
                own().BeginPlaying(null, state, score);
            });
            AddUntilStep("not streaming", () => own().BeginAnswer == null && !own().IsStreaming);

            AddStep("the connection drops", () => ((IStatefulUserHubClient)own()).DisconnectRequested());
            AddUntilStep("disconnected", () => !own().IsConnected.Value);
            AddWaitStep("give the client time to react", 5);
            AddStep("the connection comes back", () => own().Reconnect());
            AddWaitStep("give the client time to react", 10);
            AddAssert("nothing was begun", () => stream, () => Is.Empty);
        }

        /// <summary>
        /// A play begun while the last one still waits for its score to be submitted is streamed as any other: the last one is ended
        /// by then, and its own end, which comes late, does not touch the new one.
        /// </summary>
        [Test]
        public void TestAPlayBegunBeforeTheLastOneEndedIsStreamed()
        {
            var (own, stream) = addOwnClient();
            GameplayState first = null!;
            GameplayState second = null!;

            AddStep("play the first", () =>
            {
                first = localGameplayState(out var score);
                own().BeginPlaying(null, first, score);
                own().HandleFrame(new TypeBeatReplayFrame(700, 'a'));
            });
            AddStep("begin the second", () =>
            {
                second = localGameplayState(out var score);
                own().BeginPlaying(null, second, score);
                own().HandleFrame(new TypeBeatReplayFrame(600, 'b'));
            });
            AddUntilStep("the first was ended and the second is streamed", () => stream, () => Is.EqualTo(new[] { "began", "a@700", "ended", "began", "b@600" }));

            AddStep("the first ends late", () => own().EndPlaying(null, first));
            AddStep("the second goes on", () => own().HandleFrame(new TypeBeatReplayFrame(950, 'c')));
            AddUntilStep("still streamed", () => stream, () => Is.EqualTo(new[] { "began", "a@700", "ended", "began", "b@600", "c@950" }));

            AddStep("the second ends", () => own().EndPlaying(null, second));
            AddUntilStep("its session was ended", () => stream, () => Is.EqualTo(new[] { "began", "a@700", "ended", "began", "b@600", "c@950", "ended" }));
        }

        /// <summary>
        /// Adds a spectator client whose begins the test can answer, and collects what the server would be sent of the
        /// local user's plays (the test client loops it back).
        /// </summary>
        private (Func<AnsweringSpectatorClient> Client, List<string> Stream) addOwnClient()
        {
            AnsweringSpectatorClient own = null!;
            var stream = new List<string>();

            AddStep("add a client", () =>
            {
                Add(own = new AnsweringSpectatorClient());
                own.OnUserBeganPlaying += (_, _) => stream.Add("began");
                own.OnNewFrames += (_, bundle) => stream.AddRange(bundle.Frames.Select(f => $"{(char)(f.MouseX ?? 0)}@{f.Time}"));
                own.OnUserFinishedPlaying += (_, _) => stream.Add("ended");
            });
            AddUntilStep("loaded", () => own.IsLoaded);

            return (() => own, stream);
        }

        private partial class AnsweringSpectatorClient : TestSpectatorClient
        {
            /// <summary>The answer to the next begin, in place of beginning it.</summary>
            public Task<bool>? BeginAnswer;

            protected override Task<bool> BeginPlayingInternal(long? scoreToken, SpectatorState state)
            {
                // As the game's client does.
                if (!IsConnected.Value)
                    return Task.FromResult(false);

                if (BeginAnswer is not Task<bool> answer)
                    return base.BeginPlayingInternal(scoreToken, state);

                BeginAnswer = null;
                return answer;
            }
        }

        /// <summary>
        /// A bundle never holds more than 31 frames, however fast they come: the client sends its pending
        /// frames as soon as there are more than <c>max_pending_frames</c> (30) of them. typebeat-web keeps a
        /// live play's bundles for late watchers only while each holds at most that many (its
        /// SpectatorRegistry.MAX_BUNDLE_FRAMES): a bigger bundle is still relayed, but the server stops keeping
        /// the play's backlog, and anyone who starts watching later is no longer caught up from the song's
        /// start. So the two change together.
        /// </summary>
        [Test]
        public void TestABundleHoldsAtMostThirtyOneFrames()
        {
            var bundleSizes = new List<int>();
            Action<int, FrameDataBundle> onFrames = null!;
            GameplayState state = null!;

            // The test client loops the local user's own stream straight back to them, one call per bundle.
            AddStep("listen to the local user's stream", () =>
            {
                int local = API.LocalUser.Value.Id;

                spectatorClient.OnNewFrames += onFrames = (user, bundle) =>
                {
                    if (user == local) bundleSizes.Add(bundle.Frames.Count);
                };
            });

            AddStep("seventy keystrokes in one update", () =>
            {
                state = localGameplayState(out var score);
                spectatorClient.BeginPlaying(null, state, score);

                for (int i = 0; i < 70; i++)
                    spectatorClient.HandleFrame(new TypeBeatReplayFrame(1000 + i * 10, (char)('a' + i % 26)));
            });

            AddUntilStep("every frame was streamed", () => bundleSizes.Sum(), () => Is.EqualTo(70));
            AddAssert("the largest bundle holds 31 frames, as typebeat-web's MAX_BUNDLE_FRAMES expects", () => bundleSizes.Max(), () => Is.EqualTo(31));

            AddStep("the play ends", () => spectatorClient.EndPlaying(null, state));
            AddStep("stop listening", () => spectatorClient.OnNewFrames -= onFrames);
        }

        /// <summary>
        /// The recorder records a frame only for a keystroke, so it STREAMS a tick (and never records
        /// one) whenever the stream has gone <see cref="TypeBeatReplayRecorder.STREAM_TICK_INTERVAL_MS"/>
        /// without a frame, stamped <see cref="TypeBeatReplayRecorder.STREAM_TICK_LAG_MS"/> behind the
        /// play. The stream has a header of its own ahead of the first key, so that there are ticks from the start.
        /// </summary>
        [Test]
        public void TestTheRecorderStreamsTicksWhileThePlayerIsNotTyping()
        {
            var received = new List<LegacyReplayFrame>();
            Action<int, FrameDataBundle> onFrames = null!;

            var clock = new ManualClock();
            Container host = null!;
            TypeBeatReplayRecorder recorder = null!;
            Score recorded = null!;
            GameplayState state = null!;

            AddStep("listen to the local user's stream", () =>
            {
                int local = API.LocalUser.Value.Id;

                spectatorClient.OnNewFrames += onFrames = (user, bundle) =>
                {
                    if (user == local) received.AddRange(bundle.Frames);
                };
            });

            AddStep("begin playing with a recorder", () =>
            {
                state = localGameplayState(out recorded);
                spectatorClient.BeginPlaying(null, state, recorded);

                clock.CurrentTime = 0;

                Add(host = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(clock),
                    Child = recorder = new TypeBeatReplayRecorder(recorded, engineFor(state.Beatmap)),
                });
            });

            AddUntilStep("streaming", () => recorder.IsLoaded && spectatorClient.IsStreaming);

            advanceTo(clock, 10, "the header, once the song runs");
            advanceTo(clock, 509, "no tick within the interval of the header");
            advanceTo(clock, 510, "a tick at 260");
            AddAssert("nothing is recorded yet", () => recorded.Replay.Frames, () => Is.Empty);

            AddStep("type 'a' at 500", () => recorder.RecordInput('a', 500));

            advanceTo(clock, 999, "no tick within the interval of the newest frame");
            advanceTo(clock, 1000, "a tick at 750");
            advanceTo(clock, 1249, "no second tick within the interval of the first");

            AddStep("type 'b' at 1250", () => recorder.RecordInput('b', 1250));

            advanceTo(clock, 1750, "a tick at 1500");

            AddStep("end the play", () => spectatorClient.EndPlaying(null, state));

            AddUntilStep("the whole stream arrived", () => received, () => Has.Count.EqualTo(11));

            AddAssert("the stream: the header, the keys, and a tick in each pause", () => received.Select(describe),
                () => Is.EqualTo(new[]
                {
                    "CONFIG@10", "CONFIG_EXTENDED@10", "CONFIG_THIRD@10", "TICK@260",
                    "CONFIG@500", "CONFIG_EXTENDED@500", "CONFIG_THIRD@500", "a@500", "TICK@750", "b@1250", "TICK@1500"
                }));

            AddAssert("the recorded replay has no tick", () => recorded.Replay.Frames.OfType<TypeBeatReplayFrame>().Select(f => describe(f.ToLegacy(state.Beatmap))),
                () => Is.EqualTo(new[] { "CONFIG@500", "CONFIG_EXTENDED@500", "CONFIG_THIRD@500", "a@500", "b@1250" }));

            AddStep("clean up", () =>
            {
                spectatorClient.OnNewFrames -= onFrames;
                Remove(host, true);
            });

            static string describe(LegacyReplayFrame frame) => (char)(int)frame.MouseX! switch
            {
                TypeBeatReplayFrame.CONFIG => $"CONFIG@{frame.Time}",
                TypeBeatReplayFrame.CONFIG_EXTENDED => $"CONFIG_EXTENDED@{frame.Time}",
                TypeBeatReplayFrame.CONFIG_THIRD => $"CONFIG_THIRD@{frame.Time}",
                TypeBeatReplayFrame.STREAM_TICK => $"TICK@{frame.Time}",
                char c => $"{c}@{frame.Time}",
            };
        }

        /// <summary>
        /// The same for a stream that opens ahead of the first key: the watcher starts at once and is carried through the
        /// intro, and the header that comes with the first key changes nothing.
        /// </summary>
        [Test]
        public void TestTheIntroIsWatchedBeforeTheFirstKey()
        {
            var keys = pausedStream().ToArray();
            double firstKey = keys[0].Time;
            var intro = keys.Take(2).Select(f => new LegacyReplayFrame(0, f.MouseX, f.MouseY, f.ButtonState))
                            .Concat(new[] { 250d, 500, 750 }.Where(t => t <= firstKey).Select(t => new TypeBeatReplayFrame(t, TypeBeatReplayFrame.STREAM_TICK).ToLegacy(new TypeBeatBeatmap())))
                            .ToArray();

            playStraight(pausedStream);

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();

            AddStep("nothing typed yet", () => spectatorClient.SendFrames(streaming_user_id, intro));
            waitForPlayer();
            AddUntilStep("the watcher is in the intro", () => waitingOnFrames && frameStableTime >= intro.Last().Time);

            AddStep("user plays", () => spectatorClient.SendFrames(streaming_user_id, keys));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// The watcher's half of the tick: a player who stops typing (here for the whole of line 0's
        /// second word, past its seal) still streams ticks, so the watcher's song plays on through the
        /// pause, line 0 seals on time with the misses the player took, and the result is a straight
        /// playback's exactly (a tick changes nothing in the engine).
        /// </summary>
        [Test]
        public void TestTicksCarryTheWatcherThroughATypingPause()
        {
            var keys = pausedStream().ToArray();
            var ticks = new[] { 1200d, 1450, 1700, 1950, 2200, 2450 }.Select(t => new TypeBeatReplayFrame(t, TypeBeatReplayFrame.STREAM_TICK).ToLegacy(new TypeBeatBeatmap()));

            // The header, 'a', 'b' and the space, then the pause.
            var beforePause = keys.Take(5).Concat(ticks).ToArray();

            playStraight(pausedStream);

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();

            AddStep("user plays line 0's first word, then pauses", () => spectatorClient.SendFrames(streaming_user_id, beforePause));
            waitForPlayer();

            AddUntilStep("the watcher plays on through the pause", () => waitingOnFrames && frameStableTime >= 2450);
            AddAssert("line 0 sealed on time", () => engine.NextUnsealedLineIndex, () => Is.GreaterThan(0));
            AddAssert("with the misses the player took", () => engine.Lines[0].Cells.Count(c => c.State == CellState.Missed), () => Is.EqualTo(2));

            AddStep("user plays the rest", () => spectatorClient.SendFrames(streaming_user_id, keys.Skip(5)));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// The server's id for the stored play (UserScoreProcessed, sent while the player's submission
        /// is stored) is what the spectator results screen presents the replayed score as, whether it
        /// arrived while the watcher was still behind the play or only once the watcher had finished.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestResultsPresentTheStoredScore(bool storedAfterTheWatcherFinished)
        {
            const long stored_score_id = 4242;

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, stream()));
            waitForPlayer();

            if (!storedAfterTheWatcherFinished)
                AddStep("the server stores the play", () => ((ISpectatorClient)spectatorClient).UserScoreProcessed(streaming_user_id, stored_score_id));

            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            AddUntilStep("spectator results shown", () => Stack.CurrentScreen is SpectatorResultsScreen);

            if (storedAfterTheWatcherFinished)
                AddStep("the server stores the play", () => ((ISpectatorClient)spectatorClient).UserScoreProcessed(streaming_user_id, stored_score_id));

            AddUntilStep("presented as the stored score", () => ((SpectatorResultsScreen)Stack.CurrentScreen).Score?.OnlineID, () => Is.EqualTo(stored_score_id));
        }

        /// <summary>
        /// A local copy that differs from the server's (outdated or locally modified) would re-judge
        /// the player's keystrokes against other lyrics or timing, so it is not watched on: the
        /// screen keeps waiting and offers the update instead. A copy that matches is watched.
        /// </summary>
        [TestCase(true, 951754)]
        [TestCase(false, 951755)]
        public void TestTheLocalCopyMustMatchTheServers(bool outdated, int onlineId)
        {
            BeatmapInfo copy = null!;

            AddStep("save a copy of the map", () => copy = saveMap(onlineId));
            AddStep("the server knows the map", () => ((DummyAPIAccess)API).HandleRequest = request =>
            {
                if (request is not GetBeatmapsRequest lookup || !lookup.BeatmapIds.Contains(onlineId))
                    return false;

                lookup.TriggerSuccess(new GetBeatmapsResponse
                {
                    Beatmaps = new List<APIBeatmap> { new APIBeatmap { OnlineID = onlineId, Checksum = outdated ? "a newer version" : copy.MD5Hash } },
                });

                return true;
            });

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, onlineId));
            loadSpectatorScreen();
            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, stream().Take(4)));

            if (outdated)
            {
                assertStillWaitingOnTheSpectatorScreen("the outdated copy is not watched on");
                AddUntilStep("the update is offered", () => ((Drawable)Stack.CurrentScreen).ChildrenOfType<RoundedButton>()
                                                                 .Any(b => b.Text.ToString() == WebCommonStrings.ButtonsUpdate.ToString() && b.Alpha > 0));
            }
            else
                waitForPlayer();

            AddStep("user quits", () => spectatorClient.SendEndPlay(streaming_user_id));
            AddStep("forget the server", () => ((DummyAPIAccess)API).HandleRequest = null);
        }

        /// <summary>
        /// The mapper updates the map after this client has already looked it up once (an earlier watch,
        /// a room): the local copy is held to the version the server has now, not to the one it had then.
        /// </summary>
        [TestCase(true, 951761)]
        [TestCase(false, 951762)]
        public void TestTheLocalCopyMustMatchAMapUpdatedSinceItWasLookedUp(bool localCopyUpdatedToo, int onlineId)
        {
            BeatmapInfo copy = null!;
            string serverChecksum = null!;
            bool lookedUp = false;

            AddStep("save a copy of the map", () => copy = saveMap(onlineId));
            AddStep("the server has the version before the update", () =>
            {
                serverChecksum = localCopyUpdatedToo ? "the version before the update" : copy.MD5Hash;

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not GetBeatmapsRequest lookup || !lookup.BeatmapIds.Contains(onlineId))
                        return false;

                    lookup.TriggerSuccess(new GetBeatmapsResponse
                    {
                        Beatmaps = new List<APIBeatmap> { new APIBeatmap { OnlineID = onlineId, Checksum = serverChecksum } },
                    });

                    return true;
                };
            });

            AddStep("look the map up", () => beatmapLookupCache.GetBeatmapAsync(onlineId).ContinueWith(_ => lookedUp = true));
            AddUntilStep("looked up", () => lookedUp);
            AddStep("the mapper updates it", () => serverChecksum = localCopyUpdatedToo ? copy.MD5Hash : "the version after the update");

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, onlineId));
            loadSpectatorScreen();
            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, stream().Take(4)));

            if (localCopyUpdatedToo)
                waitForPlayer();
            else
                assertStillWaitingOnTheSpectatorScreen("the outdated copy is not watched on");

            AddStep("user quits", () => spectatorClient.SendEndPlay(streaming_user_id));
            AddStep("forget the server", () => ((DummyAPIAccess)API).HandleRequest = null);
        }

        /// <summary>
        /// The replay is attached EMPTY (nothing has arrived when the player loads it) and attached
        /// again once the first frames are taken, which is the only point at which the ruleset reads
        /// the header frames it configures itself from at attach time. A Japanese play's scoring
        /// (extended header bits 10 and 11: every romaji input graded) is configured there, so the
        /// watcher only scores like the player through the second attach.
        /// </summary>
        [Test]
        public void TestAJapanesePlayIsScoredUnderItsHeader()
        {
            var mods = new Mod[] { new TypeBeatModPolyglot() };

            AddStep("save a Japanese map", () => beatmapInfo = saveMap(beatmap_online_id, japanese: true));
            // The first look for an installed font that draws the lyric takes seconds, so it is not left to the timed load.
            AddStep("find a font for the lyric", () => fontManager.EnsureCoverage("月つき"));

            playStraight(japaneseStream, mods);

            AddAssert("the reference grades every romaji input", () => straight.Statistics, () => Does.Contain("Great=5"));

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id, mods.Select(m => new APIMod(m)).ToArray()));
            loadSpectatorScreen();
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, japaneseStream(), bundleSize: 2));
            waitForPlayer();
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            assertSameAccountAsStraightPlayback();
        }

        /// <summary>
        /// A Conductor (Puppeteer) run is stamped on the mod's wall axis, which the ruleset only
        /// recognises from the CONFIG frame at attach time, and only then derives back to track time.
        /// The replay is attached empty, so it is the second attach (once the first frames are taken)
        /// that turns the arriving stream into a live derivation: the watcher's clock and engine then
        /// play exactly the track-time frames the stored run derives to.
        /// </summary>
        [Test]
        public void TestAConductorPlayIsDerivedAsItArrives()
        {
            var mods = new Mod[] { new TypeBeatModPuppeteer() };

            IReadOnlyList<TypeBeatReplayFrame> whole = null!;

            AddStep("derive the stored run", () =>
            {
                var stored = new Replay { Frames = conductorStream().Select(fromLegacy).Cast<Rulesets.Replays.ReplayFrame>().ToList() };
                var playable = beatmaps.GetWorkingBeatmap(beatmapInfo).GetPlayableBeatmap(beatmapInfo.Ruleset, mods);

                whole = PuppeteerReplayTransform.Derive(playable, mods, stored);
            });

            AddAssert("the run's stamps are not its track times", () => whole.Zip(conductorStream()).Any(pair => Math.Abs(pair.First.Time - pair.Second.Time) > 100));

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id, mods.Select(m => new APIMod(m)).ToArray()));
            loadSpectatorScreen();
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, conductorStream(), bundleSize: 2));
            waitForPlayer();

            AddUntilStep("the watcher plays the run's track-time frames", () => playedFrames(), () => Is.EqualTo(whole.Select(f => $"{f.Character}@{f.Time}")));
            AddAssert("not complete while the stream is not", () => spectatedReplay.HasReceivedAllFrames, () => Is.False);

            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));
            AddUntilStep("complete once the stream is", () => spectatedReplay.HasReceivedAllFrames);

            IEnumerable<string> playedFrames() => spectatedReplay.Frames.OfType<TypeBeatReplayFrame>().Select(f => $"{f.Character}@{f.Time}");
        }

        /// <summary>
        /// The entry point: any other user's panel offers Spectate, online or not (the spectator screen
        /// waits for the user's next play), and the local user's own does not.
        /// </summary>
        [Test]
        public void TestUserPanelOffersSpectate()
        {
            UserListPanel other = null!;
            UserListPanel own = null!;

            Drawable panels = null!;

            AddStep("show two panels", () => Add(panels = new FillFlowContainerOfPanels(
                other = new UserListPanel(streamingUser),
                own = new UserListPanel(API.LocalUser.Value))));

            AddUntilStep("panels loaded", () => other.IsLoaded && own.IsLoaded);

            AddAssert("another user can be spectated", () => menuItems(other).Contains("Spectate"));
            AddAssert("the local user cannot", () => menuItems(own).Contains("Spectate"), () => Is.False);

            AddStep("remove the panels", () => Remove(panels, true));
        }

        /// <summary>
        /// Two identical keys stamped on the same millisecond (one text commit of a doubled letter)
        /// are two keystrokes. The spectator client's redundancy collapse used to compare their legacy
        /// conversions, which carry the character in MouseX and so look identical, and dropped the
        /// first: every watcher would have been one 'o' short of the stored replay.
        /// </summary>
        [Test]
        public void TestTwoIdenticalKeysOnOneMillisecondAreBothSent()
        {
            var received = new List<LegacyReplayFrame>();

            // The test client loops the local user's own stream straight back to them, so what it
            // receives is what a watcher would.
            AddStep("listen to the local user's stream", () =>
            {
                received.Clear();
                spectatorClient.OnNewFrames += (_, bundle) => received.AddRange(bundle.Frames);
            });

            AddStep("play two identical keys on one millisecond", () =>
            {
                var state = localGameplayState(out var score);

                spectatorClient.BeginPlaying(null, state, score);
                spectatorClient.HandleFrame(new TypeBeatReplayFrame(1000, 'o'));
                spectatorClient.HandleFrame(new TypeBeatReplayFrame(1000, 'o'));
                spectatorClient.EndPlaying(null, state);
            });

            AddUntilStep("both keystrokes arrived", () => received.Count(f => f.Time == 1000 && f.MouseX == 'o'), () => Is.EqualTo(2));
        }

        private static IEnumerable<string> menuItems(UserPanel panel) => panel.ContextMenuItems.OfType<OsuMenuItem>().Select(i => i.Text.Value.ToString());

        private partial class FillFlowContainerOfPanels : osu.Framework.Graphics.Containers.FillFlowContainer
        {
            public FillFlowContainerOfPanels(params Drawable[] panels)
            {
                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
                Direction = osu.Framework.Graphics.Containers.FillDirection.Vertical;
                Children = panels;
            }
        }

        // -----------------------------------------------------------------------------------------
        // The account comparison.
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Everything a play's result is made of: every cell's judgement (state, the character it
        /// holds, the delta it was graded on and the tier), and the score processor's account.
        /// </summary>
        internal sealed record Account(string Cells, string Statistics, long TotalScore, double Accuracy, int MaxCombo, int Mistypes, bool AllowWrongInput)
        {
            public static Account Of(TypingEngine engine, ScoreProcessor processor) => new Account(
                string.Join(" | ", engine.Lines.Select(l => string.Join(", ", l.Cells.Select(c => $"{c.Expected}:{c.State}:{c.TypedChar}:{c.JudgedDelta}:{c.JudgedTier}")))),
                string.Join(", ", processor.Statistics.Where(p => p.Value > 0).OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}")),
                processor.TotalScore.Value,
                processor.Accuracy.Value,
                processor.HighestCombo.Value,
                engine.Mistypes,
                engine.AllowWrongInput);
        }

        /// <summary>
        /// The complete replay (<see cref="stream"/> unless given) played back straight, under
        /// <paramref name="mods"/>, the reference every test compares to.
        /// </summary>
        private void playStraight(Func<IEnumerable<LegacyReplayFrame>>? frames = null, Mod[]? mods = null)
        {
            ReplayPlayer replayPlayer = null!;

            AddStep("play the complete replay straight", () =>
            {
                var score = new Score
                {
                    ScoreInfo = new ScoreInfo { BeatmapInfo = beatmapInfo, Ruleset = beatmapInfo.Ruleset, User = streamingUser, Mods = mods ?? Array.Empty<Mod>() },
                    Replay = new Replay { Frames = (frames ?? stream)().Select(fromLegacy).Cast<Rulesets.Replays.ReplayFrame>().ToList() },
                };

                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmapInfo);
                SelectedMods.Value = mods ?? Array.Empty<Mod>();

                LoadScreen(replayPlayer = new ReplayPlayer(score, new PlayerConfiguration { ShowResults = false }));
            });

            // Loading alone can take most of one step's time limit on a busy machine, so it is waited for on its own.
            AddUntilStep("straight playback loaded", () => replayPlayer.IsLoaded);
            AddUntilStep("straight playback completed", () =>
            {
                if (!replayPlayer.GameplayState.HasCompleted)
                    return false;

                straight = Account.Of(replayPlayer.ChildrenOfType<TypeBeatPlayfield>().Single().Engine, replayPlayer.GameplayState.ScoreProcessor);
                return true;
            });

            AddAssert("the reference judged under the recorded header", () => straight.AllowWrongInput, () => Is.False);

            if (frames == null)
                AddAssert("the reference has misses and a mistype", () => straight.Statistics.Contains("Miss") && straight.Mistypes == 1);

            AddStep("exit straight playback", () => replayPlayer.Exit());
            AddUntilStep("straight playback exited", () => Stack.CurrentScreen == null);
            AddStep("clear mods", () => SelectedMods.SetDefault());
        }

        private void assertSameAccountAsStraightPlayback()
        {
            Account spectated = null!;

            AddUntilStep("spectated play completed", () =>
            {
                if (!player.GameplayState.HasCompleted)
                    return false;

                spectated = Account.Of(engine, player.GameplayState.ScoreProcessor);
                return true;
            });

            AddAssert("same judgements, cell by cell", () => spectated.Cells, () => Is.EqualTo(straight.Cells));
            AddAssert("same statistics", () => spectated.Statistics, () => Is.EqualTo(straight.Statistics));
            AddAssert("same total score", () => spectated.TotalScore, () => Is.EqualTo(straight.TotalScore));
            AddAssert("same accuracy", () => spectated.Accuracy, () => Is.EqualTo(straight.Accuracy));
            AddAssert("same max combo", () => spectated.MaxCombo, () => Is.EqualTo(straight.MaxCombo));
            AddAssert("same mistypes", () => spectated.Mistypes, () => Is.EqualTo(straight.Mistypes));
            AddAssert("judged under the recorded header, not the watcher's settings", () => spectated.AllowWrongInput, () => Is.False);
        }

        // -----------------------------------------------------------------------------------------
        // Screen plumbing.
        // -----------------------------------------------------------------------------------------

        /// <summary>The spectator player, held from when it became current (it stays readable once results are pushed).</summary>
        private SoloSpectatorPlayer player = null!;

        private TypingEngine engine => player.ChildrenOfType<TypeBeatPlayfield>().Single().Engine;

        private Replay spectatedReplay => player.ChildrenOfType<DrawableRuleset>().Single().ReplayScore!.Replay;

        private IFrameStableClock frameStableClock => player.ChildrenOfType<DrawableRuleset>().Single().FrameStableClock;

        private bool waitingOnFrames => frameStableClock.WaitingOnFrames.Value;

        private double frameStableTime => frameStableClock.CurrentTime;

        private GameplayClockContainer gameplayClockContainer => player.ChildrenOfType<GameplayClockContainer>().Single();

        private void loadSpectatorScreen()
        {
            SoloSpectatorScreen screen = null!;

            AddStep("load the spectator screen", () => LoadScreen(screen = new SoloSpectatorScreen(streamingUser)));
            AddUntilStep("spectator screen loaded", () => screen.IsLoaded);
        }

        private void waitForPlayer() =>
            AddUntilStep("spectator player is current", () =>
            {
                if (Stack.CurrentScreen is not SoloSpectatorPlayer { IsLoaded: true } current)
                    return false;

                player = current;
                return true;
            });

        /// <summary>
        /// The spectator results screen is current and loaded (it is the current screen as soon as it is
        /// pushed, and only listens to the spectator client once loaded).
        /// </summary>
        private void waitForResults() =>
            AddUntilStep("spectator results shown", () => Stack.CurrentScreen is SpectatorResultsScreen { IsLoaded: true });

        /// <summary>The spectator player of a later play than the one <see cref="player"/> holds.</summary>
        private void waitForNextPlayer()
        {
            SoloSpectatorPlayer previous = null!;

            AddStep("note the current player", () => previous = player);
            AddUntilStep("the next spectator player is current", () =>
            {
                if (Stack.CurrentScreen is not SoloSpectatorPlayer { IsLoaded: true } current || current == previous)
                    return false;

                player = current;
                return true;
            });
        }

        /// <summary>
        /// The results have gone within a few frames of the next play becoming ready, as upstream's go on
        /// the begin: no dwell and no countdown. An assert after a short wait rather than a wait for the
        /// next player, which would let a dwell of up to ten seconds pass.
        /// </summary>
        private void assertLeftAtOnce(Func<SpectatorResultsScreen?> results)
        {
            AddWaitStep("give the screens a few frames", 3);
            AddAssert("the results have been left at once", () => results() is SpectatorResultsScreen shown && !shown.IsCurrentScreen());
        }

        private void assertStillWaitingOnTheSpectatorScreen(string why)
        {
            AddWaitStep("give the screen time to react", 10);
            AddAssert($"still on the spectator screen ({why})", () => Stack.CurrentScreen is SoloSpectatorScreen);
        }

        /// <summary>A gameplay state and score for the local user playing the saved map.</summary>
        private GameplayState localGameplayState(out Score score)
        {
            var working = beatmaps.GetWorkingBeatmap(beatmapInfo);
            var ruleset = new TypeBeatRuleset();
            var playable = working.GetPlayableBeatmap(ruleset.RulesetInfo);
            score = new Score { ScoreInfo = { BeatmapInfo = beatmapInfo, Ruleset = ruleset.RulesetInfo } };
            var processor = ruleset.CreateScoreProcessor();
            processor.ApplyBeatmap(playable);

            return new GameplayState(playable, ruleset, Array.Empty<Mod>(), score, processor);
        }

        private static TypingEngine engineFor(IBeatmap playable)
        {
            var lineObjects = playable.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex).ToList();

            return TypeBeatReplayScorer.CreateEngine(playable, lineObjects, Array.Empty<Mod>(), RateWindowRule.ScaledByRate);
        }

        private void advanceTo(ManualClock clock, double time, string why)
        {
            AddStep($"the play reaches {time} ({why})", () => clock.CurrentTime = time);
            AddWaitStep("let the recorder update", 3);
        }

        // -----------------------------------------------------------------------------------------
        // The map and the play.
        // -----------------------------------------------------------------------------------------

        internal static TypeBeatReplayFrame fromLegacy(LegacyReplayFrame legacy)
        {
            var frame = new TypeBeatReplayFrame();
            frame.FromLegacy(legacy, new TypeBeatBeatmap());
            frame.Time = legacy.Time;
            return frame;
        }

        /// <summary>
        /// The play, as the hub carries it. Both header frames come first at the first keystroke, as
        /// the recorder writes them, with the CONFIG frame disallowing wrong input (the watcher's own
        /// engine allows it, so a header that never reached the engine shows up as a different run).
        /// Line 0 is typed in full with a rejected wrong key in it; line 1 is half typed, so its seal
        /// misses the rest; line 2 is typed in full, which finishes the map early.
        /// </summary>
        internal static IEnumerable<LegacyReplayFrame> stream()
        {
            var beatmap = new TypeBeatBeatmap();

            var frames = new List<TypeBeatReplayFrame>
            {
                TypeBeatReplayFrame.CreateConfigFrame(520, false, syllableTiming: true, wrongInputOnWordGaps: true, strictSpaces: true, charTimedStretch: true, boundedRush: true,
                    firstCharTiming: true, backDatedSealBreak: true, losslessSkipReclaim: true, foldsDisplacedClaim: true, unhalvedHardRockWindows: true),
                TypeBeatReplayFrame.CreateExtendedConfigFrame(520, rushCapCostsAccuracy: true, inputEra2: true, authoredSyllablesOnly: true, earlyFinish: true, keyTimeJudgement: true,
                    bestRetypeJudgement: true, stacksDisplacedClaims: true),
                new TypeBeatReplayFrame(520, 'a'),
                new TypeBeatReplayFrame(700, 'b'),
                new TypeBeatReplayFrame(950, ' '),
                new TypeBeatReplayFrame(1010, 'c'),
                new TypeBeatReplayFrame(1100, 'x'),
                new TypeBeatReplayFrame(1300, 'd'),
                new TypeBeatReplayFrame(2600, 'e'),
                new TypeBeatReplayFrame(2950, 'f'),
                new TypeBeatReplayFrame(4500, 'i'),
                new TypeBeatReplayFrame(4600, 'j'),
                new TypeBeatReplayFrame(4900, ' '),
                new TypeBeatReplayFrame(5000, 'k'),
                new TypeBeatReplayFrame(5300, 'l'),
            };

            return frames.Select(f => f.ToLegacy(beatmap));
        }

        /// <summary>
        /// <see cref="stream"/>'s keys with line 0's second word and line 1's second word left
        /// untyped, and no mistype: the player stops typing from 950 to 2600, past line 0's seal.
        /// </summary>
        internal static IEnumerable<LegacyReplayFrame> pausedStream()
            => stream().Where(f => !(f.MouseX is 'c' or 'x' or 'd'));

        /// <summary>
        /// A romaji Japanese play of <see cref="saveMap"/>'s Japanese line, with the header of a live
        /// client: every input graded (extended bits 10 and 11), romaji input (bit 5).
        /// </summary>
        private static IEnumerable<LegacyReplayFrame> japaneseStream()
        {
            var beatmap = new TypeBeatBeatmap();

            var frames = new List<TypeBeatReplayFrame>
            {
                TypeBeatReplayFrame.CreateConfigFrame(1000, false, syllableTiming: true, wrongInputOnWordGaps: true, strictSpaces: true, charTimedStretch: true, boundedRush: true,
                    firstCharTiming: true, backDatedSealBreak: true, losslessSkipReclaim: true, foldsDisplacedClaim: true, unhalvedHardRockWindows: true),
                TypeBeatReplayFrame.CreateExtendedConfigFrame(1000, rushCapCostsAccuracy: true, inputEra2: true, authoredSyllablesOnly: true, earlyFinish: true, japaneseRomajiInput: true,
                    japaneseWordTiming: true, japaneseInputEra2: true, japaneseInputEra3: true, keyTimeJudgement: true, japaneseCharacterTiming: true, japaneseInputScoring: true,
                    bestRetypeJudgement: true, stacksDisplacedClaims: true),
                new TypeBeatReplayFrame(1000, 't'),
                new TypeBeatReplayFrame(1150, 's'),
                new TypeBeatReplayFrame(1300, 'u'),
                new TypeBeatReplayFrame(1450, 'k'),
                new TypeBeatReplayFrame(1600, 'i'),
            };

            return frames.Select(f => f.ToLegacy(beatmap));
        }

        /// <summary>
        /// A Conductor run, as the recorder stamps one: the CONFIG frame at the tape's anchor with
        /// bit 9 set, then every key on the mod's wall axis. The keys come well ahead of the song,
        /// so the tape runs at its ceiling and the track times differ from the stamps.
        /// </summary>
        private static IEnumerable<LegacyReplayFrame> conductorStream()
        {
            var beatmap = new TypeBeatBeatmap();

            var frames = new List<TypeBeatReplayFrame>
            {
                TypeBeatReplayFrame.CreateConfigFrame(0, false, syllableTiming: true, wrongInputOnWordGaps: true, strictSpaces: true, charTimedStretch: true, boundedRush: true,
                    firstCharTiming: true, wallClockFrames: true, backDatedSealBreak: true, losslessSkipReclaim: true, foldsDisplacedClaim: true, unhalvedHardRockWindows: true),
                TypeBeatReplayFrame.CreateExtendedConfigFrame(0, rushCapCostsAccuracy: true, inputEra2: true, authoredSyllablesOnly: true, earlyFinish: true, keyTimeJudgement: true,
                    bestRetypeJudgement: true, stacksDisplacedClaims: true),
                new TypeBeatReplayFrame(200, 'a'),
                new TypeBeatReplayFrame(300, 'b'),
                new TypeBeatReplayFrame(400, ' '),
                new TypeBeatReplayFrame(500, 'c'),
                new TypeBeatReplayFrame(600, 'd'),
                new TypeBeatReplayFrame(1500, 'e'),
                new TypeBeatReplayFrame(1600, 'f'),
                new TypeBeatReplayFrame(1700, ' '),
                new TypeBeatReplayFrame(1800, 'g'),
                new TypeBeatReplayFrame(1900, 'h'),
                new TypeBeatReplayFrame(3000, 'i'),
                new TypeBeatReplayFrame(3100, 'j'),
                new TypeBeatReplayFrame(3200, ' '),
                new TypeBeatReplayFrame(3300, 'k'),
                new TypeBeatReplayFrame(3400, 'l'),
            };

            return frames.Select(f => f.ToLegacy(beatmap));
        }

        private BeatmapInfo saveMap(int onlineId = beatmap_online_id, bool japanese = false)
        {
            var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var working = beatmaps.CreateNew(ruleset, API.LocalUser.Value);

            var content = new TypeBeatBeatmap { BeatmapInfo = working.BeatmapInfo };

            if (japanese)
            {
                working.BeatmapInfo.Metadata.Language = BeatmapLanguage.Japanese;

                content.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = 0,
                    Granularity = TimingGranularity.Word,
                    LineIndex = 0,
                    Line = new LyricLine
                    {
                        RawText = "tsuki", Original = "月", StartTime = 0, EndTime = 4000, SingEndTime = 3000,
                        Units = new[] { new TimedUnit { Text = "tsuki", Original = "月", StartTime = 1000, EndTime = 2000, Source = TimingSource.Explicit } },
                    },
                });
            }
            else
            {
                addLine(content, 0, ("ab", 500, 900), ("cd", 1000, 1400));
                addLine(content, 1, ("ef", 2500, 2900), ("gh", 3000, 3400));
                addLine(content, 2, ("ij", 4500, 4900), ("kl", 5000, 5400));
            }

            beatmaps.Save(working.BeatmapInfo, content);

            Guid id = working.BeatmapInfo.ID;

            realm.Write(r =>
            {
                // A map with this online id left by an earlier test would make the lookup ambiguous.
                foreach (var stale in r.All<BeatmapInfo>().Where(b => b.OnlineID == onlineId).ToList())
                    stale.OnlineID = -1;

                r.Find<BeatmapInfo>(id)!.OnlineID = onlineId;
            });

            return realm.Run(r => r.Find<BeatmapInfo>(id)!.Detach());
        }

        internal static void addLine(TypeBeatBeatmap beatmap, int index, params (string Text, double Start, double End)[] words)
        {
            double at = index * 2000;

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = at,
                Granularity = TimingGranularity.Word,
                LineIndex = index,
                Line = new LyricLine
                {
                    RawText = string.Join(' ', words.Select(w => w.Text)),
                    StartTime = at,
                    EndTime = at + 2000,
                    SingEndTime = at + 1500,
                    Units = words.Select(w => new TimedUnit { Text = w.Text, StartTime = w.Start, EndTime = w.End, Source = TimingSource.Explicit }).ToList(),
                },
            });
        }
    }
}
