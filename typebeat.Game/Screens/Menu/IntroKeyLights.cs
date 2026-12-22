// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Which keycaps of the <see cref="IntroKeyboard"/> are lit up as the intro builds up to the reveal: one now and then at
    /// first, then steadily more at a time and more often, until over half of them are lit at the end. Which ones is random: see
    /// <see cref="IntroKeyPicker"/>. Each lights up as a line of its own, one of the <see cref="IntroLines"/>, reaches the
    /// keyboard.
    /// </summary>
    public class IntroKeyLights
    {
        /// <summary>
        /// How long each keycap is lit for (ms), with no fade.
        /// </summary>
        public const double LIGHT_LENGTH = 66;

        /// <summary>
        /// The pace they light up at to start with, as how many it would keep lit at a time.
        /// </summary>
        private const double lit_at_start = 0.3878;

        /// <summary>
        /// How many times as often they light up at the end as at the start. The pace grows by the same factor every moment in between.
        /// </summary>
        private const double speed_up = 65;

        private const double starting_rate = lit_at_start / LIGHT_LENGTH;

        /// <summary>
        /// How long before its keycap lights up a line sets out (ms). Its front has as far to go as from the middle of the screen to a
        /// corner, so it starts off the screen.
        /// </summary>
        public const double TRAVEL = 200;

        /// <summary>
        /// How many lines set out in the whole build up. The last of them are still on their way at the end, so their keycaps never
        /// light up.
        /// </summary>
        public int Count { get; }

        private readonly double duration;
        private readonly double growth;
        private readonly IntroKeyPicker picker;

        /// <summary>
        /// The keycaps lit up so far, in order.
        /// </summary>
        private readonly List<int> keys = new List<int>();

        /// <summary>
        /// Which side the line of each of <see cref="keys"/> comes from, as one of <see cref="Count"/> all round, clockwise from the right.
        /// </summary>
        private readonly List<int> directions = new List<int>();

        /// <summary>
        /// How far from the middle each of those lines reaches the keyboard, as it is when it does, of the width of the screen.
        /// </summary>
        private readonly List<float> edges = new List<float>();

        /// <summary>
        /// When the space bar is still to light up: from when on, and by when at the latest.
        /// </summary>
        private readonly Queue<(double From, double Latest)> spaceBarTurns = new Queue<(double, double)>();

        private double spaceBarLitLast = double.NegativeInfinity;

        /// <param name="duration">How long the build up takes, in ms.</param>
        /// <param name="random">Gives a random number from 0 up to, but not including, the number it is given.</param>
        public IntroKeyLights(double duration, Func<int, int> random)
        {
            this.duration = duration;
            growth = Math.Log(speed_up) / duration;
            picker = new IntroKeyPicker(random);
            Count = startedBy(duration + TRAVEL);

            // The space bar lights up two to four times, at random but spread over the build up, the last of them over before the end.
            // Each is early enough for the rest to fit in after it.
            double lastStart = duration - LIGHT_LENGTH;
            int times = 2 + random(3);

            for (int i = 0; i < times; i++)
            {
                double from = lastStart * i / times;
                spaceBarTurns.Enqueue((from + random((int)(lastStart / times)), lastStart - (times - 1 - i) * 3 * LIGHT_LENGTH));
            }
        }

        /// <summary>
        /// The keycaps lit at <paramref name="time"/>, in ms from when the first one lights up.
        /// </summary>
        public IReadOnlyCollection<int> LitAt(double time)
        {
            int goneOut = startedBy(time - LIGHT_LENGTH);
            int started = startedBy(time);

            lightUp(started);
            return keys.GetRange(goneOut, started - goneOut);
        }

        /// <summary>
        /// The lines that have set out by <paramref name="time"/>, as <see cref="IntroLines.Sent"/>. The first do so <see cref="TRAVEL"/>
        /// before the first keycap lights up.
        /// </summary>
        public IReadOnlyList<(float Direction, float Edge, float Left)> LinesAt(double time)
        {
            int setOut = startedBy(time + TRAVEL);

            lightUp(setOut);
            return Enumerable.Range(0, setOut).Select(i => (turnsOf(directions[i]), edges[i], (float)((startOf(i) - time) / TRAVEL))).ToArray();
        }

        /// <summary>
        /// Picks keycaps and their lines until there are <paramref name="count"/>.
        /// </summary>
        private void lightUp(int count)
        {
            // One that lights up while others are still lit is never one of those.
            while (keys.Count < count)
            {
                // Past the end, where they would no longer be seen, there can be more than there are keycaps. One besides the space bar
                // always has to be free.
                int stillLit = Math.Max(startedBy(startOf(keys.Count) - LIGHT_LENGTH), keys.Count - (IntroKeyboard.KeyPositions.Count - 2));
                double start = startOf(keys.Count);

                // It stays out for at least as long as it was lit.
                bool spaceBarReady = spaceBarTurns.TryPeek(out var turn) && start >= spaceBarLitLast + 2 * LIGHT_LENGTH;
                bool spaceBarNow = spaceBarReady && startOf(keys.Count + 1) > turn.Latest;

                keys.Add(picker.Pick(keys.GetRange(stillLit, keys.Count - stillLit), spaceBarReady && start >= turn.From, spaceBarNow));

                if (keys[^1] == IntroKeyboard.SPACE_BAR)
                {
                    spaceBarTurns.Dequeue();
                    spaceBarLitLast = start;
                }

                directions.Add(pickDirection(keys[^1]));
                edges.Add(IntroKeyboard.EdgeAt(turnsOf(directions[^1])) * IntroKeyboard.WidthAt(start / duration));
            }
        }

        /// <summary>
        /// Which side the line of <paramref name="key"/> comes from: its side of the screen, where no other has yet, clear of the ones
        /// that have while there is room.
        /// </summary>
        private int pickDirection(int key)
        {
            const int clear = 4;

            float towards = IntroKeyboard.KeyDirections[key] * Count - 0.5f;

            var free = Enumerable.Range(0, Count).Except(directions).ToList();
            var onItsSide = free.Where(direction => apart(direction, towards) <= Count / 8f).ToList();

            return (onItsSide.Count > 0 ? onItsSide : free)
                   .OrderByDescending(direction => directions.Select(other => Math.Min(clear, apart(direction, other))).DefaultIfEmpty(clear).Min())
                   .ThenBy(direction => apart(direction, towards))
                   .First();
        }

        private float turnsOf(int direction) => (direction + 0.5f) / Count;

        /// <summary>
        /// How many directions lie between two, the short way round.
        /// </summary>
        private float apart(float a, float b)
        {
            float difference = Math.Abs(a - b);
            return Math.Min(difference, Count - difference);
        }

        /// <summary>
        /// How many keycaps have lit up by <paramref name="time"/>.
        /// </summary>
        private int startedBy(double time) => time < 0 ? 0 : 1 + (int)(starting_rate * (Math.Exp(growth * time) - 1) / growth);

        /// <summary>
        /// When the keycap with <paramref name="index"/> others before it lights up.
        /// </summary>
        private double startOf(int index) => Math.Log(1 + index * growth / starting_rate) / growth;
    }
}
