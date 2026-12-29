// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class ContextMenuStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.ContextMenu";

        /// <summary>
        /// "View profile"
        /// </summary>
        public static LocalisableString ViewProfile => new TranslatableString(getKey(@"view_profile"), @"View profile");

        /// <summary>
        /// "View beatmap"
        /// </summary>
        public static LocalisableString ViewBeatmap => new TranslatableString(getKey(@"view_beatmap"), @"View beatmap");

        /// <summary>
        /// "Invite to room"
        /// </summary>
        public static LocalisableString InvitePlayer => new TranslatableString(getKey(@"invite_player"), @"Invite to room");

        /// <summary>
        /// "Spectate"
        /// </summary>
        public static LocalisableString SpectatePlayer => new TranslatableString(getKey(@"spectate_player"), @"Spectate");

        /// <summary>
        /// "Duel"
        /// </summary>
        public static LocalisableString DuelPlayer => new TranslatableString(getKey(@"duel_player"), @"Duel");

        /// <summary>
        /// "Direct message"
        /// </summary>
        public static LocalisableString DirectMessage => new TranslatableString(getKey(@"direct_message"), @"Direct message");

        /// <summary>
        /// "Block"
        /// </summary>
        public static LocalisableString BlockPlayer => new TranslatableString(getKey(@"block_player"), @"Block");

        /// <summary>
        /// "Unblock"
        /// </summary>
        public static LocalisableString UnblockPlayer => new TranslatableString(getKey(@"unblock_player"), @"Unblock");

        /// <summary>
        /// "Block {0}? They won't be able to message you, and you won't see their messages."
        /// </summary>
        public static LocalisableString ConfirmBlockPlayer(string username) =>
            new TranslatableString(getKey(@"confirm_block_player"), @"Block {0}? They won't be able to message you, and you won't see their messages.", username);

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
