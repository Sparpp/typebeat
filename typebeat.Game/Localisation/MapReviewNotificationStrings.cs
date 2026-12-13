// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    /// <summary>
    /// The notifications a map's owner gets when it is reviewed (<see cref="Online.MapReviewNotifier"/>).
    /// </summary>
    public static class MapReviewNotificationStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.MapReviewNotification";

        /// <summary>
        /// "{0} reviewed {1} (1 flag)" or "{0} reviewed {1} ({2} flags)"
        /// </summary>
        public static LocalisableString Reviewed(string reviewer, string map, int flags) => flags == 1
            ? new TranslatableString(getKey(@"reviewed_one"), @"{0} reviewed {1} (1 flag)", reviewer, map)
            : new TranslatableString(getKey(@"reviewed"), @"{0} reviewed {1} ({2} flags)", reviewer, map, flags);

        /// <summary>
        /// "{0} added 1 flag to their review of {1}" or "{0} added {2} flags to their review of {1}"
        /// </summary>
        public static LocalisableString AddedFlags(string reviewer, string map, int flags) => flags == 1
            ? new TranslatableString(getKey(@"added_flags_one"), @"{0} added 1 flag to their review of {1}", reviewer, map)
            : new TranslatableString(getKey(@"added_flags"), @"{0} added {2} flags to their review of {1}", reviewer, map, flags);

        /// <summary>
        /// "{0} reviewed {1} (1 flag, from before notifications)" or "{0} reviewed {1} ({2} flags, from before notifications)"
        /// </summary>
        public static LocalisableString ReviewedBeforeNotifications(string reviewer, string map, int flags) => flags == 1
            ? new TranslatableString(getKey(@"reviewed_before_notifications_one"), @"{0} reviewed {1} (1 flag, from before notifications)", reviewer, map)
            : new TranslatableString(getKey(@"reviewed_before_notifications"), @"{0} reviewed {1} ({2} flags, from before notifications)", reviewer, map, flags);

        /// <summary>
        /// "{0} added 1 flag to their review of {1} (from before notifications)" or
        /// "{0} added {2} flags to their review of {1} (from before notifications)"
        /// </summary>
        public static LocalisableString AddedFlagsBeforeNotifications(string reviewer, string map, int flags) => flags == 1
            ? new TranslatableString(getKey(@"added_flags_before_notifications_one"), @"{0} added 1 flag to their review of {1} (from before notifications)", reviewer, map)
            : new TranslatableString(getKey(@"added_flags_before_notifications"), @"{0} added {2} flags to their review of {1} (from before notifications)", reviewer, map,
                flags);

        /// <summary>
        /// "{0} new reviews on your maps"
        /// </summary>
        public static LocalisableString NewReviews(int count) => new TranslatableString(getKey(@"new_reviews"), @"{0} new reviews on your maps", count);

        /// <summary>
        /// "{0} reviews on your maps have new flags"
        /// </summary>
        public static LocalisableString ReviewsWithNewFlags(int count) => new TranslatableString(getKey(@"reviews_with_new_flags"), @"{0} reviews on your maps have new flags", count);

        /// <summary>
        /// "You have {0} reviews on your maps from before notifications existed"
        /// </summary>
        public static LocalisableString ReviewsBeforeNotifications(int count) => new TranslatableString(getKey(@"reviews_before_notifications"),
            @"You have {0} reviews on your maps from before notifications existed", count);

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
