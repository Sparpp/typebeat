// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace typebeat.Game.Rulesets.UI
{
    /// <summary>
    /// Tells a song's clock which gives a wrong time, as BASS now and then does, from one which gameplay has fallen behind.
    /// </summary>
    /// <remarks>
    /// Both are far from where gameplay is. A wrong time has to be ignored until the clock is right again, but gameplay which
    /// fell behind, as it does on a device too slow to keep up for a moment, has to catch up: ignoring the clock then
    /// stops it for good while the song plays on (https://github.com/ppy/osu/issues/34733).
    /// </remarks>
    internal class ReferenceClockGuard
    {
        /// <summary>
        /// In testing, differences this large come from wrong times of several seconds and nothing else.
        /// </summary>
        private const double tolerance = 500;

        private (double time, double now)? lastRight;

        /// <summary>
        /// Takes the clock's next time as right, whatever it is.
        /// </summary>
        public void Reset() => lastRight = null;

        /// <summary>
        /// Whether the clock's time is wrong: it moved by far more or less than the time which has passed, and away from gameplay.
        /// </summary>
        /// <param name="time">The clock's time.</param>
        /// <param name="rate">The rate the clock runs at.</param>
        /// <param name="gameplayTime">Where gameplay is.</param>
        /// <param name="now">The real time, in milliseconds.</param>
        public bool IsWrong(double time, double rate, double gameplayTime, double now)
        {
            double jump = lastRight is (double lastTime, double lastNow) ? time - (lastTime + (now - lastNow) * rate) : 0;
            double ahead = time - gameplayTime;

            if (Math.Abs(jump) > tolerance && Math.Abs(ahead) > tolerance && Math.Sign(jump) == Math.Sign(ahead))
                return true;

            lastRight = (time, now);
            return false;
        }
    }
}
