// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class OnlineSettingsStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.OnlineSettings";

        /// <summary>
        /// "Online"
        /// </summary>
        public static LocalisableString OnlineSectionHeader => new TranslatableString(getKey(@"online_section_header"), @"Online");

        /// <summary>
        /// "Alerts and Privacy"
        /// </summary>
        public static LocalisableString AlertsAndPrivacyHeader => new TranslatableString(getKey(@"alerts_and_privacy_header"), @"Alerts and Privacy");

        /// <summary>
        /// "Integrations"
        /// </summary>
        public static LocalisableString IntegrationsHeader => new TranslatableString(getKey(@"integrations_header"), @"Integrations");

        /// <summary>
        /// "Discord Rich Presence"
        /// </summary>
        public static LocalisableString DiscordRichPresence => new TranslatableString(getKey(@"discord_rich_presence"), @"Discord Rich Presence");

        /// <summary>
        /// "External content and downloads"
        /// </summary>
        public static LocalisableString ContentDownloadsHeader => new TranslatableString(getKey(@"content_and_downloads"), @"External content and downloads");

        /// <summary>
        /// "Warn before opening external links"
        /// </summary>
        public static LocalisableString ExternalLinkWarning => new TranslatableString(getKey(@"external_link_warning"), @"Warn before opening external links");

        /// <summary>
        /// "Prefer downloads without video"
        /// </summary>
        public static LocalisableString PreferNoVideo => new TranslatableString(getKey(@"prefer_no_video"), @"Prefer downloads without video");

        /// <summary>
        /// "Automatically download missing beatmaps"
        /// </summary>
        public static LocalisableString AutomaticallyDownloadMissingBeatmaps => new TranslatableString(getKey(@"automatically_download_missing_beatmaps"), @"Automatically download missing beatmaps");

        /// <summary>
        /// "Show explicit content in search results"
        /// </summary>
        public static LocalisableString ShowExplicitContent => new TranslatableString(getKey(@"show_explicit_content"), @"Show explicit content in search results");

        /// <summary>
        /// "Hide identifiable information"
        /// </summary>
        public static LocalisableString HideIdentifiableInformation => new TranslatableString(getKey(@"hide_identifiable_information"), @"Hide identifiable information");

        /// <summary>
        /// "Full"
        /// </summary>
        public static LocalisableString DiscordPresenceFull => new TranslatableString(getKey(@"discord_presence_full"), @"Full");

        /// <summary>
        /// "Off"
        /// </summary>
        public static LocalisableString DiscordPresenceOff => new TranslatableString(getKey(@"discord_presence_off"), @"Off");

        /// <summary>
        /// "Hide all country flags"
        /// </summary>
        public static LocalisableString HideCountryFlags => new TranslatableString(getKey(@"hide_country_flags"), @"Hide all country flags");

        /// <summary>
        /// "Notify me when my maps are reviewed"
        /// </summary>
        public static LocalisableString NotifyOnMapReview => new TranslatableString(getKey(@"notify_on_map_review"), @"Notify me when my maps are reviewed");

        /// <summary>
        /// "Notify me when mappers answer my reviews"
        /// </summary>
        public static LocalisableString NotifyOnMapReviewAnswer => new TranslatableString(getKey(@"notify_on_map_review_answer"),
            @"Notify me when mappers answer my reviews");

        /// <summary>
        /// "When the owner of a map you reviewed marks your flags fixed or won't fix, or reopens them"
        /// </summary>
        public static LocalisableString NotifyOnMapReviewAnswerTooltip => new TranslatableString(getKey(@"notify_on_map_review_answer_tooltip"),
            @"When the owner of a map you reviewed marks your flags fixed or won't fix, or reopens them");

        /// <summary>
        /// "Show a notice when followed players come online or go offline"
        /// </summary>
        public static LocalisableString NotifyOnFollowedPresence => new TranslatableString(getKey(@"notify_on_followed_presence"),
            @"Show a notice when followed players come online or go offline");

        /// <summary>
        /// "Notify me when others upload maps I work on"
        /// </summary>
        public static LocalisableString NotifyOnMapUpload => new TranslatableString(getKey(@"notify_on_map_upload"), @"Notify me when others upload maps I work on");

        /// <summary>
        /// "Notify me when someone mentions my name"
        /// </summary>
        public static LocalisableString NotifyOnChatMention => new TranslatableString(getKey(@"notify_on_chat_mention"), @"Notify me when someone mentions my name");

        /// <summary>
        /// "Notify me when I get a direct message"
        /// </summary>
        public static LocalisableString NotifyOnDirectMessage => new TranslatableString(getKey(@"notify_on_direct_message"), @"Notify me when I get a direct message");

        /// <summary>
        /// "Only accept direct messages from players I follow"
        /// </summary>
        public static LocalisableString DirectMessagesFromFollowedOnly => new TranslatableString(getKey(@"direct_messages_from_followed_only"),
            @"Only accept direct messages from players I follow");

        /// <summary>
        /// "Players you don't follow can't start a conversation with you."
        /// </summary>
        public static LocalisableString DirectMessagesFromFollowedOnlyTooltip => new TranslatableString(getKey(@"direct_messages_from_followed_only_tooltip"),
            @"Players you don't follow can't start a conversation with you.");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
