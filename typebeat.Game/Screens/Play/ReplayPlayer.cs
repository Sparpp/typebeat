// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.Danmu;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Play.PlayerSettings;
using typebeat.Game.Screens.Ranking;
using typebeat.Game.Screens.Ranking.Expanded;
using typebeat.Game.Skinning;
using typebeat.Game.Users;

namespace typebeat.Game.Screens.Play
{
    [Cached]
    public partial class ReplayPlayer : Player, IKeyBindingHandler<GlobalAction>
    {
        public const double BASE_SEEK_AMOUNT = 1000;

        private readonly Func<IBeatmap, IReadOnlyList<Mod>, Score> createScore;

        [Cached(typeof(IGameplayLeaderboardProvider))]
        private readonly SoloGameplayLeaderboardProvider leaderboardProvider = new SoloGameplayLeaderboardProvider();

        protected override UserActivity? InitialActivity =>
            // score may be null if LoadedBeatmapSuccessfully is false.
            Score == null ? null : new UserActivity.WatchingReplay(Score.ScoreInfo);

        private bool isAutoplayPlayback => GameplayState.Mods.OfType<ModAutoplay>().Any();

        protected override DanmuMode DanmuMode => DanmuMode.Watch;

        protected override long? DanmuWatchedUser => Score?.ScoreInfo.User?.OnlineID;

        /// <summary>
        /// The replay as it is played, with frame times on the song's clock. A ruleset may store them on another clock and
        /// convert them when the replay is attached, so the stored frames (<see cref="Player.Score"/>) say nothing about it.
        /// Read when needed: the converted frames can still be arriving.
        /// </summary>
        private Replay playedReplay => DrawableRuleset?.ReplayScore?.Replay ?? Score.Replay;

        /// <summary>Whether playback has reached the last frame of the whole replay.</summary>
        private bool framesHaveRunOut => playedReplay.HasReceivedAllFrames && GameplayClockContainer.CurrentTime >= playedReplay.Frames.LastOrDefault()?.Time;

        /// <summary>Whether the play being watched is known to have failed.</summary>
        private bool playFailed;

        /// <summary>When the replay first met a fail that <see cref="CheckModsAllowFailure"/> held back, null while it has met none.</summary>
        private double? heldBackFailTime;

        /// <summary>The time of the key the paused replay was last stepped to, null once it has moved in any other way.</summary>
        private double? steppedTo;

        private int remainingStepCorrections;

        private double userPlaybackRateBeforeFastForward;

        private ReplayFailIndicator? failIndicator;
        private PlaybackSettings? playbackSettings;

        public ReplayOverlay ReplayOverlay { get; private set; } = null!;

        protected override bool CheckModsAllowFailure()
        {
            // autoplay should be able to fail if the beatmap is not humanly beatable
            if (isAutoplayPlayback)
                return base.CheckModsAllowFailure();

            // non-autoplay replays should be able to fail, but only after they've exhausted their frames.
            // note that the rank isn't checked here - that's because it is generally unreliable.
            // stable replays, as well as lazer replays recorded prior to https://github.com/ppy/osu/pull/28058,
            // do not even *contain* the user's rank.
            // not to mention possible gameplay mechanics changes that could make a replay fail sooner than it really should.
            if (framesHaveRunOut)
                return base.CheckModsAllowFailure();

            if (playFailed)
                heldBackFailTime ??= DrawableRuleset.FrameStableClock.CurrentTime;

            return false;
        }

        protected override void Update()
        {
            base.Update();

            holdSteppedKey();

            // A play failed by a key press still holds that key's release, and whatever was typed while it was failing. Nothing
            // asks about the fail again after those, so it is brought up once they have run out.
            if (heldBackFailTime == null)
                return;

            double time = DrawableRuleset.FrameStableClock.CurrentTime;

            if (time < heldBackFailTime)
                heldBackFailTime = null;
            else if (framesHaveRunOut && time >= playedReplay.Frames.LastOrDefault()?.Time)
            {
                heldBackFailTime = null;
                HealthProcessor.TriggerFailure();
            }
        }

        /// <summary>
        /// The score handed to the constructor, when there was one: its replay is known before the
        /// playable beatmap is built (see <see cref="Player.StoredReplay"/>). Null for a score created
        /// from the beatmap, which is never a stored one.
        /// </summary>
        private readonly Score? storedScore;

        public ReplayPlayer(Score score, PlayerConfiguration? configuration = null)
            : this((_, _) => score, configuration)
        {
            storedScore = score;
        }

        protected override Replay? StoredReplay => storedScore?.Replay;

        public ReplayPlayer(Func<IBeatmap, IReadOnlyList<Mod>, Score> createScore, PlayerConfiguration? configuration = null)
            : base(configuration)
        {
            this.createScore = createScore;
            Configuration.ShowLeaderboard = true;
        }

        /// <summary>
        /// Add a settings group to the HUD overlay. Intended to be used by rulesets to add replay-specific settings.
        /// </summary>
        /// <param name="settings">The settings group to be shown.</param>
        public void AddSettings(PlayerSettingsGroup settings) => Schedule(() => ReplayOverlay.Settings.Add(settings));

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            if (!LoadedBeatmapSuccessfully)
                return;

            AddInternal(leaderboardProvider);

            GameplayClockContainer.Add(ReplayOverlay = new ReplayOverlay());
            GameplayClockContainer.OnSeek += () => steppedTo = null;

            playbackSettings = new PlaybackSettings
            {
                Depth = float.MaxValue,
            };

            // Not through a copy of the setting: nothing would hold on to it, and the group would lose its link to the setting.
            config.BindWith(OsuSetting.ReplayPlaybackControlsExpanded, playbackSettings.Expanded);

            if (GameplayClockContainer is MasterGameplayClockContainer master)
                playbackSettings.UserPlaybackRate.BindTo(master.UserPlaybackRate);

            ReplayOverlay.Settings.AddAtStart(playbackSettings);

            OsuTextFlowContainer message = new OsuTextFlowContainer(cp => cp.Font = OsuFont.Style.Body) { AutoSizeAxes = Axes.Both };
            message.AddText("Watching ");
            message.AddText(Score.ScoreInfo.User.Username, s => s.Font = s.Font.With(weight: FontWeight.SemiBold));
            message.AddText(" play ");
            message.AddText(Beatmap.Value.BeatmapInfo.GetDisplayTitleRomanisable(), s => s.Font = s.Font.With(weight: FontWeight.SemiBold));
            message.AddText(" on ");
            message.AddArbitraryDrawable(new PlayedOnText(Score.ScoreInfo.Date, false)
            {
                Font = OsuFont.Style.Body.With(weight: FontWeight.SemiBold),
            });

            ReplayOverlay.SetMessage(new ScrollingMessage(message)
            {
                // Between the button of the replay settings at the right and the leaderboard at the left, over neither.
                Y = 99,
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
            });

            RulesetSkinProvidingContainer rulesetSkinProvider;
            AddInternal(rulesetSkinProvider = new RulesetSkinProvidingContainer(GameplayState.Ruleset, GameplayState.Beatmap, Beatmap.Value.Skin)
            {
                Child = failIndicator = new ReplayFailIndicator(GameplayClockContainer)
                {
                    GoToResults = () =>
                    {
                        if (!this.IsCurrentScreen())
                            return;

                        ValidForResume = false;
                        this.Push(new SoloResultsScreen(Score.ScoreInfo));
                    }
                }
            });
            config.BindWith(OsuSetting.BeatmapSkins, rulesetSkinProvider.BeatmapSkins);
            config.BindWith(OsuSetting.BeatmapColours, rulesetSkinProvider.BeatmapColours);
            config.BindWith(OsuSetting.BeatmapHitsounds, rulesetSkinProvider.BeatmapHitsounds);
        }

        protected override void PrepareReplay()
        {
            DrawableRuleset?.SetReplayScore(Score);
            playFailed = !Score.ScoreInfo.Passed || Score.ScoreInfo.Rank == ScoreRank.F;
        }

        protected override Score CreateScore(IBeatmap beatmap) => createScore(beatmap, Mods.Value);

        // Don't re-import replay scores as they're already present in the database.
        protected override Task ImportScore(Score score) => Task.CompletedTask;

        protected override ResultsScreen CreateResults(ScoreInfo score) => new SoloResultsScreen(score)
        {
            // Only show the relevant button otherwise things look silly.
            AllowWatchingReplay = !isAutoplayPlayback,
            AllowRetry = isAutoplayPlayback,
        };

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (!LoadedBeatmapSuccessfully)
                return false;

            switch (e.Action)
            {
                case GlobalAction.StepReplayBackward:
                    StepFrame(-1);
                    return true;

                case GlobalAction.StepReplayForward:
                    StepFrame(1);
                    return true;

                case GlobalAction.SeekReplayBackward:
                    SeekInDirection(-5 * (float)playbackSettings!.UserPlaybackRate.Value);
                    return true;

                case GlobalAction.SeekReplayForward:
                    SeekInDirection(5 * (float)playbackSettings!.UserPlaybackRate.Value);
                    return true;

                case GlobalAction.TogglePauseReplay:
                    if (GameplayClockContainer.IsPaused.Value)
                        GameplayClockContainer.Start();
                    else
                        GameplayClockContainer.Stop();
                    return true;

                case GlobalAction.FastForwardReplay:
                    if (e.Repeat) return false;

                    userPlaybackRateBeforeFastForward = playbackSettings!.UserPlaybackRate.Value;
                    playbackSettings!.UserPlaybackRate.Value *= 2;
                    return true;
            }

            return false;
        }

        public void StepFrame(int direction)
        {
            GameplayClockContainer.Stop();

            var frames = playedReplay.Frames.Where(f => f.IsStep).ToArray();

            if (frames.Length == 0)
                return;

            double current = steppedTo ?? GameplayClockContainer.CurrentTime;

            remainingStepCorrections = 10;
            seekToKey(direction < 0
                ? (frames.LastOrDefault(f => f.Time < current) ?? frames.First()).Time
                : (frames.FirstOrDefault(f => f.Time > current) ?? frames.Last()).Time
            );
        }

        private void seekToKey(double time)
        {
            GameplayClockContainer.Seek(time);
            steppedTo = time;
        }

        /// <summary>
        /// The audio offset grows and shrinks with the speed of the song, and a Conductor replay takes on the speed it has at a key only
        /// once it is there. That moves the paused clock off the key again by some milliseconds, often to before it.
        /// </summary>
        private void holdSteppedKey()
        {
            if (steppedTo is not double key)
                return;

            if (!GameplayClockContainer.IsPaused.Value)
            {
                steppedTo = null;
                return;
            }

            double past = GameplayClockContainer.CurrentTime - key;

            if (past is >= 0 and < 1 || remainingStepCorrections == 0)
                return;

            remainingStepCorrections--;
            seekToKey(key);
        }

        public void SeekInDirection(float amount)
        {
            double target = Math.Clamp(GameplayClockContainer.CurrentTime + amount * BASE_SEEK_AMOUNT, 0, GameplayState.Beatmap.GetLastObjectTime());

            Seek(target);
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
            switch (e.Action)
            {
                case GlobalAction.FastForwardReplay:
                    playbackSettings!.UserPlaybackRate.Value = userPlaybackRateBeforeFastForward;
                    return;
            }
        }

        protected override void PerformFail()
        {
            // base logic intentionally suppressed - we have our own custom fail interaction
            ScoreProcessor.FailScore(Score.ScoreInfo);
            failIndicator!.Display();
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            stopAllAudioEffects();
            base.OnSuspending(e);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            // safety against filters or samples from the indicator playing long after the screen is exited
            failIndicator?.RemoveAndDisposeImmediately();
            return base.OnExiting(e);
        }

        private void stopAllAudioEffects()
        {
            // safety against filters or samples from the indicator playing long after the screen is exited
            failIndicator?.RemoveAndDisposeImmediately();

            if (GameplayClockContainer is MasterGameplayClockContainer master)
            {
                playbackSettings?.UserPlaybackRate.UnbindFrom(master.UserPlaybackRate);
                master.UserPlaybackRate.SetDefault();
            }
        }
    }
}
