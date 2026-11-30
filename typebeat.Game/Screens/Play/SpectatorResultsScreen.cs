// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Screens;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking;

namespace typebeat.Game.Screens.Play
{
    public partial class SpectatorResultsScreen : SoloResultsScreen
    {
        public SpectatorResultsScreen(ScoreInfo score)
            : base(score)
        {
        }

        [Resolved]
        private SpectatorClient spectatorClient { get; set; } = null!;

        [BackgroundDependencyLoader]
        private void load()
        {
            spectatorClient.OnUserBeganPlaying += userBeganPlaying;
            spectatorClient.OnUserScoreProcessed += userScoreProcessed;
        }

        /// <summary>
        /// The server stored the play after the watcher finished it (a watcher can reach the end of the
        /// stream before the player's submission completes): present the score as the stored one from
        /// here on. <see cref="SpectatorPlayer"/> takes an id that arrived before this screen.
        /// </summary>
        private void userScoreProcessed(int userId, long scoreId)
        {
            if (Score != null && userId == Score.UserID && Score.OnlineID <= 0)
                Score.OnlineID = scoreId;
        }

        private void userBeganPlaying(int userId, SpectatorState state)
        {
            if (userId == Score?.UserID)
            {
                Schedule(() =>
                {
                    if (this.IsCurrentScreen()) this.Exit();
                });
            }
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (spectatorClient.IsNotNull())
            {
                spectatorClient.OnUserBeganPlaying -= userBeganPlaying;
                spectatorClient.OnUserScoreProcessed -= userScoreProcessed;
            }
        }
    }
}
