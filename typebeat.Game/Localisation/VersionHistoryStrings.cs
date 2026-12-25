// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class VersionHistoryStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.VersionHistory";

        /// <summary>
        /// "{0} added"
        /// </summary>
        public static LocalisableString Added(string difficultyName) => new TranslatableString(getKey(@"added"), @"{0} added", difficultyName);

        /// <summary>
        /// "{0} renamed to {1}"
        /// </summary>
        public static LocalisableString Renamed(string difficultyName, string newName) => new TranslatableString(getKey(@"renamed"), @"{0} renamed to {1}", difficultyName, newName);

        /// <summary>
        /// "{0} removed"
        /// </summary>
        public static LocalisableString Removed(string difficultyName) => new TranslatableString(getKey(@"removed"), @"{0} removed", difficultyName);

        /// <summary>
        /// "audio"
        /// </summary>
        public static LocalisableString Audio => new TranslatableString(getKey(@"audio"), @"audio");

        /// <summary>
        /// "background"
        /// </summary>
        public static LocalisableString Background => new TranslatableString(getKey(@"background"), @"background");

        /// <summary>
        /// "video"
        /// </summary>
        public static LocalisableString Video => new TranslatableString(getKey(@"video"), @"video");

        /// <summary>
        /// "font"
        /// </summary>
        public static LocalisableString Font => new TranslatableString(getKey(@"font"), @"font");

        /// <summary>
        /// "vocals"
        /// </summary>
        public static LocalisableString Vocals => new TranslatableString(getKey(@"vocals"), @"vocals");

        /// <summary>
        /// "other"
        /// </summary>
        public static LocalisableString Other => new TranslatableString(getKey(@"other"), @"other");

        /// <summary>
        /// "Whole set"
        /// </summary>
        public static LocalisableString WholeSet => new TranslatableString(getKey(@"whole_set"), @"Whole set");

        /// <summary>
        /// "Version history..."
        /// </summary>
        public static LocalisableString MenuItem => new TranslatableString(getKey(@"menu_item"), @"Version history...");

        /// <summary>
        /// "Version history"
        /// </summary>
        public static LocalisableString Title => new TranslatableString(getKey(@"title"), @"Version history");

        /// <summary>
        /// "type!beat"
        /// </summary>
        public static LocalisableString NoUploader => new TranslatableString(getKey(@"no_uploader"), @"type!beat");

        /// <summary>
        /// "You"
        /// </summary>
        public static LocalisableString You => new TranslatableString(getKey(@"you"), @"You");

        /// <summary>
        /// "first upload"
        /// </summary>
        public static LocalisableString FirstUpload => new TranslatableString(getKey(@"first_upload"), @"first upload");

        /// <summary>
        /// "Go back to v{0}"
        /// </summary>
        public static LocalisableString GoBackTo(int version) => new TranslatableString(getKey(@"go_back_to"), @"Go back to v{0}", version);

        /// <summary>
        /// "Looking for this difficulty in v{0}..."
        /// </summary>
        public static LocalisableString LookingForDifficulty(int version)
            => new TranslatableString(getKey(@"looking_for_difficulty"), @"Looking for this difficulty in v{0}...", version);

        /// <summary>
        /// "This difficulty: puts the chart of v{0} into the editor, as one change you can undo. Song details and files stay as they are.&#10;Whole set: replaces your local copy with v{0}.&#10;Nothing changes online until you submit."
        /// </summary>
        public static LocalisableString GoBackDescription(int version) => new TranslatableString(getKey(@"go_back_description"),
            "This difficulty: puts the chart of v{0} into the editor, as one change you can undo. Song details and files stay as they are.\nWhole set: replaces your local copy with v{0}.\nNothing changes online until you submit.", version);

        /// <summary>
        /// "v{0} does not have this difficulty"
        /// </summary>
        public static LocalisableString DifficultyMissing(int version) => new TranslatableString(getKey(@"difficulty_missing"), @"v{0} does not have this difficulty", version);

        /// <summary>
        /// "This difficulty"
        /// </summary>
        public static LocalisableString ThisDifficulty => new TranslatableString(getKey(@"this_difficulty"), @"This difficulty");

        /// <summary>
        /// "The audio of v{0} is not the audio this map has now, so the timing may not fit"
        /// </summary>
        public static LocalisableString AudioChanged(int version) => new TranslatableString(getKey(@"audio_changed"),
            @"The audio of v{0} is not the audio this map has now, so the timing may not fit", version);

        /// <summary>
        /// "This difficulty anyway"
        /// </summary>
        public static LocalisableString ThisDifficultyAnyway => new TranslatableString(getKey(@"this_difficulty_anyway"), @"This difficulty anyway");

        /// <summary>
        /// "The chart is already the same as in v{0}"
        /// </summary>
        public static LocalisableString AlreadyTheSame(int version) => new TranslatableString(getKey(@"already_the_same"), @"The chart is already the same as in v{0}", version);

        /// <summary>
        /// "Couldn't load v{0}, so nothing was changed"
        /// </summary>
        public static LocalisableString GoBackFailed(int version) => new TranslatableString(getKey(@"go_back_failed"), @"Couldn't load v{0}, so nothing was changed", version);

        /// <summary>
        /// "Went back to v{0}, but its online IDs could not be kept. Go back to it again before you submit."
        /// </summary>
        public static LocalisableString OnlineIdsNotKept(int version) => new TranslatableString(getKey(@"online_ids_not_kept"),
            @"Went back to v{0}, but its online IDs could not be kept. Go back to it again before you submit.", version);

        /// <summary>
        /// "Your changes are in, but the map's online IDs could not be kept. Before you submit, go back to that version again and redo your changes."
        /// </summary>
        public static LocalisableString ExternalEditLostOnlineIds => new TranslatableString(getKey(@"external_edit_lost_online_ids"),
            @"Your changes are in, but the map's online IDs could not be kept. Before you submit, go back to that version again and redo your changes.");

        /// <summary>
        /// "This map can't go back right now, so nothing was changed"
        /// </summary>
        public static LocalisableString GoBackRefused => new TranslatableString(getKey(@"go_back_refused"), @"This map can't go back right now, so nothing was changed");

        /// <summary>
        /// "This replaces your local copy with v{0}. Changes you never submitted are lost. Nothing changes online until you submit."
        /// </summary>
        public static LocalisableString ReplacesLocalCopy(int version) => new TranslatableString(getKey(@"replaces_local_copy"),
            @"This replaces your local copy with v{0}. Changes you never submitted are lost. Nothing changes online until you submit.", version);

        /// <summary>
        /// "Compare"
        /// </summary>
        public static LocalisableString Compare => new TranslatableString(getKey(@"compare"), @"Compare");

        /// <summary>
        /// "There is no earlier version to compare with"
        /// </summary>
        public static LocalisableString NothingEarlier => new TranslatableString(getKey(@"nothing_earlier"), @"There is no earlier version to compare with");

        /// <summary>
        /// "No changes to the map"
        /// </summary>
        public static LocalisableString NoChanges => new TranslatableString(getKey(@"no_changes"), @"No changes to the map");

        /// <summary>
        /// "No version history is available for this map"
        /// </summary>
        public static LocalisableString Unavailable => new TranslatableString(getKey(@"unavailable"), @"No version history is available for this map");

        /// <summary>
        /// "Couldn't load the version history"
        /// </summary>
        public static LocalisableString LoadFailed => new TranslatableString(getKey(@"load_failed"), @"Couldn't load the version history");

        /// <summary>
        /// "{0} changes"
        /// </summary>
        public static LocalisableString ChangeCount(int count) => count == 1
            ? new TranslatableString(getKey(@"change_count_one"), @"1 change")
            : new TranslatableString(getKey(@"change_count"), @"{0} changes", count);

        /// <summary>
        /// "Preview {0} changes"
        /// </summary>
        public static LocalisableString PreviewChanges(int count) => count == 1
            ? new TranslatableString(getKey(@"preview_changes_one"), @"Preview 1 change")
            : new TranslatableString(getKey(@"preview_changes"), @"Preview {0} changes", count);

        /// <summary>
        /// "added"
        /// </summary>
        public static LocalisableString DifficultyAdded => new TranslatableString(getKey(@"difficulty_added"), @"added");

        /// <summary>
        /// "removed"
        /// </summary>
        public static LocalisableString DifficultyRemoved => new TranslatableString(getKey(@"difficulty_removed"), @"removed");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
