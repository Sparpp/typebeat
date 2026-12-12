// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class MaintenanceSettingsStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.MaintenanceSettings";

        /// <summary>
        /// "Maintenance"
        /// </summary>
        public static LocalisableString MaintenanceSectionHeader => new TranslatableString(getKey(@"maintenance_section_header"), @"Maintenance");

        /// <summary>
        /// "Select directory"
        /// </summary>
        public static LocalisableString SelectDirectory => new TranslatableString(getKey(@"select_directory"), @"Select directory");

        /// <summary>
        /// "Migration in progress"
        /// </summary>
        public static LocalisableString MigrationInProgress => new TranslatableString(getKey(@"migration_in_progress"), @"Migration in progress");

        /// <summary>
        /// "This could take a few minutes depending on the speed of your disk(s)"
        /// </summary>
        public static LocalisableString MigrationDescription => new TranslatableString(getKey(@"migration_description"), @"This could take a few minutes depending on the speed of your disk(s)");

        /// <summary>
        /// "Please avoid interacting with the game!"
        /// </summary>
        public static LocalisableString ProhibitedInteractDuringMigration => new TranslatableString(getKey(@"prohibited_interact_during_migration"), @"Please avoid interacting with the game!");

        /// <summary>
        /// "Please select a new location"
        /// </summary>
        public static LocalisableString SelectNewLocation => new TranslatableString(getKey(@"select_new_location"), @"Please select a new location");

        /// <summary>
        /// "The target directory already seems to have an type!beat install. Use that data instead? type!beat will restart"
        /// </summary>
        public static LocalisableString TargetDirectoryAlreadyInstalledOsu => new TranslatableString(getKey(@"target_directory_already_installed_osu"), @"The target directory already seems to have an type!beat install. Use that data instead? type!beat will restart");

        /// <summary>
        /// "Delete ALL beatmaps"
        /// </summary>
        public static LocalisableString DeleteAllBeatmaps => new TranslatableString(getKey(@"delete_all_beatmaps"), @"Delete ALL beatmaps");

        /// <summary>
        /// "Delete ALL beatmap videos"
        /// </summary>
        public static LocalisableString DeleteAllBeatmapVideos => new TranslatableString(getKey(@"delete_all_beatmap_videos"), @"Delete ALL beatmap videos");

        /// <summary>
        /// "Reset ALL beatmap offsets"
        /// </summary>
        public static LocalisableString ResetAllOffsets => new TranslatableString(getKey(@"reset_all_offsets"), @"Reset ALL beatmap offsets");

        /// <summary>
        /// "Reset settings to defaults"
        /// </summary>
        public static LocalisableString ResetAllSettings => new TranslatableString(getKey(@"reset_all_settings"), @"Reset settings to defaults");

        /// <summary>
        /// "Reset all settings to default?"
        /// </summary>
        public static LocalisableString ResetAllSettingsConfirmation => new TranslatableString(getKey(@"reset_all_settings_confirmation"),
            @"Reset all settings to default?");

        /// <summary>
        /// "Delete ALL scores"
        /// </summary>
        public static LocalisableString DeleteAllScores => new TranslatableString(getKey(@"delete_all_scores"), @"Delete ALL scores");

        /// <summary>
        /// "Delete ALL skins"
        /// </summary>
        public static LocalisableString DeleteAllSkins => new TranslatableString(getKey(@"delete_all_skins"), @"Delete ALL skins");

        /// <summary>
        /// "Delete ALL collections"
        /// </summary>
        public static LocalisableString DeleteAllCollections => new TranslatableString(getKey(@"delete_all_collections"), @"Delete ALL collections");

        /// <summary>
        /// "Restore all hidden difficulties"
        /// </summary>
        public static LocalisableString RestoreAllHiddenDifficulties => new TranslatableString(getKey(@"restore_all_hidden_difficulties"), @"Restore all hidden difficulties");

        /// <summary>
        /// "Restore all recently deleted beatmaps"
        /// </summary>
        public static LocalisableString RestoreAllRecentlyDeletedBeatmaps => new TranslatableString(getKey(@"restore_all_recently_deleted_beatmaps"), @"Restore all recently deleted beatmaps");

        /// <summary>
        /// "Delete ALL mod presets"
        /// </summary>
        public static LocalisableString DeleteAllModPresets => new TranslatableString(getKey(@"delete_all_mod_presets"), @"Delete ALL mod presets");

        /// <summary>
        /// "Restore all recently deleted mod presets"
        /// </summary>
        public static LocalisableString RestoreAllRecentlyDeletedModPresets => new TranslatableString(getKey(@"restore_all_recently_deleted_mod_presets"), @"Restore all recently deleted mod presets");

        /// <summary>
        /// "Deleted all collections!"
        /// </summary>
        public static LocalisableString DeletedAllCollections => new TranslatableString(getKey(@"deleted_all_collections"), @"Deleted all collections!");

        /// <summary>
        /// "No collections found to delete!"
        /// </summary>
        public static LocalisableString NoCollectionsFoundToDelete => new TranslatableString(getKey(@"no_collections_found_to_delete"), @"No collections found to delete!");

        /// <summary>
        /// "Deleted all mod presets!"
        /// </summary>
        public static LocalisableString DeletedAllModPresets => new TranslatableString(getKey(@"deleted_all_mod_presets"), @"Deleted all mod presets!");

        /// <summary>
        /// "No mod presets found to delete!"
        /// </summary>
        public static LocalisableString NoModPresetsFoundToDelete => new TranslatableString(getKey(@"no_mod_presets_found_to_delete"), @"No mod presets found to delete!");

        /// <summary>
        /// "Restored all deleted mod presets!"
        /// </summary>
        public static LocalisableString RestoredAllDeletedModPresets => new TranslatableString(getKey(@"restored_all_deleted_mod_presets"), @"Restored all deleted mod presets!");

        /// <summary>
        /// "No mod presets found to restore!"
        /// </summary>
        public static LocalisableString NoModPresetsFoundToRestore => new TranslatableString(getKey(@"no_mod_presets_found_to_restore"), @"No mod presets found to restore!");

        /// <summary>
        /// "Please select your type!beatstable install location"
        /// </summary>
        public static LocalisableString StableDirectorySelectHeader => new TranslatableString(getKey(@"stable_directory_select_header"), @"Please select your type!beatstable install location");

        /// <summary>
        /// "All offsets have been reset!"
        /// </summary>
        public static LocalisableString AllOffsetsReset => new TranslatableString(getKey(@"all_offsets_reset"), @"All offsets have been reset!");

        /// <summary>
        /// "No videos found to delete!"
        /// </summary>
        public static LocalisableString NoVideosFoundToDelete => new TranslatableString(getKey(@"no_videos_found_to_delete"), @"No videos found to delete!");

        /// <summary>
        /// "Update all beatmaps"
        /// </summary>
        public static LocalisableString UpdateAllBeatmaps => new TranslatableString(getKey(@"update_all_beatmaps"), @"Update all beatmaps");

        /// <summary>
        /// "Checking for updates ({0} of {1})"
        /// </summary>
        public static LocalisableString CheckingBeatmapsForUpdates(int checkedCount, int total) => new TranslatableString(getKey(@"checking_beatmaps_for_updates"), @"Checking for updates ({0} of {1})", checkedCount, total);

        /// <summary>
        /// "Could not reach the server to check for beatmap updates."
        /// </summary>
        public static LocalisableString BeatmapUpdateCheckUnavailable => new TranslatableString(getKey(@"beatmap_update_check_unavailable"), @"Could not reach the server to check for beatmap updates.");

        /// <summary>
        /// "Updating beatmaps ({0} of {1})"
        /// </summary>
        public static LocalisableString UpdatingBeatmaps(int started, int total) => new TranslatableString(getKey(@"updating_beatmaps"), @"Updating beatmaps ({0} of {1})", started, total);

        /// <summary>
        /// "All your beatmaps are up to date."
        /// </summary>
        public static LocalisableString AllBeatmapsUpToDate => new TranslatableString(getKey(@"all_beatmaps_up_to_date"), @"All your beatmaps are up to date.");

        /// <summary>
        /// "Updated {0} of {1} beatmaps."
        /// </summary>
        public static LocalisableString BeatmapsUpdated(int updated, int total) => new TranslatableString(getKey(@"beatmaps_updated"), @"Updated {0} of {1} beatmaps.", updated, total);

        /// <summary>
        /// "{0} that you edited locally were left alone; update those one at a time from song select."
        /// </summary>
        public static LocalisableString LocallyModifiedBeatmapsSkipped(int count) => new TranslatableString(getKey(@"locally_modified_beatmaps_skipped"), @"{0} that you edited locally were left alone; update those one at a time from song select.", count);

        private static string getKey(string key) => $"{prefix}:{key}";
    }
}
