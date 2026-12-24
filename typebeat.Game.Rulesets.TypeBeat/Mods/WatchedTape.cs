// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Mods
{
    /// <summary>
    /// The tape of a WATCHED run: the one its keys were derived on, followed at the pace the run was played at.
    ///
    /// <para>Not a second run of the model on the watcher's keys. Those fire when the song reaches them, which is never
    /// quite the tick they were typed at, so such a tape comes to rest a few milliseconds beside the recorded one. Resting
    /// short of the next key it has only the velocity floor to get there, two milliseconds of song a second.</para>
    ///
    /// <para>Past the last key nothing is recorded, and there the model does run on from where the recorded tape ended.</para>
    /// </summary>
    public sealed class WatchedTape
    {
        /// <summary>
        /// How far the song has to be from the tape to have been sent elsewhere. Following keeps the two within a few
        /// frames of each other, and what is nearer than this the rate makes up for in about its own length.
        /// </summary>
        public const double SEEK_THRESHOLD_MS = 500;

        /// <summary>The same while the song stands, when only a seek or a frame step can move it at all.</summary>
        public const double STOPPED_SEEK_THRESHOLD_MS = 50;

        /// <summary>
        /// How far ahead the tape is looked at for a slower speed. The song changes speed a frame and the audio's own delay
        /// after it is told to. Told only when the tape comes to rest, it rolls past that place, where the next key may
        /// already lie, and it can not go back.
        /// </summary>
        public const double SLOWING_LOOKAHEAD_MS = 40;

        private readonly PuppeteerReplayTransform.LiveDerivation replay;
        private readonly PuppeteerTuning tuning;

        /// <summary>How long into the recorded tape it stands, in wall milliseconds.</summary>
        private double wall;

        /// <summary>The tape once it has run past the recorded one, else null.</summary>
        private PuppeteerState? beyond;

        /// <summary>Wall milliseconds not yet integrated into <see cref="beyond"/>, under one tick.</summary>
        private double pending;

        /// <summary>Whether the song is on its way to somewhere else, so the tape goes with it. True until it is first placed.</summary>
        private bool seeking = true;

        public WatchedTape(PuppeteerReplayTransform.LiveDerivation replay, PuppeteerTuning tuning)
        {
            this.replay = replay;
            this.tuning = tuning;
        }

        private PuppeteerState state => beyond ?? replay.Tape.At(wall);

        /// <summary>
        /// Move the tape on by <paramref name="wallMs"/>, or to the song where that was sent elsewhere. The speed given back
        /// is the one it is about to have where that is slower, see <see cref="SLOWING_LOOKAHEAD_MS"/>.
        /// </summary>
        /// <param name="time">Where the song is.</param>
        /// <param name="wallMs">The wall time since the last call.</param>
        /// <param name="running">Whether the song is running.</param>
        /// <param name="catchingUp">Whether <paramref name="time"/> is one step on the way to a time further off (a seek is walked in small steps).</param>
        /// <param name="engine">The watched engine, which the model reads past the recorded tape.</param>
        public PuppeteerState Advance(double time, double wallMs, bool running, bool catchingUp, TypingEngine engine)
        {
            if (Math.Abs(time - state.PositionMs) > (running ? SEEK_THRESHOLD_MS : STOPPED_SEEK_THRESHOLD_MS))
                seeking = true;

            if (seeking)
            {
                moveTo(time);
                seeking = catchingUp;
            }
            else if (running)
                run(time, wallMs, engine);

            if (beyond != null)
                return state;

            // The next command comes a frame from now, which takes about as long as this one did.
            double ahead = replay.Tape.At(wall + wallMs + SLOWING_LOOKAHEAD_MS).Velocity;

            return state with { Velocity = Math.Min(state.Velocity, ahead) };
        }

        private void moveTo(double time)
        {
            pending = 0;
            wall = replay.Tape.WallAt(time);
            beyond = replay.Replay.HasReceivedAllFrames && time > replay.Tape.End.PositionMs ? PuppeteerState.AnchoredAt(time) : null;
        }

        private void run(double time, double wallMs, TypingEngine engine)
        {
            if (beyond == null)
            {
                wall += wallMs;

                if (wall < replay.Tape.LengthMs)
                    return;

                pending = wall - replay.Tape.LengthMs;
                wall = replay.Tape.LengthMs;

                // The rest of a play still going on is not known yet, and the song waits for it too.
                if (!replay.Replay.HasReceivedAllFrames)
                    return;

                beyond = replay.Tape.End;
            }
            else
                pending += wallMs;

            int ticks = (int)pending;

            pending -= ticks;
            beyond = PuppeteerClock.Run(beyond.Value, TypeBeatModPuppeteer.ArmFor(engine, time), tuning, ticks);
        }
    }
}
