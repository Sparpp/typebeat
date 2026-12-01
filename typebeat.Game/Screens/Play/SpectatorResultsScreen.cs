// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Screens;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking;

namespace typebeat.Game.Screens.Play
{
    /// <summary>
    /// The results of a watched play, which follow the user into their next play as upstream's do.
    /// Upstream leaves them the moment the user begins playing again. A type!beat watch starts from
    /// the session's first frame, and only on a stream that opens with it (the spectator screen waits
    /// for that frame and refuses a stream picked up part-way), so leaving on the begin could strand
    /// the watcher on a spectator screen that never starts anything. The results are left once the
    /// next play is ready to be watched instead (<see cref="nextPlayIsReady"/>); the exit cascades
    /// through the finished player and its loader to the spectator screen, which starts that play
    /// from its first frame.
    /// </summary>
    public partial class SpectatorResultsScreen : SoloResultsScreen
    {
        private readonly IReadOnlyList<LegacyReplayFrame> sessionFrames;

        /// <param name="score">The watched play's score.</param>
        /// <param name="sessionFrames">The watched session's frame log (see <see cref="SpectatorPlayer"/>).</param>
        public SpectatorResultsScreen(ScoreInfo score, IReadOnlyList<LegacyReplayFrame> sessionFrames)
            : base(score)
        {
            this.sessionFrames = sessionFrames;
        }

        [Resolved]
        private SpectatorClient spectatorClient { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        [BackgroundDependencyLoader]
        private void load()
        {
            spectatorClient.OnNewFrames += userSentFrames;
            spectatorClient.OnUserScoreProcessed += userScoreProcessed;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // A watcher who joined late plays behind the stream, so the next play may well be ready
            // before the watcher gets here.
            followTheNextPlayIfReady();
        }

        private void userSentFrames(int userId, FrameDataBundle bundle)
        {
            // The client logs a bundle before it announces it, so the check sees the frames it carries.
            if (userId == Score?.UserID)
                followTheNextPlayIfReady();
        }

        // Readiness is read when the exit would run, not when asked: an early quit can deliver the play's
        // first frames and its end in one frame (the player's client sends the frames it holds, then ends
        // the session), and leaving for a play that has ended would leave the watcher on a spectator
        // screen that never starts it.
        private void followTheNextPlayIfReady() => Schedule(() =>
        {
            if (this.IsCurrentScreen() && nextPlayIsReady())
                this.Exit();
        });

        /// <summary>
        /// Whether the spectator screen would start the user's latest play now: it is a later session
        /// than the watched one, still in progress, and its stream has delivered a first frame the
        /// ruleset can be watched from. A begin (which starts a new, empty log) and an end (which moves
        /// the state on from playing) can only make the answer no, so it is read afresh when frames
        /// arrive rather than followed through them.
        /// </summary>
        /// <remarks>
        /// A play that has already ended is not followed, so neither a session that ended before its
        /// first frame nor one that ended while the watcher was still behind moves the watcher on. Nor
        /// is the watched session itself, which can still be in progress here: a watcher who kept up
        /// with the stream can finish the play before its end arrives, since the player's client ends
        /// the session only once the score is submitted.
        /// </remarks>
        private bool nextPlayIsReady()
        {
            if (Score == null)
                return false;

            int userId = Score.UserID;

            if (!spectatorClient.WatchedUserStates.TryGetValue(userId, out var state) || state.State != SpectatedUserState.Playing)
                return false;

            if (state.RulesetID is not int rulesetId || state.BeatmapID == null)
                return false;

            var frames = spectatorClient.GetReceivedFrames(userId);

            if (ReferenceEquals(frames, sessionFrames) || frames.Count == 0)
                return false;

            return rulesets.GetRuleset(rulesetId)?.CreateInstance().CanSpectateFrom(frames[0]) == true;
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

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (spectatorClient.IsNotNull())
            {
                spectatorClient.OnNewFrames -= userSentFrames;
                spectatorClient.OnUserScoreProcessed -= userScoreProcessed;
            }
        }
    }
}
