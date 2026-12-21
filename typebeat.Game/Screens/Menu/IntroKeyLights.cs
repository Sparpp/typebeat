// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Which keycaps of the <see cref="IntroKeyboard"/> are lit up as the intro builds up to the reveal: one now and then at
    /// first, then steadily more at a time and more often, until most of them are lit at the end. Which ones is random: see
    /// <see cref="IntroKeyPicker"/>.
    /// </summary>
    public class IntroKeyLights
    {
        /// <summary>
        /// How long each keycap is lit for (ms), with no fade.
        /// </summary>
        public const double LIGHT_LENGTH = 66;

        /// <summary>
        /// The pace they light up at, at the start and at the end, as how many it would keep lit at a time. It grows by the same
        /// factor every moment in between.
        /// </summary>
        private const double lit_at_start = 0.2;

        private const double lit_at_end = 30;

        private const double starting_rate = lit_at_start / LIGHT_LENGTH;

        private readonly double growth;
        private readonly IntroKeyPicker picker;

        /// <summary>
        /// The keycaps lit up so far, in order.
        /// </summary>
        private readonly List<int> keys = new List<int>();

        /// <param name="duration">How long the build up takes, in ms.</param>
        /// <param name="random">Gives a random number from 0 up to, but not including, the number it is given.</param>
        public IntroKeyLights(double duration, Func<int, int> random)
        {
            growth = Math.Log(lit_at_end / lit_at_start) / duration;
            picker = new IntroKeyPicker(random);
        }

        /// <summary>
        /// The keycaps lit at <paramref name="time"/>, in ms from when the first one lights up.
        /// </summary>
        public IReadOnlyCollection<int> LitAt(double time)
        {
            int goneOut = startedBy(time - LIGHT_LENGTH);
            int started = startedBy(time);

            // One that lights up while others are still lit is never one of those.
            while (keys.Count < started)
            {
                int stillLit = startedBy(startOf(keys.Count) - LIGHT_LENGTH);
                keys.Add(picker.Pick(keys.GetRange(stillLit, keys.Count - stillLit)));
            }

            return keys.GetRange(goneOut, started - goneOut);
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
