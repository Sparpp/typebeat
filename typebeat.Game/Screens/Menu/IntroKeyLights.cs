// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Which keycaps of the <see cref="IntroKeyboard"/> are lit up as the intro builds up to the reveal: one now and then at
    /// first, then steadily more at a time and more often, until most of them are lit at the end. Which ones is random: see
    /// <see cref="IntroKeyPicker"/>. Each time one lights up it also sends out a line, one of the <see cref="IntroRays"/>, which
    /// stays. They all brighten together and cover the whole screen at the end.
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
        private const double lit_at_start = 0.1492;

        /// <summary>
        /// How many times as often they light up at the end as at the start. The pace grows by the same factor every moment in between.
        /// </summary>
        private const double speed_up = 215;

        private const double starting_rate = lit_at_start / LIGHT_LENGTH;

        /// <summary>
        /// How bright the lines are at the start, from 0 (black) to 1 (white).
        /// </summary>
        private const double starting_brightness = 0.2;

        /// <summary>
        /// How bright they are at the end, just before the flash.
        /// </summary>
        private const double final_brightness = 0.75;

        /// <summary>
        /// The power they brighten by from one to the other. The higher it is, the longer they stay dark and the faster they brighten at
        /// the end.
        /// </summary>
        private const double brightening = 8;

        /// <summary>
        /// How long a line takes to get off the screen, of the time left when it sets out. So they get faster and faster, and are
        /// all there at the end.
        /// </summary>
        private const double travel = 0.2;

        /// <summary>
        /// How many times a keycap lights up in the whole build up, which is also how many lines are sent out.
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
        /// The line each of <see cref="keys"/> sent out.
        /// </summary>
        private readonly List<int> rays = new List<int>();

        /// <param name="duration">How long the build up takes, in ms.</param>
        /// <param name="random">Gives a random number from 0 up to, but not including, the number it is given.</param>
        public IntroKeyLights(double duration, Func<int, int> random)
        {
            this.duration = duration;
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
        /// The lines sent out by <paramref name="time"/>, as <see cref="IntroRays.Sent"/>.
        /// </summary>
        public IReadOnlyList<(int Ray, float Reach)> RaysAt(double time)
        {
            int started = startedBy(time);

            lightUp(started);
            return rays.Take(started).Select((ray, i) =>
            {
                double start = startOf(i), arrival = start + (duration - start) * travel;
                return (ray, time >= arrival ? 1 : (float)((time - start) / (arrival - start)));
            }).ToArray();
        }

        /// <summary>
        /// How bright the lines are at <paramref name="time"/>, from 0 (black) to 1 (white).
        /// </summary>
        public float RayBrightnessAt(double time) => (float)(starting_brightness + (final_brightness - starting_brightness) * Math.Pow(Math.Clamp(time / duration, 0, 1), brightening));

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
                rays.Add(pickRay(keys[^1]));
            }
        }

        /// <summary>
        /// The line <paramref name="key"/> sends out: one on its side of the screen that no other has yet, clear of the ones that are
        /// out while there is room.
        /// </summary>
        private int pickRay(int key)
        {
            const int clear = 4;

            float direction = IntroKeyboard.KeyDirections[key] * Count - 0.5f;

            var free = Enumerable.Range(0, Count).Except(rays).ToList();
            var onItsSide = free.Where(ray => apart(ray, direction) <= Count / 8f).ToList();

            return (onItsSide.Count > 0 ? onItsSide : free)
                   .OrderByDescending(ray => rays.Select(other => Math.Min(clear, apart(ray, other))).DefaultIfEmpty(clear).Min())
                   .ThenBy(ray => apart(ray, direction))
                   .First();
        }

        /// <summary>
        /// How many rays lie between two, the short way round.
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
