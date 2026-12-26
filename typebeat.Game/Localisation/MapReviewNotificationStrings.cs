// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    /// <summary>
    /// The notifications a map's owner gets when it is reviewed, a reviewer gets when the owner answers their review, and
    /// an owner or collaborator gets when somebody else uploads the map (<see cref="Online.MapReviewNotifier"/>).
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
        /// "{0} new reviews on {1}"
        /// </summary>
        public static LocalisableString NewReviews(int count, string map) => new TranslatableString(getKey(@"new_reviews"), @"{0} new reviews on {1}", count, map);

        /// <summary>
        /// "{0} reviews on {1} have new flags"
        /// </summary>
        public static LocalisableString ReviewsWithNewFlags(int count, string map) => new TranslatableString(getKey(@"reviews_with_new_flags"), @"{0} reviews on {1} have new flags", count, map);

        /// <summary>
        /// "{0} reviews on {1}"
        /// </summary>
        public static LocalisableString ReviewsBeforeNotifications(int count, string map) => new TranslatableString(getKey(@"reviews_before_notifications"),
            @"{0} reviews on {1}", count, map);

        /// <summary>
        /// "{0} answered your review of {1} ({2})"
        /// </summary>
        public static LocalisableString Answered(string owner, string map, LocalisableString counts)
            => new TranslatableString(getKey(@"answered"), @"{0} answered your review of {1} ({2})", owner, map, counts);

        /// <summary>
        /// "{0} answered your review of {1} ({2}, from before notifications)"
        /// </summary>
        public static LocalisableString AnsweredBeforeNotifications(string owner, string map, LocalisableString counts)
            => new TranslatableString(getKey(@"answered_before_notifications"), @"{0} answered your review of {1} ({2}, from before notifications)", owner, map, counts);

        /// <summary>
        /// "{0} fixed"
        /// </summary>
        public static LocalisableString FixedCount(int count) => new TranslatableString(getKey(@"fixed_count"), @"{0} fixed", count);

        /// <summary>
        /// "{0} won't fix"
        /// </summary>
        public static LocalisableString WontFixCount(int count) => new TranslatableString(getKey(@"wont_fix_count"), @"{0} won't fix", count);

        /// <summary>
        /// "{0} reopened"
        /// </summary>
        public static LocalisableString ReopenedCount(int count) => new TranslatableString(getKey(@"reopened_count"), @"{0} reopened", count);

        /// <summary>
        /// "Mappers answered {0} of your reviews"
        /// </summary>
        public static LocalisableString AnsweredReviews(int count) => new TranslatableString(getKey(@"answered_reviews"), @"Mappers answered {0} of your reviews", count);

        /// <summary>
        /// "Mappers answered {0} of your reviews (from before notifications)"
        /// </summary>
        public static LocalisableString AnsweredReviewsBeforeNotifications(int count) => new TranslatableString(getKey(@"answered_reviews_before_notifications"),
            @"Mappers answered {0} of your reviews (from before notifications)", count);

        /// <summary>
        /// "{0} uploaded a new version of {1}"
        /// </summary>
        public static LocalisableString Uploaded(string uploader, string map)
            => new TranslatableString(getKey(@"uploaded"), @"{0} uploaded a new version of {1}", uploader, map);

        /// <summary>
        /// "{0} new uploads of maps you work on"
        /// </summary>
        public static LocalisableString NewUploads(int count) => new TranslatableString(getKey(@"new_uploads"), @"{0} new uploads of maps you work on", count);

        /// <summary>
        /// The counts <see cref="Answered"/> and <see cref="AnsweredBeforeNotifications"/> carry in their brackets, the
        /// non-zero ones in this order, separated by commas: "3 fixed, 1 won't fix", "1 reopened". Empty when all three are
        /// zero.
        /// </summary>
        public static LocalisableString AnswerCounts(int fixedCount, int wontFixCount, int reopenedCount)
        {
            LocalisableString? counts = null;

            if (fixedCount > 0)
                counts = join(counts, FixedCount(fixedCount));

            if (wontFixCount > 0)
                counts = join(counts, WontFixCount(wontFixCount));

            if (reopenedCount > 0)
                counts = join(counts, ReopenedCount(reopenedCount));

            return counts ?? default;

            static LocalisableString join(LocalisableString? earlier, LocalisableString next)
                => earlier is LocalisableString first ? LocalisableString.Interpolate($@"{first}, {next}") : next;
        }

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
