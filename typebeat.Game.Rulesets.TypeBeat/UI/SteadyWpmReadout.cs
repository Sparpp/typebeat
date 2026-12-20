// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Utils;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// Turns the engine's live WPM into a number that can be read while typing. The measurement moves by
    /// 2.4 WPM each time a press enters or leaves its window, twenty times a second at speed, so drawing it
    /// as it is makes the digits flicker. This follows it smoothly and changes the shown number only every
    /// <see cref="REFRESH_MS"/>.
    ///
    /// <para>Mirrored by <c>makeSteadyWpm</c> in typebeat-web's typebeat-player.js; both test suites hold it
    /// to the same numbers.</para>
    /// </summary>
    public sealed class SteadyWpmReadout
    {
        /// <summary>How long the smoothed number takes to cover half the distance to the measured one, in real milliseconds.</summary>
        public const double HALF_TIME_MS = 300;

        /// <summary>The least real time between two changes of the shown number, in milliseconds.</summary>
        public const double REFRESH_MS = 250;

        private double smoothed;
        private double shown;
        private double? lastReadAt;
        private double shownAt;

        /// <summary>The number to show, given the measured <paramref name="wpm"/> at <paramref name="realTimeMs"/>.</summary>
        /// <remarks>
        /// The first reading, and any reading earlier than the last (a retry or a replay seeked backwards), is taken as it is.
        /// </remarks>
        public double Read(double wpm, double realTimeMs)
        {
            if (lastReadAt is not double last || realTimeMs < last)
            {
                smoothed = shown = wpm;
                shownAt = realTimeMs;
            }
            else
            {
                smoothed = Interpolation.DampContinuously(smoothed, wpm, HALF_TIME_MS, realTimeMs - last);

                if (realTimeMs - shownAt >= REFRESH_MS)
                {
                    shown = smoothed;
                    shownAt = realTimeMs;
                }
            }

            lastReadAt = realTimeMs;
            return shown;
        }
    }
}
