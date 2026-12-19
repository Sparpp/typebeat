// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class OnlinePlayStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.OnlinePlay";

        /// <summary>
        /// "Can&#39;t invite this user as you have blocked them or they have blocked you"
        /// </summary>
        public static LocalisableString InviteFailedUserBlocked => new TranslatableString(getKey(@"cant_invite_this_user_as"), @"Can't invite this user as you have blocked them or they have blocked you");

        /// <summary>
        /// "Can&#39;t invite this user as they have opted out of non-friend communications"
        /// </summary>
        public static LocalisableString InviteFailedUserOptOut => new TranslatableString(getKey(@"cant_invite_this_user_as1"), @"Can't invite this user as they have opted out of non-friend communications");

        /// <summary>
        /// "Freemods"
        /// </summary>
        public static LocalisableString FooterButtonFreemods => new TranslatableString(getKey(@"footer_button_freemods"), @"Freemods");

        /// <summary>
        /// "Freestyle"
        /// </summary>
        public static LocalisableString FooterButtonFreestyle => new TranslatableString(getKey(@"footer_button_freestyle"), @"Freestyle");

        /// <summary>
        /// "Beatmap queue"
        /// </summary>
        public static LocalisableString MultiplayerBeatmapQueue => new TranslatableString(getKey(@"multiplayer_beatmap_queue"), @"Beatmap queue");

        /// <summary>
        /// "Difficulty"
        /// </summary>
        public static LocalisableString Difficulty => new TranslatableString(getKey(@"difficulty"), @"Difficulty");

        /// <summary>
        /// "Chat"
        /// </summary>
        public static LocalisableString Chat => new TranslatableString(getKey(@"chat"), @"Chat");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
