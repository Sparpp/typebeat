// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// Where danmu may fly: how many lanes a band holds, and which lane a new danmu takes. Pure, so it is tested without a
    /// screen.
    /// </summary>
    public static class DanmuLanes
    {
        /// <summary>The height of one lane.</summary>
        public const float LANE_HEIGHT = 30;

        /// <summary>The room a danmu leaves behind it in its lane before the next one may follow.</summary>
        public const float FOLLOW_GAP = 40;

        /// <summary>How many lanes fit between <paramref name="top"/> and <paramref name="bottom"/>: none when there is no room.</summary>
        public static int Count(float top, float bottom) => bottom <= top ? 0 : (int)Math.Floor((bottom - top) / LANE_HEIGHT);

        /// <summary>
        /// The lane a new danmu takes, or null when none is free (and it is skipped). Backing vocals take the lowest track
        /// whose words have all ended when the next one starts; a danmu takes the lowest lane whose last danmu has come far
        /// enough from the right edge, its tail clear of it by <see cref="FOLLOW_GAP"/>, at the moment the new one entered.
        /// All danmu of a layer move at one speed, so one that follows can never catch up.
        /// </summary>
        /// <param name="lanes">How many lanes there are.</param>
        /// <param name="clearance">
        /// For each lane, how far the tail of its last danmu is past the right edge's entry point now (its distance travelled
        /// less its width), or null when the lane is empty.
        /// </param>
        /// <param name="travelled">How far the new danmu has travelled since it entered: it is placed that far on.</param>
        public static int? Choose(int lanes, Func<int, float?> clearance, float travelled)
        {
            for (int lane = 0; lane < lanes; lane++)
            {
                if (clearance(lane) is not float clear || clear - travelled >= FOLLOW_GAP)
                    return lane;
            }

            return null;
        }
    }
}
