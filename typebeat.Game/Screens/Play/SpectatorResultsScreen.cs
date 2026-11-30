// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Screens;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking;

namespace typebeat.Game.Screens.Play
{
    public partial class SpectatorResultsScreen : SoloResultsScreen
    {
        private readonly Replay watchedReplay;
        private readonly IReadOnlyList<LegacyReplayFrame> sessionFrames;

        /// <param name="score">The watched play's score.</param>
        /// <param name="watchedReplay">The replay the watcher played, as the spectator screen streams it.</param>
        /// <param name="sessionFrames">The watched session's frame log (see <see cref="SpectatorPlayer"/>).</param>
        public SpectatorResultsScreen(ScoreInfo score, Replay watchedReplay, IReadOnlyList<LegacyReplayFrame> sessionFrames)
            : base(score)
        {
            this.watchedReplay = watchedReplay;
            this.sessionFrames = sessionFrames;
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
            // Only while the session is the user's latest: their next play is stored too, and possibly
            // while the watcher is still looking at this one.
            if (!ReferenceEquals(spectatorClient.GetReceivedFrames(userId), sessionFrames))
                return;

            if (Score != null && userId == Score.UserID && Score.OnlineID <= 0)
                Score.OnlineID = scoreId;
        }

        private void userBeganPlaying(int userId, SpectatorState state)
        {
            // A watched session that ended stays on its results until the watcher leaves them; the
            // spectator screen holds the user's next play until then (see SoloSpectatorPlayer).
            if (userId == Score?.UserID && !watchedReplay.HasReceivedAllFrames)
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
