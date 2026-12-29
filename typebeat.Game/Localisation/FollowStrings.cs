// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class FollowStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.Follow";

        /// <summary>
        /// "Follow"
        /// </summary>
        public static LocalisableString Follow => new TranslatableString(getKey(@"follow"), @"Follow");

        /// <summary>
        /// "Unfollow"
        /// </summary>
        public static LocalisableString Unfollow => new TranslatableString(getKey(@"unfollow"), @"Unfollow");

        /// <summary>
        /// "Following"
        /// </summary>
        public static LocalisableString Following => new TranslatableString(getKey(@"following"), @"Following");

        /// <summary>
        /// "You can't follow yourself"
        /// </summary>
        public static LocalisableString CannotFollowYourself => new TranslatableString(getKey(@"cannot_follow_yourself"), @"You can't follow yourself");

        /// <summary>
        /// "view who you follow and spectate other players"
        /// </summary>
        public static LocalisableString DashboardDescription => new TranslatableString(getKey(@"dashboard_description"), @"view who you follow and spectate other players");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
