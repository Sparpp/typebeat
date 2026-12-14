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
        /// "The map changed while it was being fetched. Try again."
        /// </summary>
        public static LocalisableString MapChangedWhileFetching => new TranslatableString(getKey(@"map_changed_while_fetching"),
            @"The map changed while it was being fetched. Try again.");

        /// <summary>
        /// "Couldn't fetch the uploaded map. Try again."
        /// </summary>
        public static LocalisableString FetchFailed => new TranslatableString(getKey(@"fetch_failed"), @"Couldn't fetch the uploaded map. Try again.");

        /// <summary>
        /// "The uploaded map couldn't be read."
        /// </summary>
        public static LocalisableString Unreadable => new TranslatableString(getKey(@"unreadable"), @"The uploaded map couldn't be read.");

        /// <summary>
        /// "The server is busy right now. Try again shortly."
        /// </summary>
        public static LocalisableString Busy => new TranslatableString(getKey(@"busy"), @"The server is busy right now. Try again shortly.");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
