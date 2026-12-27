// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Audio.Track;

namespace typebeat.Game.Audio
{
    /// <summary>
    /// How intense a song is over its length. It is measured against the song itself, so how loud the file is does not matter. Calm songs are not intense anywhere.
    /// </summary>
    public class SongEnergy
    {
        /// <summary>
        /// The time between two looks at the song, in milliseconds.
        /// </summary>
        private const int step = 20;

        /// <summary>
        /// A song is calm if neither its drums nor how full it sounds reach these.
        /// </summary>
        private const double calm_drums = 0.15, calm_fullness = 0.5;

        private readonly double[] intensity = Array.Empty<double>();

        /// <param name="points">The song's <see cref="Waveform"/>.</param>
        /// <param name="length">The length of the song in milliseconds, as its track has it.</param>
        public SongEnergy(IReadOnlyList<Waveform.Point> points, double length)
        {
            // A point is a millisecond in whole samples, which is 44 of the 44.1 there are at the most common rate. The length only tells
            // which one it is, as that of some files is seconds off.
            double pointLength = Math.Abs(points.Count / length - 1) < 0.001 ? 1 : 44 / 44.1;
            int count = (int)(points.Count * pointLength / step);

            // Too short to tell anything.
            if (count < 5000 / step)
                return;

            var sounds = Enumerable.Range(0, count).Select(i => points[(int)(i * step / pointLength)]).ToArray();

            // The loudness of the louder half of the song.
            double loudness = Math.Sqrt(average(sounds.Select(p => square(p.LowIntensity) + square(p.MidIntensity) + square(p.HighIntensity)).ToArray(), 400 / step)
                                        .Order().Skip(count / 2).Average());

            if (loudness < 1e-6)
                return;

            double[] low = sounds.Select(p => level(p.LowIntensity)).ToArray();
            double[] mid = sounds.Select(p => level(p.MidIntensity / 2)).ToArray();
            double[] high = sounds.Select(p => level(p.HighIntensity)).ToArray();

            double[] sharpness = Enumerable.Range(0, count).Select(i => (rise(low, i) + rise(mid, i) + rise(high, i)) / 3).ToArray();
            // Drums are low and high at once, unlike a piano.
            double[] drums = Enumerable.Range(0, count).Select(i => Math.Sqrt(rise(low, i) * rise(high, i))).ToArray();
            double[] fullness = average(Enumerable.Range(0, count).Select(i => (low[i] + mid[i] + high[i]) / 3).ToArray(), 3000 / step);

            double quiet = quantile(fullness, 0.1), loud = quantile(fullness, 0.9);

            if (quantile(drums, 0.99) < calm_drums && loud < calm_fullness)
                return;

            // Where in the song's own range it is, from 0 to 1.
            double[] part = fullness.Select(f => Math.Clamp((f - quiet) / Math.Max(0.05, loud - quiet), 0, 1)).ToArray();

            double hardness = Math.Clamp((quantile(sharpness, 0.99) - 0.2) / 0.3, 0, 1);
            intensity = Enumerable.Range(0, count).Select(i => part[i] * Math.Max(hardness, Math.Clamp((fullness[i] - 0.3) / 0.3, 0, 1))).ToArray();

            double level(double sound) => Math.Log10(1 + 10 * sound / loudness);
        }

        /// <summary>
        /// How intense the song is at a time, from 0 to 1.
        /// </summary>
        public double IntensityAt(double time)
        {
            int i = (int)(time / step);
            return i >= 0 && i < intensity.Length ? intensity[i] : 0;
        }

        private static double square(double value) => value * value;

        /// <summary>
        /// How much louder it is than just before.
        /// </summary>
        private static double rise(double[] levels, int i) => i < 3 ? 0 : Math.Max(0, levels[i] - Math.Max(levels[i - 2], levels[i - 3]));

        /// <summary>
        /// The averages of the <paramref name="width"/> values around each one.
        /// </summary>
        private static double[] average(double[] values, int width)
        {
            double[] sums = new double[values.Length + 1];

            for (int i = 0; i < values.Length; i++)
                sums[i + 1] = sums[i] + values[i];

            return values.Select((_, i) =>
            {
                int from = Math.Max(0, i - width / 2), to = Math.Min(values.Length, i + width / 2 + 1);
                return (sums[to] - sums[from]) / (to - from);
            }).ToArray();
        }

        private static double quantile(double[] values, double share) => values.Order().ElementAt((int)(share * (values.Length - 1)));
    }
}
