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
        /// "Invite as rival"
        /// </summary>
        public static LocalisableString InviteAsRival => new TranslatableString(getKey(@"invite_as_rival"), @"Invite as rival");

        /// <summary>
        /// "Invite as teammate"
        /// </summary>
        public static LocalisableString InviteAsTeammate => new TranslatableString(getKey(@"invite_as_teammate"), @"Invite as teammate");

        /// <summary>
        /// "Spectate"
        /// </summary>
        public static LocalisableString SpectatePlayer => new TranslatableString(getKey(@"spectate_player"), @"Spectate");

        /// <summary>
        /// "Duel"
        /// </summary>
        public static LocalisableString DuelPlayer => new TranslatableString(getKey(@"duel_player"), @"Duel");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
