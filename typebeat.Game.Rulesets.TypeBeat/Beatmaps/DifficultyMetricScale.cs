// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// Fixed reference scales calibrated across the 878 ranked maps under difficulty v20 at 1.0x.
    /// Complexity scales linearly between p99 no-mod and p01 Literate; Rhythm uses a square-root
    /// curve between the quietest non-zero no-mod map and p99 Hard Rock so typical maps spread
    /// cleanly across 1 to 10 while extreme outliers extend past 10 (only the visual bar caps at 1).
    /// </summary>
    internal static class DifficultyMetricScale
    {
        // p99 easiest no-mod typability across the 878 ranked maps under difficulty v20.
        internal const double MostTypableZ = 1.0079;
        // p01 hardest Literate typability across the 878 ranked maps under difficulty v20.
        internal const double LeastTypableLiterateZ = -1.2852;
        // Acetone - If You Only Knew [Easy], no mods (online map 637).
        internal const double LeastRhythmLoad = 2.3209808574674337e-06;
        // p99 Hard Rock peak/whole-map rhythm load per second across the 878 ranked maps under difficulty v20.
        internal const double MostHardRockRhythmLoad = 2.1380;

        internal static double Complexity(double z)
            => Math.Max(0, 1 + 9 * (MostTypableZ - z) / (MostTypableZ - LeastTypableLiterateZ));

        internal static double Rhythm(double loadPerSecond)
        {
            double t = (loadPerSecond - LeastRhythmLoad) / (MostHardRockRhythmLoad - LeastRhythmLoad);
            return t >= 0
                ? 1 + 9 * Math.Sqrt(t)
                : Math.Max(0, 1 + 9 * t);
        }

        internal static float BarLength(double value) => (float)Math.Clamp(value / 10, 0, 1);
    }
}
