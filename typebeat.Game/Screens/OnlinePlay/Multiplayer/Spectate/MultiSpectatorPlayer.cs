// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Threading;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.Danmu;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Ranking;
using FontWeight = typebeat.Game.Graphics.FontWeight;
using OsuFont = typebeat.Game.Graphics.OsuFont;

namespace typebeat.Game.Screens.OnlinePlay.Multiplayer.Spectate
{
    /// <summary>
    /// A single spectated player within a <see cref="MultiSpectatorScreen"/>.
    /// </summary>
    public partial class MultiSpectatorPlayer : SpectatorPlayer
    {
        /// <summary>
        /// All adjustments applied to the clock of this <see cref="MultiSpectatorPlayer"/> which come from mods.
        /// </summary>
        public IAggregateAudioAdjustment ClockAdjustmentsFromMods => clockAdjustmentsFromMods;

        /// <summary>
        /// Raised once the watched play is complete here, which is when its clock is no longer needed.
        /// </summary>
        public event Action? OnGameplayCompleted;

        private readonly AudioAdjustments clockAdjustmentsFromMods = new AudioAdjustments();

        // The grid of players shows no danmu.
        protected override DanmuMode DanmuMode => DanmuMode.None;
        private readonly SpectatorPlayerClock spectatorPlayerClock;

        // purposefully cached as empty - the multi spectator screen already has one leaderboard, on the left of all the player instances
        [Cached(typeof(IGameplayLeaderboardProvider))]
        private readonly EmptyGameplayLeaderboardProvider leaderboardProvider = new EmptyGameplayLeaderboardProvider();

        /// <summary>
        /// Creates a new <see cref="MultiSpectatorPlayer"/>.
        /// </summary>
        /// <param name="score">The score containing the player's replay.</param>
        /// <param name="sessionFrames">The watched session's frame log, played from its first frame as in solo spectating (see <see cref="SpectatorPlayer"/>).</param>
        /// <param name="spectatorPlayerClock">The clock controlling the gameplay running state.</param>
        public MultiSpectatorPlayer(Score score, IReadOnlyList<LegacyReplayFrame> sessionFrames, SpectatorPlayerClock spectatorPlayerClock)
            : base(score, sessionFrames, new PlayerConfiguration { AllowUserInteraction = false, AllowSkipping = false })
        {
            this.spectatorPlayerClock = spectatorPlayerClock;

            ShowSettingsOverlay = false;
        }

        [BackgroundDependencyLoader]
        private void load(CancellationToken cancellationToken)
        {
            // HUD overlay may not be loaded if load has been cancelled early.
            if (cancellationToken.IsCancellationRequested)
                return;

            if (!LoadedBeatmapSuccessfully)
                return;

            // also applied in `MultiplayerPlayer.load()`
            ScoreProcessor.ApplyNewJudgementsWhenFailed = true;

            ScoreProcessor.HasCompleted.BindValueChanged(completed =>
            {
                if (completed.NewValue)
                    OnGameplayCompleted?.Invoke();
            });

            HUDOverlay.HoldToQuit.Expire();

            // Player username display
            GameplayClockContainer.Add(new OsuTextFlowContainer(cp => cp.Font = OsuFont.Style.Title.With(size: 60, weight: FontWeight.SemiBold))
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
                AutoSizeAxes = Axes.Both,
                Text = Score.ScoreInfo.User.Username,
                Y = 50,
            });
        }

        protected override void Update()
        {
            // The player clock's running state is controlled externally, but the local pausing state needs to be updated to start/stop gameplay.
            if (GameplayClockContainer.IsRunning)
                GameplayClockContainer.Start();
            else
                GameplayClockContainer.Stop();

            base.Update();
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // This is required because the frame stable clock is set to WaitingOnFrames = false for one frame.
            spectatorPlayerClock.WaitingOnFrames = DrawableRuleset.FrameStableClock.WaitingOnFrames.Value || Score.Replay.Frames.Count == 0;
        }

        protected override GameplayClockContainer CreateGameplayClockContainer(WorkingBeatmap beatmap, double gameplayStart)
        {
            // Importantly, we don't want to apply decoupling because SpectatorPlayerClock updates its IsRunning directly.
            // If we applied decoupling, this state change wouldn't actually cause the clock to stop.
            // TODO: Can we just use Start/Stop rather than this workaround, now that DecouplingClock is more sane?
            var gameplayClockContainer = new GameplayClockContainer(spectatorPlayerClock, applyOffsets: false, requireDecoupling: false);
            clockAdjustmentsFromMods.BindAdjustments(gameplayClockContainer.AdjustmentsFromMods);
            return gameplayClockContainer;
        }

        protected override ResultsScreen CreateResults(ScoreInfo score) => new MultiSpectatorResultsScreen(score, SessionFrames);

        protected override void PerformFail()
        {
            // base logic intentionally suppressed - failing in multiplayer only marks the score with F rank
            // see also: `MultiplayerPlayer.PerformFail()`
            ScoreProcessor.FailScore(Score.ScoreInfo);
        }

        protected override void ConcludeFailedScore(Score score)
            => throw new NotSupportedException($"{nameof(MultiSpectatorPlayer)} should never be calling {nameof(ConcludeFailedScore)}. Failing in multiplayer only marks the score with F rank.");
    }
}
