// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Tests.Visual.Spectator;
using typebeat.Game.Users;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Solo spectating (backlog 517). A spectated stream GROWS while it is watched, where every other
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

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private BeatmapInfo beatmapInfo = null!;

        private Account straight = null!;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Add(spectatorClient);
            Add(lookupCache);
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
        /// The watcher is waiting before the player's first keystroke, so the replay is attached
        /// EMPTY and the session's CONFIG header arrives afterwards. Each bundle is sent only once the
        /// watcher has caught up with everything before it, so the stream runs dry at every bundle
        /// boundary and playback has to wait on it each time.
        /// </summary>
        [Test]
        public void TestStreamWatchedFromBeforeItsFirstFrame()
        {
            playStraight();

            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();
            waitForPlayer();

            AddUntilStep("waiting on the empty stream", () => waitingOnFrames);
            AddAssert("nothing judged without frames", () => player.GameplayState.ScoreProcessor.JudgedHits, () => Is.Zero);
            AddAssert("the watcher's own settings so far", () => engine.AllowWrongInput);

            var bundles = stream().Chunk(3).ToArray();

            for (int i = 0; i < bundles.Length; i++)
            {
                var bundle = bundles[i];

                AddStep($"send bundle {i + 1} of {bundles.Length}", () => spectatorClient.SendFrames(streaming_user_id, bundle));

                // The header arrived after the replay was attached, and governs every tick from the
                // song's start, not only those after its own time (the first keystroke's).
                if (i == 0)
                    AddUntilStep("the header is primed ahead of its own time", () => !engine.AllowWrongInput && frameStableTime < bundle[0].Time);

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
        /// time while the watcher waits: a stalled stream is a network delay, not a player who stopped
        /// typing, and judging it as one would hand the watcher misses the player never took. When the
        /// rest arrives the play finishes exactly as a straight playback does.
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
        /// Upstream's flow around the player: a passed play goes on to the spectator results screen,
        /// and the same user starting another play takes the watcher back to wait for it.
        /// </summary>
        [Test]
        public void TestResultsThenTheNextPlay()
        {
            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, stream()));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            loadSpectatorScreen();

            // The session is over, and the server dropped its buffer, by the time this watcher arrives:
            // nothing to watch until the next play.
            AddWaitStep("give the screen time to react", 10);
            AddAssert("still on the spectator screen", () => Stack.CurrentScreen is SoloSpectatorScreen);

            AddStep("user starts another play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            waitForPlayer();
            AddStep("user plays the whole map", () => spectatorClient.SendFrames(streaming_user_id, stream()));
            AddStep("user passes", () => spectatorClient.SendEndPlay(streaming_user_id, SpectatedUserState.Passed));

            AddUntilStep("spectator results shown", () => Stack.CurrentScreen is SpectatorResultsScreen);

            AddStep("user starts another play", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            AddUntilStep("results left for the next play", () => Stack.CurrentScreen is SpectatorPlayerLoader or SoloSpectatorPlayer);
        }

        /// <summary>
        /// The play quitting part-way takes the watcher back to the spectator screen.
        /// </summary>
        [Test]
        public void TestQuitReturnsToTheSpectatorScreen()
        {
            AddStep("user starts playing", () => spectatorClient.SendStartPlay(streaming_user_id, beatmap_online_id));
            loadSpectatorScreen();
            waitForPlayer();

            AddStep("user plays the start", () => spectatorClient.SendFrames(streaming_user_id, stream().Take(4)));
            AddStep("user quits", () => spectatorClient.SendEndPlay(streaming_user_id));

            AddUntilStep("back on the spectator screen", () => Stack.CurrentScreen is SoloSpectatorScreen);
        }

        /// <summary>
        /// The entry point: any other user's panel offers Spectate, online or not (presence comes from
        /// the metadata hub, which the server does not host), and the local user's own does not.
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
                var working = beatmaps.GetWorkingBeatmap(beatmapInfo);
                var ruleset = new TypeBeatRuleset();
                var playable = working.GetPlayableBeatmap(ruleset.RulesetInfo);
                var score = new Score { ScoreInfo = { BeatmapInfo = beatmapInfo, Ruleset = ruleset.RulesetInfo } };
                var processor = ruleset.CreateScoreProcessor();
                processor.ApplyBeatmap(playable);

                var state = new GameplayState(playable, ruleset, Array.Empty<Mod>(), score, processor);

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
        private sealed record Account(string Cells, string Statistics, long TotalScore, double Accuracy, int MaxCombo, int Mistypes, bool AllowWrongInput)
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

        /// <summary>The complete replay played back straight, the reference every test compares to.</summary>
        private void playStraight()
        {
            ReplayPlayer replayPlayer = null!;

            AddStep("play the complete replay straight", () =>
            {
                var score = new Score
                {
                    ScoreInfo = new ScoreInfo { BeatmapInfo = beatmapInfo, Ruleset = beatmapInfo.Ruleset, User = streamingUser },
                    Replay = new Replay { Frames = stream().Select(fromLegacy).Cast<Rulesets.Replays.ReplayFrame>().ToList() },
                };

                LoadScreen(replayPlayer = new ReplayPlayer(score, new PlayerConfiguration { ShowResults = false }));
            });

            AddUntilStep("straight playback completed", () =>
            {
                if (!replayPlayer.IsLoaded || !replayPlayer.GameplayState.HasCompleted)
                    return false;

                straight = Account.Of(replayPlayer.ChildrenOfType<TypeBeatPlayfield>().Single().Engine, replayPlayer.GameplayState.ScoreProcessor);
                return true;
            });

            AddAssert("the reference judged under the recorded header", () => straight.AllowWrongInput, () => Is.False);
            AddAssert("the reference has misses and a mistype", () => straight.Statistics.Contains("Miss") && straight.Mistypes == 1);

            AddStep("exit straight playback", () => replayPlayer.Exit());
            AddUntilStep("straight playback exited", () => Stack.CurrentScreen == null);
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

        // -----------------------------------------------------------------------------------------
        // The map and the play.
        // -----------------------------------------------------------------------------------------

        private static TypeBeatReplayFrame fromLegacy(LegacyReplayFrame legacy)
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
        private static IEnumerable<LegacyReplayFrame> stream()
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

        private BeatmapInfo saveMap()
        {
            var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var working = beatmaps.CreateNew(ruleset, API.LocalUser.Value);

            var content = new TypeBeatBeatmap { BeatmapInfo = working.BeatmapInfo };

            addLine(content, 0, ("ab", 500, 900), ("cd", 1000, 1400));
            addLine(content, 1, ("ef", 2500, 2900), ("gh", 3000, 3400));
            addLine(content, 2, ("ij", 4500, 4900), ("kl", 5000, 5400));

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

        private static void addLine(TypeBeatBeatmap beatmap, int index, params (string Text, double Start, double End)[] words)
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
