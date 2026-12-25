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

        /// <summary>
        /// "Get the latest"
        /// </summary>
        public static LocalisableString GetLatest => new TranslatableString(getKey(@"get_latest"), @"Get the latest");

        /// <summary>
        /// "Looking for changes online..."
        /// </summary>
        public static LocalisableString LookingForLatest => new TranslatableString(getKey(@"looking_for_latest"), @"Looking for changes online...");

        /// <summary>
        /// "Getting v{0}..."
        /// </summary>
        public static LocalisableString GettingVersion(int version) => new TranslatableString(getKey(@"getting_version"), @"Getting v{0}...", version);

        /// <summary>
        /// "Your copy is already up to date"
        /// </summary>
        public static LocalisableString UpToDate => new TranslatableString(getKey(@"up_to_date"), @"Your copy is already up to date");

        /// <summary>
        /// "Couldn't get the latest version, so nothing was changed"
        /// </summary>
        public static LocalisableString GetLatestFailed => new TranslatableString(getKey(@"get_latest_failed"), @"Couldn't get the latest version, so nothing was changed");

        /// <summary>
        /// "This map can't be updated right now, so nothing was changed"
        /// </summary>
        public static LocalisableString GetLatestRefused => new TranslatableString(getKey(@"get_latest_refused"), @"This map can't be updated right now, so nothing was changed");

        /// <summary>
        /// "This map isn't online any more, or you no longer work on it."
        /// </summary>
        public static LocalisableString NoLongerOnline => new TranslatableString(getKey(@"no_longer_online"), @"This map isn't online any more, or you no longer work on it.");

        /// <summary>
        /// "Your copy changed in the meantime, so it was left as it is. Get the latest again."
        /// </summary>
        public static LocalisableString ChangedMeanwhile => new TranslatableString(getKey(@"changed_meanwhile"), @"Your copy changed in the meantime, so it was left as it is. Get the latest again.");

        /// <summary>
        /// "You now have v{0}, but its online IDs could not be kept. Get the latest again before you submit."
        /// </summary>
        public static LocalisableString LatestOnlineIdsNotKept(int version) => new TranslatableString(getKey(@"latest_online_ids_not_kept"),
            @"You now have v{0}, but its online IDs could not be kept. Get the latest again before you submit.", version);

        /// <summary>
        /// "{0} changed {1} too"
        /// </summary>
        public static LocalisableString AlsoChangedDifficulty(string uploader, string difficultyName) => new TranslatableString(getKey(@"also_changed_difficulty"),
            @"{0} changed {1} too", uploader, difficultyName);

        /// <summary>
        /// "{0} was changed online too"
        /// </summary>
        public static LocalisableString AlsoChangedDifficultyOnline(string difficultyName) => new TranslatableString(getKey(@"also_changed_difficulty_online"),
            @"{0} was changed online too", difficultyName);

        /// <summary>
        /// "{0} is different online"
        /// </summary>
        public static LocalisableString DifficultyDifferentOnline(string difficultyName) => new TranslatableString(getKey(@"difficulty_different_online"),
            @"{0} is different online", difficultyName);

        /// <summary>
        /// "The song details and files are different online"
        /// </summary>
        public static LocalisableString DetailsDifferentOnline => new TranslatableString(getKey(@"details_different_online"), @"The song details and files are different online");

        /// <summary>
        /// "{0} changed the song details and files too"
        /// </summary>
        public static LocalisableString AlsoChangedDetails(string uploader) => new TranslatableString(getKey(@"also_changed_details"),
            @"{0} changed the song details and files too", uploader);

        /// <summary>
        /// "The song details and files were changed online too"
        /// </summary>
        public static LocalisableString AlsoChangedDetailsOnline => new TranslatableString(getKey(@"also_changed_details_online"), @"The song details and files were changed online too");

        /// <summary>
        /// "{0} deleted {1}"
        /// </summary>
        public static LocalisableString DeletedDifficulty(string uploader, string difficultyName) => new TranslatableString(getKey(@"deleted_difficulty"),
            @"{0} deleted {1}", uploader, difficultyName);

        /// <summary>
        /// "{0} was deleted online"
        /// </summary>
        public static LocalisableString DeletedDifficultyOnline(string difficultyName) => new TranslatableString(getKey(@"deleted_difficulty_online"),
            @"{0} was deleted online", difficultyName);

        /// <summary>
        /// "You deleted {1}, and {0} changed it"
        /// </summary>
        public static LocalisableString ChangedWhatYouDeleted(string uploader, string difficultyName) => new TranslatableString(getKey(@"changed_what_you_deleted"),
            @"You deleted {1}, and {0} changed it", uploader, difficultyName);

        /// <summary>
        /// "You deleted {0}, and it was changed online"
        /// </summary>
        public static LocalisableString ChangedOnlineWhatYouDeleted(string difficultyName) => new TranslatableString(getKey(@"changed_online_what_you_deleted"),
            @"You deleted {0}, and it was changed online", difficultyName);

        /// <summary>
        /// "Use {0}'s"
        /// </summary>
        public static LocalisableString UseTheirs(string uploader) => new TranslatableString(getKey(@"use_theirs"), @"Use {0}'s", uploader);

        /// <summary>
        /// "Use the latest"
        /// </summary>
        public static LocalisableString UseLatest => new TranslatableString(getKey(@"use_latest"), @"Use the latest");

        /// <summary>
        /// "Delete mine too"
        /// </summary>
        public static LocalisableString DeleteMineToo => new TranslatableString(getKey(@"delete_mine_too"), @"Delete mine too");

        /// <summary>
        /// "Keep mine"
        /// </summary>
        public static LocalisableString KeepMine => new TranslatableString(getKey(@"keep_mine"), @"Keep mine");

        /// <summary>
        /// "Keep it deleted"
        /// </summary>
        public static LocalisableString KeepDeleted => new TranslatableString(getKey(@"keep_deleted"), @"Keep it deleted");

        /// <summary>
        /// "Your edits to {0} are lost"
        /// </summary>
        public static LocalisableString EditsAreLost(string difficultyName) => new TranslatableString(getKey(@"edits_are_lost"), @"Your edits to {0} are lost", difficultyName);

        /// <summary>
        /// "Your edits to the song details and files are lost"
        /// </summary>
        public static LocalisableString DetailsEditsAreLost => new TranslatableString(getKey(@"details_edits_are_lost"), @"Your edits to the song details and files are lost");

        /// <summary>
        /// "{0} comes back"
        /// </summary>
        public static LocalisableString DifficultyComesBack(string difficultyName) => new TranslatableString(getKey(@"difficulty_comes_back"), @"{0} comes back", difficultyName);

        /// <summary>
        /// "What changed online:"
        /// </summary>
        public static LocalisableString WhatTheyChanged => new TranslatableString(getKey(@"what_they_changed"), @"What changed online:");

        /// <summary>
        /// "How the version online differs from yours:"
        /// </summary>
        public static LocalisableString HowTheirsDiffers => new TranslatableString(getKey(@"how_theirs_differs"), @"How the version online differs from yours:");

        /// <summary>
        /// "Something changed that can't be listed here."
        /// </summary>
        public static LocalisableString ChangesNotListed => new TranslatableString(getKey(@"changes_not_listed"), @"Something changed that can't be listed here.");

        /// <summary>
        /// "The version online stays in the version history, whichever you pick."
        /// </summary>
        public static LocalisableString StaysInHistory => new TranslatableString(getKey(@"stays_in_history"), @"The version online stays in the version history, whichever you pick.");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
