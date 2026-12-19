// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace typebeat.Game.Screens.Play
{
    /// <summary>
    /// A purely instrumental stretch of gameplay (no active/typeable content) long enough to be
    /// worth skipping past, exposed by a ruleset so <see cref="Player"/> can offer a mid-song skip
    /// that reuses the same <see cref="SkipOverlay"/> machinery as the intro skip.
    /// </summary>
    public readonly struct InstrumentalSkipSection
    {
        /// <summary>
        /// The earliest time at which the skip button becomes available, shortly after the previous
        /// content's vocals have ended (mirrors the intro overlay appearing at load). A player who is
        /// not finished with that content by then is offered it later, see <see cref="PreviousContentFinished"/>.
        /// </summary>
        public readonly double GapStartTime;

        /// <summary>
        /// The time to seek to when the skip is taken. Chosen so the player keeps the same run-up
        /// before the next content that the intro skip leaves before the first object.
        /// </summary>
        public readonly double SkipTargetTime;

        /// <summary>
        /// Whether the player is finished with the content before the stretch. The skip is not offered
        /// while they are not. <c>null</c> when there is nothing to wait for.
        /// </summary>
        public readonly Func<bool>? PreviousContentFinished;

        public InstrumentalSkipSection(double gapStartTime, double skipTargetTime, Func<bool>? previousContentFinished = null)
        {
            GapStartTime = gapStartTime;
            SkipTargetTime = skipTargetTime;
            PreviousContentFinished = previousContentFinished;
        }
    }
}
