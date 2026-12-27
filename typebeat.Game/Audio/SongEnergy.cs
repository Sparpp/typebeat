// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Audio.Track;

namespace typebeat.Game.Audio
{
    /// <summary>
    /// How intense a song is over its length, and when its hardest hits are. All of it is measured against the song itself, so neither how loud
    /// the file is nor how busy the song is matters much. Calm songs have none of either.
    /// </summary>
    public class SongEnergy
    {
        /// <summary>
        /// A hit. <paramref name="Strength"/> is 1 for the weakest ones that count, and more the harder it is.
        /// </summary>
        public readonly record struct Hit(double Time, double Strength);

        /// <summary>
        /// The time between two looks at the song, in milliseconds.
        /// </summary>
        private const int step = 20;

        /// <summary>
        /// How far apart hits are at least, in steps.
        /// </summary>
        private const int hit_distance = 400 / step;

        /// <summary>
        /// The share of the song's own hits that are too weak to count.
        /// </summary>
        private const double weak_share = 0.75;

        /// <summary>
        /// How sharp a hit has to be in any song.
        /// </summary>
        private const double min_sharpness = 0.14;

        /// <summary>
        /// A song is calm if neither its drums nor how full it sounds reach these.
        /// </summary>
        private const double calm_drums = 0.15, calm_fullness = 0.5;

        /// <summary>
        /// In order of time.
        /// </summary>
        public IReadOnlyList<Hit> Hits { get; } = Array.Empty<Hit>();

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

            int[] hits = Enumerable.Range(0, count).Where(i => sharpness[i] > 0 && isPeak(sharpness, i)).ToArray();

            if (hits.Length == 0)
                return;

            double weakest = Math.Max(min_sharpness, quantile(hits.Select(i => sharpness[i]).ToArray(), weak_share));

            // Only in the louder parts. What comes after the hit decides, for the one that starts such a part to count.
            Hits = hits.Where(i => sharpness[i] >= weakest && part[Math.Min(i + 1000 / step, count - 1)] >= 0.5)
                       .Select(i => new Hit(i * step, sharpness[i] / weakest))
                       .ToArray();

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

        private static bool isPeak(double[] values, int i)
        {
            for (int j = Math.Max(0, i - hit_distance); j <= Math.Min(values.Length - 1, i + hit_distance); j++)
            {
                // The first one of equal ones.
                if (values[j] > values[i] || (values[j] == values[i] && j < i))
                    return false;
            }

            return true;
        }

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
