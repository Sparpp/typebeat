// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Replays.Legacy;

namespace typebeat.Game.Online.Spectator
{
    /// <summary>
    /// A watched user's play session that the server began sending again after this client's connection
    /// came back, compared frame by frame with the session that user was playing when it dropped.
    /// </summary>
    /// <remarks>
    /// The server answers a watch of a user who is playing with <see cref="ISpectatorClient.UserBeganPlaying"/>
    /// and then the session's whole backlog, from its first frame, so a watcher whose own connection blips
    /// is sent the session it was already watching all over again. type!beat plays a watched session from
    /// the song's start, behind the stream, so taking the re-send for a new session restarted a watch
    /// that was minutes in from 0:00. A re-send of the SAME session contains every frame the watcher
    /// already holds, in the same order, and then whatever was sent while it was disconnected; another
    /// session (the old one ended during the drop and the next one began) differs at its first frame,
    /// the CONFIG header stamped at its own first keystroke. Until the re-sent frames have covered the
    /// held ones the answer is not known, so the bundles are held rather than delivered.
    /// </remarks>
    internal sealed class SessionResumption
    {
        public enum Verdict
        {
            /// <summary>Every frame so far matches, but the re-send has not covered the held frames yet.</summary>
            Undecided,

            /// <summary>The re-send covered every held frame: the session is the same one, carrying on.</summary>
            SameSession,

            /// <summary>A frame differs from the held one in its place: this is another session.</summary>
            AnotherSession,
        }

        /// <summary>The state of the session the user was playing when the connection dropped.</summary>
        public readonly SpectatorState PreviousState;

        /// <summary>The frames received for that session before the drop, which a watcher has taken.</summary>
        public readonly List<LegacyReplayFrame> PreviousLog;

        /// <summary>The state the server began sending again.</summary>
        public readonly SpectatorState State;

        /// <summary>Every bundle received since, in arrival order.</summary>
        public IReadOnlyList<FrameDataBundle> HeldBundles => heldBundles;

        /// <summary>
        /// Once the verdict is <see cref="Verdict.SameSession"/>: the frames of the deciding bundle that
        /// follow the held ones, which nobody has seen yet.
        /// </summary>
        public IList<LegacyReplayFrame> NewFrames { get; private set; } = Array.Empty<LegacyReplayFrame>();

        private readonly List<FrameDataBundle> heldBundles = new List<FrameDataBundle>();

        /// <summary>How many of <see cref="PreviousLog"/>'s frames the re-send has matched so far.</summary>
        private int matched;

        public SessionResumption(SpectatorState previousState, List<LegacyReplayFrame> previousLog, SpectatorState state)
        {
            PreviousState = previousState;
            PreviousLog = previousLog;
            State = state;
        }

        /// <summary>
        /// Whether a session begun with <paramref name="state"/> may be the one played under
        /// <paramref name="previous"/>: the same beatmap, ruleset and mods.
        /// </summary>
        public static bool CouldContinue(SpectatorState previous, SpectatorState state) => previous.Equals(state);

        /// <summary>
        /// Compare the next bundle of the re-send with the held frames.
        /// </summary>
        public Verdict Compare(FrameDataBundle bundle)
        {
            heldBundles.Add(bundle);

            var frames = bundle.Frames;
            int index = 0;

            for (; index < frames.Count && matched < PreviousLog.Count; index++, matched++)
            {
                if (!frames[index].IsEquivalentTo(PreviousLog[matched]))
                    return Verdict.AnotherSession;
            }

            if (matched < PreviousLog.Count)
                return Verdict.Undecided;

            NewFrames = frames.Skip(index).ToList();
            return Verdict.SameSession;
        }
    }
}
