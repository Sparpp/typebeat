// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Screens;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Users;

namespace typebeat.Game.Screens.Play
{
    public partial class SoloSpectatorPlayer : SpectatorPlayer
    {
        private readonly Score score;

        [Cached(typeof(IGameplayLeaderboardProvider))]
        private SoloGameplayLeaderboardProvider leaderboardProvider = new SoloGameplayLeaderboardProvider();

        protected override UserActivity InitialActivity => new UserActivity.SpectatingUser(Score.ScoreInfo);

        public SoloSpectatorPlayer(Score score, IReadOnlyList<LegacyReplayFrame> sessionFrames)
            : base(score, sessionFrames, new PlayerConfiguration
            {
                AllowUserInteraction = false,
                ShowLeaderboard = true,
                AllowRestart = false
            })
        {
            this.score = score;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            SpectatorClient.OnUserBeganPlaying += userBeganPlaying;

            AddInternal(leaderboardProvider);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            SpectatorClient.OnUserBeganPlaying -= userBeganPlaying;

            return base.OnExiting(e);
        }

        private void userBeganPlaying(int userId, SpectatorState state)
        {
            if (userId != score.ScoreInfo.UserID) return;

            // Upstream follows the user into their next play at once. type!beat plays a watched session
            // from the song's start, so a late watcher runs behind the stream by however far into the song
            // they joined, and the user's next play usually begins while the watcher is still in this one.
            // A session that has ended (passed or failed) has every frame it will ever have: the watcher
            // finishes it and sees its results, and the spectator screen holds the next play until the
            // watcher is back. A session that never ended will not be finished, so the watcher moves on.
            if (score.Replay.HasReceivedAllFrames)
                return;

            Schedule(() =>
            {
                if (this.IsCurrentScreen()) this.Exit();
            });
        }

        #region Fail handling

        protected override bool CheckModsAllowFailure()
        {
            if (!allowFail)
                return false;

            return base.CheckModsAllowFailure();
        }

        private bool allowFail;

        /// <summary>
        /// Should be called when it is apparent that the player being spectated has failed.
        /// This will subsequently stop blocking the fail screen from displaying (usually done out of safety).
        /// </summary>
        public void AllowFail() => allowFail = true;

        #endregion

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (SpectatorClient.IsNotNull())
                SpectatorClient.OnUserBeganPlaying -= userBeganPlaying;
        }
    }
}
