// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class BeatmapSubmissionStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.BeatmapSubmission";

        /// <summary>
        /// "Beatmap submission"
        /// </summary>
        public static LocalisableString BeatmapSubmissionTitle => new TranslatableString(getKey(@"beatmap_submission_title"), @"Beatmap submission");

        /// <summary>
        /// "Share your beatmap with the world!"
        /// </summary>
        public static LocalisableString BeatmapSubmissionDescription => new TranslatableString(getKey(@"beatmap_submission_description"), @"Share your beatmap with the world!");

        /// <summary>
        /// "Content permissions"
        /// </summary>
        public static LocalisableString ContentPermissions => new TranslatableString(getKey(@"content_permissions"), @"Content permissions");

        /// <summary>
        /// "I understand"
        /// </summary>
        public static LocalisableString ContentPermissionsAcknowledgement => new TranslatableString(getKey(@"content_permissions_acknowledgement"), @"I understand");

        /// <summary>
        /// "Frequently asked questions"
        /// </summary>
        public static LocalisableString FrequentlyAskedQuestions => new TranslatableString(getKey(@"frequently_asked_questions"), @"Frequently asked questions");

        /// <summary>
        /// "Submission settings"
        /// </summary>
        public static LocalisableString SubmissionSettings => new TranslatableString(getKey(@"submission_settings"), @"Submission settings");

        /// <summary>
        /// "Submit beatmap!"
        /// </summary>
        public static LocalisableString ConfirmSubmission => new TranslatableString(getKey(@"confirm_submission"), @"Submit beatmap!");

        /// <summary>
        /// "Exporting beatmap for compatibility..."
        /// </summary>
        public static LocalisableString Exporting => new TranslatableString(getKey(@"exporting"), @"Exporting beatmap for compatibility...");

        /// <summary>
        /// "Preparing for upload..."
        /// </summary>
        public static LocalisableString Preparing => new TranslatableString(getKey(@"preparing"), @"Preparing for upload...");

        /// <summary>
        /// "Uploading beatmap contents..."
        /// </summary>
        public static LocalisableString Uploading => new TranslatableString(getKey(@"uploading"), @"Uploading beatmap contents...");

        /// <summary>
        /// "Finishing up..."
        /// </summary>
        public static LocalisableString Finishing => new TranslatableString(getKey(@"finishing"), @"Finishing up...");

        /// <summary>
        /// "Before you continue, we ask you to check whether the content you are uploading has been cleared for upload. Please understand that you are responsible for the content you upload to the platform and if in doubt, should ask permission from the creators before uploading!"
        /// </summary>
        public static LocalisableString ContentPermissionsDisclaimer => new TranslatableString(getKey(@"content_permissions_disclaimer"), @"Before you continue, we ask you to check whether the content you are uploading has been cleared for upload. Please understand that you are responsible for the content you upload to the platform and if in doubt, should ask permission from the creators before uploading!");

        /// <summary>
        /// "If you want to submit the map for ranked status, please make a thread on the discord server!"
        /// </summary>
        public static LocalisableString RankedThreadDisclaimer => new TranslatableString(getKey(@"ranked_thread_disclaimer"), @"If you want to submit the map for ranked status, please make a thread on the discord server!");

        /// <summary>
        /// "The auto aligner is good but not perfect. Submitting a map straight from the auto aligner with no adjustments will "
        /// </summary>
        public static LocalisableString AutoAlignerDisclaimer => new TranslatableString(getKey(@"auto_aligner_disclaimer"), @"The auto aligner is good but not perfect. Submitting a map straight from the auto aligner with no adjustments will ");

        /// <summary>
        /// "not "
        /// </summary>
        public static LocalisableString AutoAlignerDisclaimerNot => new TranslatableString(getKey(@"auto_aligner_disclaimer_not"), @"not ");

        /// <summary>
        /// "be approved for ranked. Please review the entire map in the editor before submitting, maps that contain too many timing mistakes won't be reviewed."
        /// </summary>
        public static LocalisableString AutoAlignerDisclaimerEnd => new TranslatableString(getKey(@"auto_aligner_disclaimer_end"), @"be approved for ranked. Please review the entire map in the editor before submitting, maps that contain too many timing mistakes won't be reviewed.");

        /// <summary>
        /// "tip: listen to the map in the editor, if you can hear any syllables that don't click in time with the singing, align it."
        /// </summary>
        public static LocalisableString TimingTip => new TranslatableString(getKey(@"timing_tip"), @"tip: listen to the map in the editor, if you can hear any syllables that don't click in time with the singing, align it.");

        /// <summary>
        /// "Beatmap ranking criteria"
        /// </summary>
        public static LocalisableString BeatmapRankingCriteria => new TranslatableString(getKey(@"beatmap_ranking_criteria"), @"Beatmap ranking criteria");

        /// <summary>
        /// "Not sure you meet the guidelines? Check the list and speed up the ranking process!"
        /// </summary>
        public static LocalisableString BeatmapRankingCriteriaDescription => new TranslatableString(getKey(@"beatmap_ranking_criteria_description"), @"Not sure you meet the guidelines? Check the list and speed up the ranking process!");

        /// <summary>
        /// "Submission process"
        /// </summary>
        public static LocalisableString SubmissionProcess => new TranslatableString(getKey(@"submission_process"), @"Submission process");

        /// <summary>
        /// "Unsure about the submission process? Check out the wiki entry!"
        /// </summary>
        public static LocalisableString SubmissionProcessDescription => new TranslatableString(getKey(@"submission_process_description"), @"Unsure about the submission process? Check out the wiki entry!");

        /// <summary>
        /// "Mapping help forum"
        /// </summary>
        public static LocalisableString MappingHelpForum => new TranslatableString(getKey(@"mapping_help_forum"), @"Mapping help forum");

        /// <summary>
        /// "Got some questions about mapping and submission? Ask them in the forums!"
        /// </summary>
        public static LocalisableString MappingHelpForumDescription => new TranslatableString(getKey(@"mapping_help_forum_description"), @"Got some questions about mapping and submission? Ask them in the forums!");

        /// <summary>
        /// "Modding queues forum"
        /// </summary>
        public static LocalisableString ModdingQueuesForum => new TranslatableString(getKey(@"modding_queues_forum"), @"Modding queues forum");

        /// <summary>
        /// "Having trouble getting feedback? Why not ask in a mod queue!"
        /// </summary>
        public static LocalisableString ModdingQueuesForumDescription => new TranslatableString(getKey(@"modding_queues_forum_description"), @"Having trouble getting feedback? Why not ask in a mod queue!");

        /// <summary>
        /// "Where would you like to post your beatmap?"
        /// </summary>
        public static LocalisableString BeatmapSubmissionTargetCaption => new TranslatableString(getKey(@"beatmap_submission_target_caption"), @"Where would you like to post your beatmap?");

        /// <summary>
        /// "Works in Progress / Help (incomplete, not ready for ranking)"
        /// </summary>
        public static LocalisableString BeatmapSubmissionTargetWIP => new TranslatableString(getKey(@"beatmap_submission_target_wip"), @"Works in Progress / Help (incomplete, not ready for ranking)");

        /// <summary>
        /// "Pending (complete, ready for ranking)"
        /// </summary>
        public static LocalisableString BeatmapSubmissionTargetPending => new TranslatableString(getKey(@"beatmap_submission_target_pending"), @"Pending (complete, ready for ranking)");

        /// <summary>
        /// "Unranked (complete, not intended for ranking)"
        /// </summary>
        public static LocalisableString BeatmapSubmissionTargetUnranked => new TranslatableString(getKey(@"beatmap_submission_target_unranked"), @"Unranked (complete, not intended for ranking)");

        /// <summary>
        /// "Song"
        /// </summary>
        public static LocalisableString Song => new TranslatableString(getKey(@"song"), @"Song");

        /// <summary>
        /// "New song"
        /// </summary>
        public static LocalisableString NewSong => new TranslatableString(getKey(@"new_song"), @"New song");

        /// <summary>
        /// "{0} map|{0} maps"
        /// </summary>
        public static LocalisableString SongMapsCount(int quantity) => new PluralisableString(new TranslatableString(getKey(@"song_maps_count"), @"{0} map|{0} maps", quantity), quantity, '|');

        /// <summary>
        /// "This beatmap contains explicit content"
        /// </summary>
        public static LocalisableString ExplicitContent => new TranslatableString(getKey(@"explicit_content"), @"This beatmap contains explicit content");

        /// <summary>
        /// "Load in browser after submission"
        /// </summary>
        public static LocalisableString LoadInBrowserAfterSubmission => new TranslatableString(getKey(@"load_in_browser_after_submission"), @"Load in browser after submission");

        /// <summary>
        /// "Note: In order to make it possible for users of all type!beat versions to enjoy your beatmap, it will be exported in a backwards-compatible format. While we have made efforts to ensure that this process keeps the beatmap playable in its intended form, some data related to features that previous versions of type!beat do not support may be lost"
        /// </summary>
        public static LocalisableString LegacyExportDisclaimer => new TranslatableString(getKey(@"legacy_export_disclaimer"), @"Note: In order to make it possible for users of all type!beat versions to enjoy your beatmap, it will be exported in a backwards-compatible format. While we have made efforts to ensure that this process keeps the beatmap playable in its intended form, some data related to features that previous versions of type!beat do not support may be lost");

        /// <summary>
        /// "Empty beatmaps cannot be submitted"
        /// </summary>
        public static LocalisableString EmptyBeatmapsCannotBeSubmitted => new TranslatableString(getKey(@"empty_beatmaps_cannot_be_submitted"), @"Empty beatmaps cannot be submitted");

        /// <summary>
        /// "Set the song's language in Setup first"
        /// </summary>
        public static LocalisableString LanguageMustBeSetBeforeSubmission => new TranslatableString(getKey(@"language_must_be_set_before_submission"),
            @"Set the song's language in Setup first");

        /// <summary>
        /// "Update beatmap!"
        /// </summary>
        public static LocalisableString UpdateBeatmap => new TranslatableString(getKey(@"update_beatmap"), @"Update beatmap!");

        /// <summary>
        /// "Upload NEW beatmap!"
        /// </summary>
        public static LocalisableString UploadNewBeatmap => new TranslatableString(getKey(@"upload_new_beatmap"), @"Upload NEW beatmap!");

        /// <summary>
        /// "Not submitted: the latest version of this map is by {0}. Get it first, then submit again."
        /// </summary>
        public static LocalisableString BehindVersionBy(string uploader) => new TranslatableString(getKey(@"behind_version_by"),
            @"Not submitted: the latest version of this map is by {0}. Get it first, then submit again.", uploader);

        /// <summary>
        /// "Not submitted: your copy may not have everything that is online. Get the latest version first, then submit again."
        /// </summary>
        public static LocalisableString BehindLatestVersion => new TranslatableString(getKey(@"behind_latest_version"),
            @"Not submitted: your copy may not have everything that is online. Get the latest version first, then submit again.");

        /// <summary>
        /// "Nothing was sent. Your difficulties are the same online."
        /// </summary>
        public static LocalisableString NothingToSend => new TranslatableString(getKey(@"nothing_to_send"),
            @"Nothing was sent. Your difficulties are the same online.");

        /// <summary>
        /// "Submitted, but your copy is not on the new version yet. Get the latest to bring it there."
        /// </summary>
        public static LocalisableString GetLatestLater => new TranslatableString(getKey(@"get_latest_later"),
            @"Submitted, but your copy is not on the new version yet. Get the latest to bring it there.");

        /// <summary>
        /// "Your changes to {0} were not sent. It isn't yours."
        /// </summary>
        public static LocalisableString ChangesNotSent(string difficulty) => new TranslatableString(getKey(@"changes_not_sent"),
            @"Your changes to {0} were not sent. It isn't yours.", difficulty);

        /// <summary>
        /// "{0} was not sent. Only the map's owner can add a difficulty."
        /// </summary>
        public static LocalisableString NewDifficultyNotSent(string difficulty) => new TranslatableString(getKey(@"new_difficulty_not_sent"),
            @"{0} was not sent. Only the map's owner can add a difficulty.", difficulty);

        /// <summary>
        /// "{0} stays on the map. Only the map's owner can remove a difficulty."
        /// </summary>
        public static LocalisableString DeletionNotSent(string difficulty) => new TranslatableString(getKey(@"deletion_not_sent"),
            @"{0} stays on the map. Only the map's owner can remove a difficulty.", difficulty);

        /// <summary>
        /// "Your changes to the audio were not sent. Only the map's owner can change it."
        /// </summary>
        public static LocalisableString AudioNotSent => new TranslatableString(getKey(@"audio_not_sent"),
            @"Your changes to the audio were not sent. Only the map's owner can change it.");

        /// <summary>
        /// "Your changes to the video were not sent. Only the map's owner can change it."
        /// </summary>
        public static LocalisableString VideoNotSent => new TranslatableString(getKey(@"video_not_sent"),
            @"Your changes to the video were not sent. Only the map's owner can change it.");

        /// <summary>
        /// "Your changes to the song details, such as the title, tags or volume, were not sent. They belong to the whole map."
        /// </summary>
        public static LocalisableString SongDetailsNotSent => new TranslatableString(getKey(@"song_details_not_sent"),
            @"Your changes to the song details, such as the title, tags or volume, were not sent. They belong to the whole map.");

        /// <summary>
        /// "Your changes to the background the map shares were not sent. Only the map's owner can change it."
        /// </summary>
        public static LocalisableString SharedBackgroundNotSent => new TranslatableString(getKey(@"shared_background_not_sent"),
            @"Your changes to the background the map shares were not sent. Only the map's owner can change it.");

        /// <summary>
        /// "Your changes to other files of the map, such as its font, were not sent. Only the map's owner can change them."
        /// </summary>
        public static LocalisableString OtherFilesNotSent => new TranslatableString(getKey(@"other_files_not_sent"),
            @"Your changes to other files of the map, such as its font, were not sent. Only the map's owner can change them.");

        /// <summary>
        /// "The map already has a difficulty called "{0}". Give yours another name, then submit again."
        /// </summary>
        public static LocalisableString DifficultyNameTaken(string difficulty) => new TranslatableString(getKey(@"difficulty_name_taken"),
            @"The map already has a difficulty called ""{0}"". Give yours another name, then submit again.", difficulty);

        /// <summary>
        /// "Not submitted: the name of the file {0} can't be sent. Rename the difficulty, then submit again."
        /// </summary>
        public static LocalisableString FileNameNotSendable(string filename) => new TranslatableString(getKey(@"file_name_not_sendable"),
            @"Not submitted: the name of the file {0} can't be sent. Rename the difficulty, then submit again.", filename);

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
