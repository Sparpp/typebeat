// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Replays
{
    /// <summary>
    /// The keyboard half of one run's replay (<see cref="TypeBeatReplayFrame.KEY_DOWN"/> and
    /// <see cref="TypeBeatReplayFrame.KEY_UP"/>): it numbers each physical key for the run, knows which
    /// keys are down, and holds key frames until the stream can take them in order.
    ///
    /// <para>THE ORDER is (stamp, then event order). Every key event takes the next
    /// <see cref="Pending.Order"/>, and any other frame is placed by the event it belongs to: a typed
    /// character right after its own key's down frame, and anything recorded as a key event is
    /// handled right after that event. Writing in that order keeps the stream in time order, which the
    /// .osr decoder needs (it drops a frame stamped earlier than the one before it), and puts a key's
    /// down frame ahead of the characters its press typed and its up frame after them.</para>
    ///
    /// <para>Why frames are held at all: under <see cref="Gameplay.TypingEngine.KeyTimeJudgement"/> a
    /// press whose text commit has not arrived yet is written LATER, but stamped at its own key time.
    /// A key event in between (another key, or the same key coming up) belongs after it, so it waits
    /// until that press is written (<see cref="TakeBefore"/> with the press's place as the bound).
    /// Nothing here touches the engine.</para>
    ///
    /// <para>Pure, so the numbering and the ordering are testable without a playfield.</para>
    /// </summary>
    public sealed class ReplayKeyFrames
    {
        /// <summary>The number a key the framework reports as unknown carries. It never takes a run number.</summary>
        public const int UNKNOWN_KEY_NUMBER = 0;

        /// <summary>One key frame waiting to be written.</summary>
        /// <param name="Down">Whether the key went down (otherwise it came up).</param>
        /// <param name="KeyNumber">The key's number in this run.</param>
        /// <param name="Time">The lyric time the engine stood at when the key event arrived.</param>
        /// <param name="WallStamp">The Puppeteer wall stamp of that instant, null without a tape.</param>
        /// <param name="Order">The key event's place in the run's event order, from 1.</param>
        public readonly record struct Pending(bool Down, int KeyNumber, double Time, double? WallStamp, long Order)
        {
            /// <summary>Where this frame lands on the run's axis: the wall stamp on the wall axis (when there is one), the lyric time otherwise.</summary>
            public double StampOn(bool wallAxis) => wallAxis && WallStamp is double stamp ? stamp : Time;
        }

        private readonly Dictionary<Key, int> numbers = new Dictionary<Key, int>();

        /// <summary>How many times each key is down without having come up (only the unknown key can go above one).</summary>
        private readonly Dictionary<Key, int> down = new Dictionary<Key, int>();

        private readonly List<Pending> pending = new List<Pending>();

        /// <summary>
        /// The <see cref="Pending.Order"/> of the newest key event, 0 before the first: a frame recorded
        /// now (or a press made now) belongs right after it.
        /// </summary>
        public long LastOrder { get; private set; }

        /// <summary>How many key frames are waiting to be written.</summary>
        public int PendingCount => pending.Count;

        /// <summary>
        /// The run's number for <paramref name="key"/>: the next one up for a key not pressed before in
        /// this run, the same one again for a key that was, and <see cref="UNKNOWN_KEY_NUMBER"/> for
        /// <see cref="Key.Unknown"/>.
        /// </summary>
        public int NumberOf(Key key)
        {
            if (key == Key.Unknown)
                return UNKNOWN_KEY_NUMBER;

            if (!numbers.TryGetValue(key, out int number))
                numbers[key] = number = numbers.Count + 1;

            return number;
        }

        /// <summary>A key went down (a fresh press, never a key repeat).</summary>
        public void Down(Key key, double time, double? wallStamp)
        {
            down[key] = down.GetValueOrDefault(key) + 1;
            pending.Add(new Pending(true, NumberOf(key), time, wallStamp, ++LastOrder));
        }

        /// <summary>
        /// A key came up. Only a key whose going down is in this run has a frame for it, so a key held
        /// down from before the run started writes nothing.
        /// </summary>
        public void Up(Key key, double time, double? wallStamp)
        {
            if (!down.TryGetValue(key, out int count))
                return;

            if (count > 1)
                down[key] = count - 1;
            else
                down.Remove(key);

            pending.Add(new Pending(false, NumberOf(key), time, wallStamp, ++LastOrder));
        }

        /// <summary>
        /// Removes and returns, oldest first, the waiting key frames that come before a frame stamped
        /// <paramref name="stamp"/> on the run's axis and placed after event <paramref name="order"/>:
        /// those stamped earlier, and those stamped the same whose event is at or before that place.
        /// Stops at the first that does not, so key frames keep the order their events arrived in.
        /// </summary>
        public IReadOnlyList<Pending> TakeBefore(double stamp, long order, bool wallAxis)
        {
            int count = 0;

            while (count < pending.Count && comesBefore(pending[count], stamp, order, wallAxis))
                count++;

            return take(count);
        }

        /// <summary>Removes and returns every waiting key frame, oldest first.</summary>
        public IReadOnlyList<Pending> TakeAll() => take(pending.Count);

        private static bool comesBefore(Pending frame, double stamp, long order, bool wallAxis)
        {
            double own = frame.StampOn(wallAxis);
            return own < stamp || (own == stamp && frame.Order <= order);
        }

        private IReadOnlyList<Pending> take(int count)
        {
            if (count == 0)
                return Array.Empty<Pending>();

            var taken = pending.GetRange(0, count);
            pending.RemoveRange(0, count);
            return taken;
        }
    }
}
