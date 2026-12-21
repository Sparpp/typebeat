// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace typebeat.Game.IO
{
    /// <summary>
    /// type!beat's own file extensions and the osu! ones they replace. The game writes its own and still reads the osu! ones,
    /// so replays, skins and maps made before the change (and installed maps, whose difficulty files keep their names) keep
    /// working. Beatmap archives already have their own name, .typb (with .osz still read).
    /// </summary>
    public static class TypeBeatFileExtensions
    {
        /// <summary>A replay (was osu!'s .osr).</summary>
        public const string REPLAY = @".tbr";

        public const string OSU_REPLAY = @".osr";

        /// <summary>A skin archive (was osu!'s .osk).</summary>
        public const string SKIN = @".tbs";

        public const string OSU_SKIN = @".osk";

        /// <summary>A difficulty file inside a map (was osu!'s .osu).</summary>
        public const string DIFFICULTY = @".tbd";

        public const string OSU_DIFFICULTY = @".osu";

        /// <summary>
        /// The extension new difficulty files are given. Still <see cref="OSU_DIFFICULTY"/>: the server (upload checks, map
        /// versions, downloads) and shipped versions of the game only know difficulty files by that name, so a map with a
        /// <see cref="DIFFICULTY"/> file could not be uploaded, and other players' games would find no difficulties in it.
        /// Switch to <see cref="DIFFICULTY"/> once the server reads it and the games that do are out.
        /// </summary>
        public const string DIFFICULTY_WRITTEN = OSU_DIFFICULTY;

        public static readonly string[] REPLAYS = { REPLAY, OSU_REPLAY };

        public static readonly string[] SKINS = { SKIN, OSU_SKIN };

        public static readonly string[] DIFFICULTIES = { DIFFICULTY, OSU_DIFFICULTY };

        public static bool IsReplay(string filename) => hasAny(filename, REPLAYS);

        public static bool IsSkin(string filename) => hasAny(filename, SKINS);

        public static bool IsDifficulty(string filename) => hasAny(filename, DIFFICULTIES);

        /// <summary>
        /// <paramref name="filename"/> without a skin extension of either name.
        /// </summary>
        public static string WithoutSkinExtension(string filename)
        {
            foreach (string extension in SKINS)
                filename = filename.Replace(extension, string.Empty, StringComparison.OrdinalIgnoreCase);

            return filename;
        }

        private static bool hasAny(string filename, string[] extensions)
        {
            foreach (string extension in extensions)
            {
                if (filename.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
