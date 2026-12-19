// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class NamedOverlayComponentStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.NamedOverlayComponent";

        /// <summary>
        /// "browse for new beatmaps"
        /// </summary>
        public static LocalisableString BeatmapListingDescription => new TranslatableString(getKey(@"beatmap_listing_description"), @"browse for new beatmaps");

        /// <summary>
        /// "view your friends and spectate other players"
        /// </summary>
        public static LocalisableString DashboardDescription => new TranslatableString(getKey(@"dashboard_description"), @"view your friends and spectate other players");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
