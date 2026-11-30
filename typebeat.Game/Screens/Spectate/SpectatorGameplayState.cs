// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Beatmaps;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets;
using typebeat.Game.Scoring;

namespace typebeat.Game.Screens.Spectate
{
    /// <summary>
    /// An immutable spectator gameplay state.
    /// </summary>
    public class SpectatorGameplayState
    {
        /// <summary>
        /// The score which the user is playing.
        /// </summary>
        public readonly Score Score;

        /// <summary>
        /// The ruleset which the user is playing.
        /// </summary>
        public readonly Ruleset Ruleset;

        /// <summary>
        /// The beatmap which the user is playing.
        /// </summary>
        public readonly WorkingBeatmap Beatmap;

        /// <summary>
        /// Every frame of the session, as the spectator client receives them
        /// (<see cref="Online.Spectator.SpectatorClient.GetReceivedFrames"/>). The client logs each session
        /// of a user in a list of its own, so this is also what tells the session apart from the user's
        /// later ones.
        /// </summary>
        public readonly IReadOnlyList<LegacyReplayFrame> Frames;

        public SpectatorGameplayState(Score score, Ruleset ruleset, WorkingBeatmap beatmap, IReadOnlyList<LegacyReplayFrame> frames)
        {
            Score = score;
            Ruleset = ruleset;
            Beatmap = beatmap;
            Frames = frames;
        }
    }
}
