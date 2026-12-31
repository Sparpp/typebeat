// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class RankedPlayLobbyStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.RankedPlayLobby";

        /// <summary>
        /// "Versus"
        /// </summary>
        public static LocalisableString Versus => new TranslatableString(getKey(@"versus"), @"Versus");

        /// <summary>
        /// "Versus can't be reached right now. This screen updates when the connection is back."
        /// </summary>
        public static LocalisableString NotConnected => new TranslatableString(getKey(@"not_connected"), @"Versus can't be reached right now. This screen updates when the connection is back.");

        /// <summary>
        /// "Versus is switched off right now. Please try again later."
        /// </summary>
        public static LocalisableString SwitchedOff => new TranslatableString(getKey(@"switched_off"), @"Versus is switched off right now. Please try again later.");

        /// <summary>
        /// "{0} of {1} songs. Versus deals songs at your typing speed, so it needs {1} different ranked songs you passed with at least 70% accuracy."
        /// </summary>
        public static LocalisableString NotReady(int songs, int required) => new TranslatableString(getKey(@"not_ready"),
            @"{0} of {1} songs. Versus deals songs at your typing speed, so it needs {1} different ranked songs you passed with at least 70% accuracy.", songs, required);

        /// <summary>
        /// "There are not enough songs at your level in these languages. Tick more languages to play."
        /// </summary>
        public static LocalisableString MoreLanguages => new TranslatableString(getKey(@"more_languages"), @"There are not enough songs at your level in these languages. Tick more languages to play.");

        /// <summary>
        /// "Your match is still running."
        /// </summary>
        public static LocalisableString MatchRunning => new TranslatableString(getKey(@"match_running"), @"Your match is still running.");

        /// <summary>
        /// "Rejoin match"
        /// </summary>
        public static LocalisableString RejoinMatch => new TranslatableString(getKey(@"rejoin_match"), @"Rejoin match");

        /// <summary>
        /// "Pick from your own maps"
        /// </summary>
        public static LocalisableString OwnMaps => new TranslatableString(getKey(@"own_maps"), @"Pick from your own maps");

        /// <summary>
        /// "You take turns picking any song you have, as long as it is on the website. A player who doesn&#39;t have it downloads it automatically."
        /// </summary>
        public static LocalisableString OwnMapsDescription => new TranslatableString(getKey(@"own_maps_description"),
            @"You take turns picking any song you have, as long as it is on the website. A player who doesn't have it downloads it automatically.");

        /// <summary>
        /// "Song languages"
        /// </summary>
        public static LocalisableString SongLanguages => new TranslatableString(getKey(@"song_languages"), @"Song languages");

        /// <summary>
        /// "Tick at least one language"
        /// </summary>
        public static LocalisableString NoLanguages => new TranslatableString(getKey(@"no_languages"), @"Tick at least one language");

        /// <summary>
        /// "Queued players"
        /// </summary>
        public static LocalisableString QueuedPlayers => new TranslatableString(getKey(@"queued_players"), @"Queued players");

        /// <summary>
        /// "Free place"
        /// </summary>
        public static LocalisableString FreePlace => new TranslatableString(getKey(@"free_place"), @"Free place");

        /// <summary>
        /// "Recent matches"
        /// </summary>
        public static LocalisableString RecentMatches => new TranslatableString(getKey(@"recent_matches"), @"Recent matches");

        /// <summary>
        /// "Completed"
        /// </summary>
        public static LocalisableString Completed => new TranslatableString(getKey(@"completed"), @"Completed");

        /// <summary>
        /// "Remaining life"
        /// </summary>
        public static LocalisableString RemainingLife => new TranslatableString(getKey(@"remaining_life"), @"Remaining life");

        /// <summary>
        /// "Rounds won"
        /// </summary>
        public static LocalisableString RoundsWon => new TranslatableString(getKey(@"rounds_won"), @"Rounds won");

        /// <summary>
        /// "Chat"
        /// </summary>
        public static LocalisableString Chat => new TranslatableString(getKey(@"chat"), @"Chat");

        /// <summary>
        /// "Queues"
        /// </summary>
        public static LocalisableString Queues => new TranslatableString(getKey(@"queues"), @"Queues");

        /// <summary>
        /// "Begin queueing"
        /// </summary>
        public static LocalisableString BeginQueueing => new TranslatableString(getKey(@"begin_queueing"), @"Begin queueing");

        /// <summary>
        /// "Stop queueing"
        /// </summary>
        public static LocalisableString StopQueueing => new TranslatableString(getKey(@"stop_queueing"), @"Stop queueing");

        /// <summary>
        /// "Searching for a match..."
        /// </summary>
        public static LocalisableString SearchingForMatch => new TranslatableString(getKey(@"searching_for_match"), @"Searching for a match...");

        /// <summary>
        /// "Waiting for opponents..."
        /// </summary>
        public static LocalisableString WaitingForOpponents => new TranslatableString(getKey(@"waiting_for_opponents"), @"Waiting for opponents...");

        /// <summary>
        /// "Good luck!"
        /// </summary>
        public static LocalisableString GoodLuck => new TranslatableString(getKey(@"good_luck"), @"Good luck!");

        /// <summary>
        /// "Waiting for your rival..."
        /// </summary>
        public static LocalisableString WaitingForRival => new TranslatableString(getKey(@"waiting_for_rival"), @"Waiting for your rival...");

        /// <summary>
        /// "Waiting for players..."
        /// </summary>
        public static LocalisableString WaitingForPlayers => new TranslatableString(getKey(@"waiting_for_players"), @"Waiting for players...");

        /// <summary>
        /// "Leave room"
        /// </summary>
        public static LocalisableString LeaveRoom => new TranslatableString(getKey(@"leave_room"), @"Leave room");

        /// <summary>
        /// "You"
        /// </summary>
        public static LocalisableString You => new TranslatableString(getKey(@"you"), @"You");

        /// <summary>
        /// "Typing speed"
        /// </summary>
        public static LocalisableString TypingSpeed => new TranslatableString(getKey(@"typing_speed"), @"Typing speed");

        /// <summary>
        /// "Matches"
        /// </summary>
        public static LocalisableString Record => new TranslatableString(getKey(@"record"), @"Matches");

        /// <summary>
        /// "Invite a friend"
        /// </summary>
        public static LocalisableString InviteAFriend => new TranslatableString(getKey(@"invite_a_friend"), @"Invite a friend");

        /// <summary>
        /// "Right-click a friend who is online to invite them."
        /// </summary>
        public static LocalisableString InviteHint => new TranslatableString(getKey(@"invite_hint"), @"Right-click a friend who is online to invite them.");

        /// <summary>
        /// "Start"
        /// </summary>
        public static LocalisableString Start => new TranslatableString(getKey(@"start"), @"Start");

        /// <summary>
        /// "Waiting for the host"
        /// </summary>
        public static LocalisableString WaitingForHost => new TranslatableString(getKey(@"waiting_for_host"), @"Waiting for the host");

        /// <summary>
        /// "The connection was lost. You will rejoin the match when it is back."
        /// </summary>
        public static LocalisableString Reconnecting => new TranslatableString(getKey(@"reconnecting"), @"The connection was lost. You will rejoin the match when it is back.");

        /// <summary>
        /// "Versus can only be played in the desktop game."
        /// </summary>
        public static LocalisableString DesktopOnly => new TranslatableString(getKey(@"desktop_only"), @"Versus can only be played in the desktop game.");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
