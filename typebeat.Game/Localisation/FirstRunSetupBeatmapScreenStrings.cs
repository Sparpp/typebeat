// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class FirstRunSetupBeatmapScreenStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.FirstRunSetupBeatmapScreen";

        /// <summary>
        /// "Obtaining Beatmaps"
        /// </summary>
        public static LocalisableString Header => new TranslatableString(getKey(@"header"), @"Obtaining Beatmaps");

        /// <summary>
        /// "&quot;Beatmaps&quot; are what we call sets of playable levels. type!beat doesn&#39;t come with any beatmaps pre-loaded. This step will help you get started on your beatmap collection"
        /// </summary>
        public static LocalisableString Description => new TranslatableString(getKey(@"description"), @"""Beatmaps"" are what we call sets of playable levels. type!beat doesn't come with any beatmaps pre-loaded. This step will help you get started on your beatmap collection");

        /// <summary>
        /// "To get you started, we have some recommended beatmaps"
        /// </summary>
        public static LocalisableString BundledDescription => new TranslatableString(getKey(@"bundled_description"), @"To get you started, we have some recommended beatmaps");

        /// <summary>
        /// "Download all"
        /// </summary>
        public static LocalisableString DownloadAll => new TranslatableString(getKey(@"download_all"), @"Download all");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
