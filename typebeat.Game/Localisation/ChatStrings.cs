// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class ChatStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.Chat";

        /// <summary>
        /// "chat"
        /// </summary>
        public static LocalisableString HeaderTitle => new TranslatableString(getKey(@"header_title"), @"chat");

        /// <summary>
        /// "talk with other players"
        /// </summary>
        public static LocalisableString HeaderDescription => new TranslatableString(getKey(@"header_description_players"), @"talk with other players");

        /// <summary>
        /// "Mention"
        /// </summary>
        public static LocalisableString MentionUser => new TranslatableString(getKey(@"mention_user"), @"Mention");

        /// <summary>
        /// "press {0} to chat..."
        /// </summary>
        public static LocalisableString InGameInputPlaceholder(LocalisableString keyBind) => new TranslatableString(getKey(@"in_game_input_placeholder"), @"press {0} to chat...", keyBind);

        /// <summary>
        /// "Chat moderators have been alerted. Thanks for your help"
        /// </summary>
        public static LocalisableString ReportConfirmation => new TranslatableString(getKey(@"report_confirmation"), @"Chat moderators have been alerted. Thanks for your help");

        /// <summary>
        /// "Thanks, your report was sent. You can also block this player from the menu on their name."
        /// </summary>
        public static LocalisableString ReportConfirmationPM => new TranslatableString(getKey(@"report_confirmation_direct_message"),
            @"Thanks, your report was sent. You can also block this player from the menu on their name.");

        /// <summary>
        /// "Usage: /watch [user]"
        /// </summary>
        public static LocalisableString WatchUsage => new TranslatableString(getKey(@"watch_usage"), @"Usage: /watch [user]");

        // What /np posts: "<verb> [song] +mods". The message goes to the other players, so it is always sent in English
        // (see NowPlayingCommand).

        /// <summary>
        /// "is typing"
        /// </summary>
        public static LocalisableString NowPlayingTyping => new TranslatableString(getKey(@"now_playing_typing"), @"is typing");

        /// <summary>
        /// "is mapping"
        /// </summary>
        public static LocalisableString NowPlayingMapping => new TranslatableString(getKey(@"now_playing_mapping"), @"is mapping");

        /// <summary>
        /// "is listening to"
        /// </summary>
        public static LocalisableString NowPlayingListening => new TranslatableString(getKey(@"now_playing_listening"), @"is listening to");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
