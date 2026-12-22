// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Configuration;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Which song select the game opens: the current one, or the classic one from before the song select rework
    /// (<see cref="Legacy"/>) while the experimental <see cref="OsuSetting.ClassicSongSelect"/> is on.
    /// </summary>
    public static class SongSelectChoice
    {
        /// <summary>A new song select of the kind the player has chosen.</summary>
        public static OsuScreen Create(OsuConfigManager? config)
            => config?.Get<bool>(OsuSetting.ClassicSongSelect) == true ? new Legacy.SoloSongSelect() : new SoloSongSelect();

        /// <summary>Every song select a screen may be (for <see cref="IPerformFromScreenRunner.PerformFromScreen"/>).</summary>
        public static readonly Type[] SCREEN_TYPES = { typeof(SongSelect), typeof(Legacy.SongSelect) };

        /// <summary>Every solo song select a screen may be.</summary>
        public static readonly Type[] SOLO_SCREEN_TYPES = { typeof(SoloSongSelect), typeof(Legacy.SoloSongSelect) };

        /// <summary>Whether <paramref name="screen"/> is a song select of either kind.</summary>
        public static bool IsSongSelect(object? screen) => screen is SongSelect or Legacy.SongSelect;

        /// <summary>
        /// Whether <paramref name="screen"/> is a solo song select of the kind the player has chosen, with its cards in a ring or a row as
        /// they have it (<see cref="OsuSetting.SongSelectRing"/>).
        /// </summary>
        public static bool IsChosen(object? screen, OsuConfigManager config)
            => config.Get<bool>(OsuSetting.ClassicSongSelect) ? screen is Legacy.SoloSongSelect
                // One still loading takes up the setting as it is.
                : screen is SoloSongSelect current && (!current.IsLoaded || current.Ring == config.Get<bool>(OsuSetting.SongSelectRing));

        /// <summary>Whether <paramref name="screen"/> is a solo song select of either kind.</summary>
        public static bool IsSoloSongSelect(object? screen) => screen is SoloSongSelect or Legacy.SoloSongSelect;
    }
}
