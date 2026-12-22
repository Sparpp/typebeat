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
    /// <see cref="IntroKeyPicker"/>. Each time one lights up it also shoots out a line, one of the <see cref="IntroLines"/>, which
    /// flies off the screen.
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
        /// How long the front of a line takes to get as far from the middle of the screen as a corner (ms).
        /// </summary>
        private const double travel = 200;

        /// <summary>
        /// How many times a keycap lights up in the whole build up, which is also how many lines are shot out.
        /// </summary>
        public int Count { get; }

        private readonly double growth;
        private readonly IntroKeyPicker picker;

        /// <summary>
        /// The keycaps lit up so far, in order.
        /// </summary>
        private readonly List<int> keys = new List<int>();

        /// <summary>
        /// Which way each of <see cref="keys"/> shot out its line, as one of <see cref="Count"/> all round, clockwise from the right.
        /// </summary>
        private readonly List<int> directions = new List<int>();

        /// <param name="duration">How long the build up takes, in ms.</param>
        /// <param name="random">Gives a random number from 0 up to, but not including, the number it is given.</param>
        public IntroKeyLights(double duration, Func<int, int> random)
        {
            growth = Math.Log(speed_up) / duration;
            picker = new IntroKeyPicker(random);
            Count = startedBy(duration);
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
        /// The lines shot out by <paramref name="time"/>, as <see cref="IntroLines.Sent"/>.
        /// </summary>
        public IReadOnlyList<(float Direction, float Travelled)> LinesAt(double time)
        {
            int started = startedBy(time);

            lightUp(started);
            return directions.Take(started).Select((direction, i) => ((direction + 0.5f) / Count, (float)Math.Max(0, (time - startOf(i)) / travel))).ToArray();
        }

        /// <summary>
        /// Picks keycaps and their lines until there are <paramref name="count"/>.
        /// </summary>
        private void lightUp(int count)
        {
            // One that lights up while others are still lit is never one of those.
            while (keys.Count < count)
            {
                int stillLit = startedBy(startOf(keys.Count) - LIGHT_LENGTH);
                keys.Add(picker.Pick(keys.GetRange(stillLit, keys.Count - stillLit)));
                directions.Add(pickDirection(keys[^1]));
            }
        }

        /// <summary>
        /// Which way <paramref name="key"/> shoots out its line: towards its side of the screen, where no other has yet, clear of the
        /// ones that have while there is room.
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
