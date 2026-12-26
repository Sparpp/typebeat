// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Text;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// The Typability Index consumed by the difficulty model: one z-score per lyric line computed
    /// in-client by <see cref="TypabilityModel"/> (language-fair QWERTY biomechanics + physical
    /// bigram transitions trained on type!beat replays and TypeGG quotes).
    ///
    /// <para>Positive z means easier/faster than an average ranked lyric line; negative z means
    /// harder/slower. <see cref="Multiplier"/> turns z into a smooth exponential scale
    /// <c>exp(strength * cv * z)</c> on the capability curve, so extreme negative z (e.g. heavy
    /// Literate punctuation) stays well-behaved without singularities.</para>
    /// </summary>
    public static class TypabilityIndex
    {
        /// <summary>Calibrated strength of the ML typability effect for awkward/hard text (z &lt;= 0).</summary>
        public const double Strength = 0.65;

        /// <summary>
        /// Gentler strength for easy text (z &gt; 0): simple English speeds players up by less than awkward text
        /// slows them down. Calibrated from 34,915 QWERTY bests of 35 top TypeGG players on matched quotes.
        /// </summary>
        public const double EasyStrength = 0.58;

        /// <summary>Reference speed-variation scale per unit z.</summary>
        public const double Cv = 0.207038;

        /// <summary>Minimum QWERTY coverage required to score a line (language-fair: any scoreable keystroke qualifies).</summary>
        public const double MinCoverage = 0.0;

        /// <summary>Minimum scored-cell share required for typability to apply to a map.</summary>
        public const double MinScoredFraction = 0.0;

        /// <summary>The multiplier's own floor and cap.</summary>
        public const double MinMultiplier = 0.25;
        public const double MaxMultiplier = 4.0;

        /// <summary>Soft saturation radius for per-line z contributions, preventing any single outlier line from dominating a window.</summary>
        public const double SoftSaturationScale = 2.5;

        /// <summary>Hard contribution bounds kept for clamping callers.</summary>
        private const double min_z = -5.0;
        private const double max_z = 3.0;

        /// <summary>One line's measured typability: its z-score and QWERTY key coverage.</summary>
        public readonly record struct Score(double Z, double Coverage);

        /// <summary>
        /// Normalises whitespace for canonical line keys and repetition comparison.
        /// </summary>
        public static string Normalise(string line)
        {
            if (string.IsNullOrEmpty(line))
                return string.Empty;

            var sb = new StringBuilder(line.Length);
            bool pendingSpace = false, wrote = false;

            foreach (char c in line)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (wrote)
                        pendingSpace = true;

                    continue;
                }

                if (pendingSpace)
                {
                    sb.Append(' ');
                    pendingSpace = false;
                }

                sb.Append(c);
                wrote = true;
            }

            return sb.ToString();
        }

        /// <summary>
        /// Scores a lyric line directly via <see cref="TypabilityModel"/>.
        /// False when the line has no scoreable QWERTY keystrokes.
        /// </summary>
        public static bool TryScore(string line, out Score score)
        {
            score = default;
            line = Typeability.ToPlain(line); // a stand-in reads as its mark

            if (!TypabilityModel.TryScore(line, out TypabilityModel.Reading reading))
                return false;

            score = new Score(reading.Z, reading.Coverage);
            return true;
        }

        /// <summary>
        /// Smoothly bounds a raw z-score using <c>SoftSaturationScale * tanh(z / SoftSaturationScale)</c>
        /// so typical lines stay linear while extreme outliers taper off cleanly.
        /// </summary>
        public static double SoftClampZ(double z)
            => double.IsFinite(z) ? SoftSaturationScale * Math.Tanh(z / SoftSaturationScale) : 0;

        /// <summary>
        /// Smooth exponential capability multiplier: <c>exp(effectiveStrength * cv * z)</c>, clamped to
        /// [<see cref="MinMultiplier"/>, <see cref="MaxMultiplier"/>]. Uses <paramref name="easyStrength"/>
        /// for easy (<c>z &gt; 0</c>) passages when non-negative, and <paramref name="strength"/> for
        /// hard (<c>z &lt;= 0</c>) passages.
        /// </summary>
        public static double Multiplier(double z, double strength = Strength, double cv = Cv, double easyStrength = EasyStrength)
        {
            if (!(strength > 0) || !(cv > 0) || !double.IsFinite(z))
                return 1;

            double effectiveStrength = z > 0 && easyStrength >= 0 ? easyStrength : strength;
            double raw = Math.Exp(effectiveStrength * cv * z);
            return Math.Clamp(raw, MinMultiplier, MaxMultiplier);
        }

        /// <summary>Hard-clamps a raw z-score to [-5, +3].</summary>
        public static double ClampZ(double z) => Math.Min(max_z, Math.Max(min_z, z));
    }
}
