// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Select
{
    public enum BeatmapDetailTab
    {
        /// <summary>
        /// Beatmap details.
        /// </summary>
        Details,

        /// <summary>
        /// Local leaderboards.
        /// </summary>
        Local,

        /// <summary>
        /// Country leaderboards. No longer offered: kept for the settings files that name it, and read as <see cref="Global"/>.
        /// </summary>
        Country,

        /// <summary>
        /// Global leaderboards.
        /// </summary>
        Global,

        /// <summary>
        /// Friend leaderboards.
        /// </summary>
        Friends,

        /// <summary>
        /// Team leaderboards. No longer offered: kept for the settings files that name it, and read as <see cref="Global"/>.
        /// </summary>
        Team
    }
}
