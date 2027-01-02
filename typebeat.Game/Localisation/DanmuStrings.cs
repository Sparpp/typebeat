// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class DanmuStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.Danmu";

        /// <summary>
        /// "Write a danmu"
        /// </summary>
        public static LocalisableString WriteDanmu => new TranslatableString(getKey(@"write_danmu"), @"Write a danmu");

        /// <summary>
        /// "Show danmu"
        /// </summary>
        public static LocalisableString ShowDanmu => new TranslatableString(getKey(@"show_danmu"), @"Show danmu");

        /// <summary>
        /// "Write a danmu"
        /// </summary>
        public static LocalisableString BoxPlaceholder => new TranslatableString(getKey(@"box_placeholder"), @"Write a danmu");

        /// <summary>
        /// "Erased {0} oldest danmu"
        /// </summary>
        public static LocalisableString ErasedOldest(int count) => new TranslatableString(getKey(@"erased_oldest"), @"Erased {0} oldest danmu", count);

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
