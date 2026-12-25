// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Localisation;
using typebeat.Game.Online.API;

namespace typebeat.Game.Localisation
{
    /// <summary>
    /// Giving a difficulty to another player and answering an invite, in the game.
    /// </summary>
    public static class CollaboratorStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.Collaborator";

        /// <summary>
        /// "{0} invited you to work on {1} of {2}. Click to answer."
        /// </summary>
        public static LocalisableString Invited(string owner, string difficulty, string map) => new TranslatableString(getKey(@"invited"), @"{0} invited you to work on {1} of {2}. Click to answer.", owner, difficulty, map);

        /// <summary>
        /// "Work on this map together?"
        /// </summary>
        public static LocalisableString InviteTitle => new TranslatableString(getKey(@"invite_title"), @"Work on this map together?");

        /// <summary>
        /// "{0} would like you to work on the difficulty {1} of {2}. You upload your changes to it yourself, and it says it was mapped by you."
        /// </summary>
        public static LocalisableString InviteBody(string owner, string difficulty, string map) => new TranslatableString(getKey(@"invite_body"), @"{0} would like you to work on the difficulty {1} of {2}. You upload your changes to it yourself, and it says it was mapped by you.", owner, difficulty, map);

        /// <summary>
        /// "Accept"
        /// </summary>
        public static LocalisableString Accept => new TranslatableString(getKey(@"accept"), @"Accept");

        /// <summary>
        /// "Decline"
        /// </summary>
        public static LocalisableString Decline => new TranslatableString(getKey(@"decline"), @"Decline");

        /// <summary>
        /// "Not now, I'll answer on the website"
        /// </summary>
        public static LocalisableString AnswerLater => new TranslatableString(getKey(@"answer_later"), @"Not now, I'll answer on the website");

        /// <summary>
        /// "You now work on {0} of {1}. Click to see the map and download it."
        /// </summary>
        public static LocalisableString Accepted(string difficulty, string map) => new TranslatableString(getKey(@"accepted"), @"You now work on {0} of {1}. Click to see the map and download it.", difficulty, map);

        /// <summary>
        /// "Collaborators"
        /// </summary>
        public static LocalisableString Header => new TranslatableString(getKey(@"header"), @"Collaborators");

        /// <summary>
        /// "{0}: {1}"
        /// </summary>
        public static LocalisableString Row(string difficulty, string username) => new TranslatableString(getKey(@"row"), @"{0}: {1}", difficulty, username);

        /// <summary>
        /// "{0}: {1} (invited)"
        /// </summary>
        public static LocalisableString InvitedRow(string difficulty, string username) => new TranslatableString(getKey(@"invited_row"), @"{0}: {1} (invited)", difficulty, username);

        /// <summary>
        /// "Cancel"
        /// </summary>
        public static LocalisableString Cancel => new TranslatableString(getKey(@"cancel"), @"Cancel");

        /// <summary>
        /// "Remove"
        /// </summary>
        public static LocalisableString Remove => new TranslatableString(getKey(@"remove"), @"Remove");

        /// <summary>
        /// "Leave"
        /// </summary>
        public static LocalisableString Leave => new TranslatableString(getKey(@"leave"), @"Leave");

        /// <summary>
        /// "Take {0} off {1}?"
        /// </summary>
        public static LocalisableString ConfirmRemove(string username, string difficulty) => new TranslatableString(getKey(@"confirm_remove"), @"Take {0} off {1}?", username, difficulty);

        /// <summary>
        /// "Stop working on {0}?"
        /// </summary>
        public static LocalisableString ConfirmLeave(string difficulty) => new TranslatableString(getKey(@"confirm_leave"), @"Stop working on {0}?", difficulty);

        /// <summary>
        /// "Difficulty"
        /// </summary>
        public static LocalisableString Difficulty => new TranslatableString(getKey(@"difficulty"), @"Difficulty");

        /// <summary>
        /// "Username"
        /// </summary>
        public static LocalisableString Username => new TranslatableString(getKey(@"username"), @"Username");

        /// <summary>
        /// "Invite"
        /// </summary>
        public static LocalisableString Invite => new TranslatableString(getKey(@"invite"), @"Invite");

        /// <summary>
        /// "That didn't work. Try again in a moment."
        /// </summary>
        public static LocalisableString Failed => new TranslatableString(getKey(@"failed"), @"That didn't work. Try again in a moment.");

        /// <summary>
        /// What to tell the player: the server's own words where it gave any.
        /// </summary>
        public static LocalisableString FailureOf(Exception e) => e is APIException && !string.IsNullOrEmpty(e.Message) ? e.Message : Failed;

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
