// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    /// <summary>
    /// Why the editor could not get the uploaded map a reviewer reviews (the review copy).
    /// </summary>
    public static class ReviewCopyStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.ReviewCopy";

        /// <summary>
        /// "The map changed while fetching, try again"
        /// </summary>
        public static LocalisableString MapChangedWhileFetching => new TranslatableString(getKey(@"map_changed_while_fetching"),
            @"The map changed while fetching, try again");

        /// <summary>
        /// "Couldn't fetch the map, try again"
        /// </summary>
        public static LocalisableString FetchFailed => new TranslatableString(getKey(@"fetch_failed"), @"Couldn't fetch the map, try again");

        /// <summary>
        /// "Couldn't read the server's map"
        /// </summary>
        public static LocalisableString Unreadable => new TranslatableString(getKey(@"unreadable"), @"Couldn't read the server's map");

        /// <summary>
        /// "Server busy, try again soon"
        /// </summary>
        public static LocalisableString Busy => new TranslatableString(getKey(@"busy"), @"Server busy, try again soon");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
