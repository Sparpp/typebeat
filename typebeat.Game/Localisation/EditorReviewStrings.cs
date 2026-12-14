// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    /// <summary>
    /// What the editor tells the player about map reviews: why placing flags cannot start, and the
    /// feedback for each review write.
    /// </summary>
    public static class EditorReviewStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.EditorReview";

        /// <summary>
        /// "Sign in to review maps."
        /// </summary>
        public static LocalisableString SignInToReview => new TranslatableString(getKey(@"sign_in_to_review"), @"Sign in to review maps.");

        /// <summary>
        /// "This map hasn't been uploaded, so it can't be reviewed."
        /// </summary>
        public static LocalisableString SetNotUploaded => new TranslatableString(getKey(@"set_not_uploaded"), @"This map hasn't been uploaded, so it can't be reviewed.");

        /// <summary>
        /// "This difficulty hasn't been uploaded, so it can't be reviewed."
        /// </summary>
        public static LocalisableString DifficultyNotUploaded => new TranslatableString(getKey(@"difficulty_not_uploaded"), @"This difficulty hasn't been uploaded, so it can't be reviewed.");

        /// <summary>
        /// "Reviews are still loading."
        /// </summary>
        public static LocalisableString StillLoading => new TranslatableString(getKey(@"still_loading"), @"Reviews are still loading.");

        /// <summary>
        /// "Reviews aren't available for this map."
        /// </summary>
        public static LocalisableString ReviewsUnavailable => new TranslatableString(getKey(@"reviews_unavailable"), @"Reviews aren't available for this map.");

        /// <summary>
        /// "You can't review your own map."
        /// </summary>
        public static LocalisableString OwnMap => new TranslatableString(getKey(@"own_map"), @"You can't review your own map.");

        /// <summary>
        /// "This map can't be reviewed right now."
        /// </summary>
        public static LocalisableString NotReviewable => new TranslatableString(getKey(@"not_reviewable"), @"This map can't be reviewed right now.");

        /// <summary>
        /// "Your copy no longer matches the uploaded map."
        /// </summary>
        public static LocalisableString OutOfDate => new TranslatableString(getKey(@"out_of_date"), @"Your copy no longer matches the uploaded map.");

        /// <summary>
        /// "A newer version of this map was uploaded, so you're back on your own copy."
        /// </summary>
        public static LocalisableString NewerUploadWhileReviewing => new TranslatableString(getKey(@"newer_upload_while_reviewing"),
            @"A newer version of this map was uploaded, so you're back on your own copy.");

        /// <summary>
        /// "This difficulty is no longer part of the map."
        /// </summary>
        public static LocalisableString DifficultyNotLive => new TranslatableString(getKey(@"difficulty_not_live"), @"This difficulty is no longer part of the map.");

        /// <summary>
        /// "Reviewing needs this map exactly as uploaded."
        /// </summary>
        public static LocalisableString NeedsMapAsUploaded => new TranslatableString(getKey(@"needs_map_as_uploaded"), @"Reviewing needs this map exactly as uploaded.");

        /// <summary>
        /// "Something went wrong. Try again in a moment."
        /// </summary>
        public static LocalisableString WriteFailed => new TranslatableString(getKey(@"write_failed"), @"Something went wrong. Try again in a moment.");

        /// <summary>
        /// "That review or flag no longer exists."
        /// </summary>
        public static LocalisableString NoLongerExists => new TranslatableString(getKey(@"no_longer_exists"), @"That review or flag no longer exists.");

        /// <summary>
        /// "A review can hold at most {0} flags. Send or remove some of your unsent flags first."
        /// </summary>
        public static LocalisableString ReviewFull(int limit) => new TranslatableString(getKey(@"review_full"),
            @"A review can hold at most {0} flags. Send or remove some of your unsent flags first.", limit);

        /// <summary>
        /// "Your review already holds {0} flags, the most it can."
        /// </summary>
        public static LocalisableString ReviewFullSent(int limit) => new TranslatableString(getKey(@"review_full_sent"), @"Your review already holds {0} flags, the most it can.", limit);

        /// <summary>
        /// "Review sent."
        /// </summary>
        public static LocalisableString ReviewSent => new TranslatableString(getKey(@"review_sent"), @"Review sent.");

        /// <summary>
        /// "Flag withdrawn."
        /// </summary>
        public static LocalisableString FlagWithdrawn => new TranslatableString(getKey(@"flag_withdrawn"), @"Flag withdrawn.");

        /// <summary>
        /// "Flag moved. Submit your review to send it again."
        /// </summary>
        public static LocalisableString FlagMoved => new TranslatableString(getKey(@"flag_moved"), @"Flag moved. Submit your review to send it again.");

        /// <summary>
        /// "Marked fixed."
        /// </summary>
        public static LocalisableString FlagFixed => new TranslatableString(getKey(@"flag_fixed"), @"Marked fixed.");

        /// <summary>
        /// "Marked won't fix."
        /// </summary>
        public static LocalisableString FlagWontFix => new TranslatableString(getKey(@"flag_wont_fix"), @"Marked won't fix.");

        /// <summary>
        /// "Flag opened again."
        /// </summary>
        public static LocalisableString FlagReopened => new TranslatableString(getKey(@"flag_reopened"), @"Flag opened again.");

        /// <summary>
        /// "Review hidden."
        /// </summary>
        public static LocalisableString ReviewHidden => new TranslatableString(getKey(@"review_hidden"), @"Review hidden.");

        /// <summary>
        /// "Review shown again."
        /// </summary>
        public static LocalisableString ReviewShown => new TranslatableString(getKey(@"review_shown"), @"Review shown again.");

        /// <summary>
        /// "Review deleted."
        /// </summary>
        public static LocalisableString ReviewDeleted => new TranslatableString(getKey(@"review_deleted"), @"Review deleted.");

        /// <summary>
        /// "Updating {0}. Open the editor again when it finishes."
        /// </summary>
        public static LocalisableString UpdatingMap(string title) => new TranslatableString(getKey(@"updating_map"), @"Updating {0}. Open the editor again when it finishes.", title);

        /// <summary>
        /// "{0} is already updating. Open the editor again when it finishes."
        /// </summary>
        public static LocalisableString AlreadyUpdatingMap(string title) => new TranslatableString(getKey(@"already_updating_map"), @"{0} is already updating. Open the editor again when it finishes.", title);

        /// <summary>
        /// "review"
        /// </summary>
        public static LocalisableString ReviewButton => new TranslatableString(getKey(@"review_button"), @"review");

        /// <summary>
        /// "reviewing"
        /// </summary>
        public static LocalisableString ReviewButtonPlacing => new TranslatableString(getKey(@"review_button_placing"), @"reviewing");

        /// <summary>
        /// "Loading reviews..."
        /// </summary>
        public static LocalisableString LoadingReviews => new TranslatableString(getKey(@"loading_reviews"), @"Loading reviews...");

        /// <summary>
        /// "Sign in to see and write reviews."
        /// </summary>
        public static LocalisableString SignInToSeeReviews => new TranslatableString(getKey(@"sign_in_to_see_reviews"), @"Sign in to see and write reviews.");

        /// <summary>
        /// "Your review"
        /// </summary>
        public static LocalisableString YourReview => new TranslatableString(getKey(@"your_review"), @"Your review");

        /// <summary>
        /// "Start a review"
        /// </summary>
        public static LocalisableString StartReview => new TranslatableString(getKey(@"start_review"), @"Start a review");

        /// <summary>
        /// "Continue"
        /// </summary>
        public static LocalisableString ContinueReview => new TranslatableString(getKey(@"continue_review"), @"Continue");

        /// <summary>
        /// "Submit"
        /// </summary>
        public static LocalisableString SubmitReview => new TranslatableString(getKey(@"submit_review"), @"Submit");

        /// <summary>
        /// "Stop reviewing"
        /// </summary>
        public static LocalisableString StopReviewing => new TranslatableString(getKey(@"stop_reviewing"), @"Stop reviewing");

        /// <summary>
        /// "Delete my review"
        /// </summary>
        public static LocalisableString DeleteMyReview => new TranslatableString(getKey(@"delete_my_review"), @"Delete my review");

        /// <summary>
        /// "Your local map differs from the uploaded map."
        /// </summary>
        public static LocalisableString LocalCopyDiffers => new TranslatableString(getKey(@"local_copy_differs"), @"Your local map differs from the uploaded map.");

        /// <summary>
        /// "Your copy stays as it is while you review."
        /// </summary>
        public static LocalisableString LocalCopyStays => new TranslatableString(getKey(@"local_copy_stays"), @"Your copy stays as it is while you review.");

        /// <summary>
        /// "Your changes started from an older version (v{0})."
        /// </summary>
        public static LocalisableString ChangesFromOlderVersion(int version) => new TranslatableString(getKey(@"changes_from_older_version"),
            @"Your changes started from an older version (v{0}).", version);

        /// <summary>
        /// "Your changes started from an older version."
        /// </summary>
        public static LocalisableString ChangesFromOlderVersionUnnumbered => new TranslatableString(getKey(@"changes_from_older_version_unnumbered"),
            @"Your changes started from an older version.");

        /// <summary>
        /// "It isn't known which version your changes started from."
        /// </summary>
        public static LocalisableString ChangesBaseUnknown => new TranslatableString(getKey(@"changes_base_unknown"), @"It isn't known which version your changes started from.");

        /// <summary>
        /// "Discard changes"
        /// </summary>
        public static LocalisableString DiscardChanges => new TranslatableString(getKey(@"discard_changes"), @"Discard changes");

        /// <summary>
        /// "Replace your copy with the uploaded map? Your changes are lost."
        /// </summary>
        public static LocalisableString DiscardSavedChangesConfirm => new TranslatableString(getKey(@"discard_saved_changes_confirm"),
            @"Replace your copy with the uploaded map? Your changes are lost.");

        /// <summary>
        /// "Convert local changes to review"
        /// </summary>
        public static LocalisableString ConvertLocalChanges => new TranslatableString(getKey(@"convert_local_changes"), @"Convert local changes to review");

        /// <summary>
        /// "Converting your local changes..."
        /// </summary>
        public static LocalisableString ConvertingLocalChanges => new TranslatableString(getKey(@"converting_local_changes"), @"Converting your local changes...");

        /// <summary>
        /// "Your changes started from an older version of this map, so converting them also flags what the mapper has changed since, as if it should be undone. Convert anyway?"
        /// </summary>
        public static LocalisableString ConvertOlderChangesConfirm => new TranslatableString(getKey(@"convert_older_changes_confirm"),
            @"Your changes started from an older version of this map, so converting them also flags what the mapper has changed since, as if it should be undone. Convert anyway?");

        /// <summary>
        /// "{0} flags came from your local changes. Check them before you send."
        /// </summary>
        public static LocalisableString ConvertedFlags(int count) => count == 1
            ? new TranslatableString(getKey(@"converted_flags_one"), @"1 flag came from your local changes. Check it before you send.")
            : new TranslatableString(getKey(@"converted_flags"), @"{0} flags came from your local changes. Check them before you send.", count);

        /// <summary>
        /// "{0} changes were grouped into broader flags so they fit in your review."
        /// </summary>
        public static LocalisableString ConvertedMerged(int count) => count == 1
            ? new TranslatableString(getKey(@"converted_merged_one"), @"1 change was grouped into a broader flag so it fits in your review.")
            : new TranslatableString(getKey(@"converted_merged"), @"{0} changes were grouped into broader flags so they fit in your review.", count);

        /// <summary>
        /// "{0} changes were left out: your review has no room for more flags."
        /// </summary>
        public static LocalisableString ConvertedDropped(int count) => count == 1
            ? new TranslatableString(getKey(@"converted_dropped_one"), @"1 change was left out: your review has no room for more flags.")
            : new TranslatableString(getKey(@"converted_dropped"), @"{0} changes were left out: your review has no room for more flags.", count);

        /// <summary>
        /// "{0} changes were left out: your review already has flags for them."
        /// </summary>
        public static LocalisableString ConvertedAlreadySaid(int count) => count == 1
            ? new TranslatableString(getKey(@"converted_already_said_one"), @"1 change was left out: your review already has a flag for it.")
            : new TranslatableString(getKey(@"converted_already_said"), @"{0} changes were left out: your review already has flags for them.", count);

        /// <summary>
        /// "Your review already has flags for all of your local changes, so there was nothing to add."
        /// </summary>
        public static LocalisableString NothingNewToConvert => new TranslatableString(getKey(@"nothing_new_to_convert"),
            @"Your review already has flags for all of your local changes, so there was nothing to add.");

        /// <summary>
        /// "Your local map matches the uploaded map, so there was nothing to convert."
        /// </summary>
        public static LocalisableString NothingToConvert => new TranslatableString(getKey(@"nothing_to_convert"),
            @"Your local map matches the uploaded map, so there was nothing to convert.");

        /// <summary>
        /// "Your local changes couldn't be converted."
        /// </summary>
        public static LocalisableString ConvertFailed => new TranslatableString(getKey(@"convert_failed"), @"Your local changes couldn't be converted.");

        /// <summary>
        /// "Changes to this kind of map can't be converted to a review."
        /// </summary>
        public static LocalisableString ConvertUnavailable => new TranslatableString(getKey(@"convert_unavailable"), @"Changes to this kind of map can't be converted to a review.");

        /// <summary>
        /// "The map was updated while your changes were being converted. Try again."
        /// </summary>
        public static LocalisableString MapChangedWhileConverting => new TranslatableString(getKey(@"map_changed_while_converting"),
            @"The map was updated while your changes were being converted. Try again.");

        /// <summary>
        /// "Your copy is an older version of this map (v{0})."
        /// </summary>
        public static LocalisableString OlderVersion(int version) => new TranslatableString(getKey(@"older_version"), @"Your copy is an older version of this map (v{0}).", version);

        /// <summary>
        /// "Your copy is an older version of this map."
        /// </summary>
        public static LocalisableString OlderVersionUnnumbered => new TranslatableString(getKey(@"older_version_unnumbered"), @"Your copy is an older version of this map.");

        /// <summary>
        /// "Update my copy"
        /// </summary>
        public static LocalisableString UpdateMyCopy => new TranslatableString(getKey(@"update_my_copy"), @"Update my copy");

        /// <summary>
        /// "You're reviewing the uploaded map (v{0}). Your own copy is unchanged."
        /// </summary>
        public static LocalisableString ReviewingUploadedMap(int version) => new TranslatableString(getKey(@"reviewing_uploaded_map"),
            @"You're reviewing the uploaded map (v{0}). Your own copy is unchanged.", version);

        /// <summary>
        /// "Fetching the uploaded map..."
        /// </summary>
        public static LocalisableString FetchingUploadedMap => new TranslatableString(getKey(@"fetching_uploaded_map"), @"Fetching the uploaded map...");

        /// <summary>
        /// "Fetching the uploaded map ({0}%)..."
        /// </summary>
        public static LocalisableString FetchingUploadedMapProgress(int percent) => new TranslatableString(getKey(@"fetching_uploaded_map_progress"),
            @"Fetching the uploaded map ({0}%)...", percent);

        /// <summary>
        /// "Cancel"
        /// </summary>
        public static LocalisableString CancelFetch => new TranslatableString(getKey(@"cancel_fetch"), @"Cancel");

        /// <summary>
        /// "Try again"
        /// </summary>
        public static LocalisableString TryAgain => new TranslatableString(getKey(@"try_again"), @"Try again");

        /// <summary>
        /// "This difficulty isn't in the uploaded map, so you're reviewing {0}."
        /// </summary>
        public static LocalisableString ReviewingOtherDifficulty(string difficulty) => new TranslatableString(getKey(@"reviewing_other_difficulty"),
            @"This difficulty isn't in the uploaded map, so you're reviewing {0}.", difficulty);

        /// <summary>
        /// "Your unsaved changes are kept. They come back when you open this difficulty again."
        /// </summary>
        public static LocalisableString HeldEditsKept => new TranslatableString(getKey(@"held_edits_kept"),
            @"Your unsaved changes are kept. They come back when you open this difficulty again.");

        /// <summary>
        /// "Your unsaved changes from before your review are back."
        /// </summary>
        public static LocalisableString HeldEditsRestored => new TranslatableString(getKey(@"held_edits_restored"), @"Your unsaved changes from before your review are back.");

        /// <summary>
        /// "Your unsaved changes from before your review are back. This difficulty was changed since, so check them before saving."
        /// </summary>
        public static LocalisableString HeldEditsRestoredChanged => new TranslatableString(getKey(@"held_edits_restored_changed"),
            @"Your unsaved changes from before your review are back. This difficulty was changed since, so check them before saving.");

        /// <summary>
        /// "Updating replaces your copy, and your unsaved changes from before your review on {0} will be lost."
        /// </summary>
        public static LocalisableString UpdateLosesHeldEdits(string difficulties) => new TranslatableString(getKey(@"update_loses_held_edits"),
            @"Updating replaces your copy, and your unsaved changes from before your review on {0} will be lost.", difficulties);

        /// <summary>
        /// "This version"
        /// </summary>
        public static LocalisableString ThisVersion => new TranslatableString(getKey(@"this_version"), @"This version");

        /// <summary>
        /// "Earlier versions ({0})"
        /// </summary>
        public static LocalisableString EarlierVersions(int count) => new TranslatableString(getKey(@"earlier_versions"), @"Earlier versions ({0})", count);

        /// <summary>
        /// "Hidden ({0})"
        /// </summary>
        public static LocalisableString HiddenReviews(int count) => new TranslatableString(getKey(@"hidden_reviews"), @"Hidden ({0})", count);

        /// <summary>
        /// "No reviews yet."
        /// </summary>
        public static LocalisableString NoReviewsYet => new TranslatableString(getKey(@"no_reviews_yet"), @"No reviews yet.");

        /// <summary>
        /// "Hide"
        /// </summary>
        public static LocalisableString HideReview => new TranslatableString(getKey(@"hide_review"), @"Hide");

        /// <summary>
        /// "Unhide"
        /// </summary>
        public static LocalisableString UnhideReview => new TranslatableString(getKey(@"unhide_review"), @"Unhide");

        /// <summary>
        /// "Delete"
        /// </summary>
        public static LocalisableString DeleteReview => new TranslatableString(getKey(@"delete_review"), @"Delete");

        /// <summary>
        /// "Unknown player"
        /// </summary>
        public static LocalisableString UnknownPlayer => new TranslatableString(getKey(@"unknown_player"), @"Unknown player");

        /// <summary>
        /// "{0} (you)"
        /// </summary>
        public static LocalisableString OwnReviewAuthor(string name) => new TranslatableString(getKey(@"own_review_author"), @"{0} (you)", name);

        /// <summary>
        /// "v{0}"
        /// </summary>
        public static LocalisableString VersionNumber(int version) => new TranslatableString(getKey(@"version_number"), @"v{0}", version);

        /// <summary>
        /// "1 flag" or "{0} flags"
        /// </summary>
        public static LocalisableString FlagCount(int count) => count == 1
            ? new TranslatableString(getKey(@"flag_count_one"), @"1 flag")
            : new TranslatableString(getKey(@"flag_count"), @"{0} flags", count);

        /// <summary>
        /// "{0} here"
        /// </summary>
        public static LocalisableString FlagsHere(int count) => new TranslatableString(getKey(@"flags_here"), @"{0} here", count);

        /// <summary>
        /// "1 unsent flag" or "{0} unsent flags"
        /// </summary>
        public static LocalisableString UnsentCount(int count) => count == 1
            ? new TranslatableString(getKey(@"unsent_count_one"), @"1 unsent flag")
            : new TranslatableString(getKey(@"unsent_count"), @"{0} unsent flags", count);

        /// <summary>
        /// "{0} resolved"
        /// </summary>
        public static LocalisableString ResolvedCount(int count) => new TranslatableString(getKey(@"resolved_count"), @"{0} resolved", count);

        /// <summary>
        /// "+{0} new"
        /// </summary>
        public static LocalisableString AddedLaterCount(int count) => new TranslatableString(getKey(@"added_later_count"), @"+{0} new", count);

        /// <summary>
        /// "Your unsent flags are kept, but can't be sent while the map can't be reviewed."
        /// </summary>
        public static LocalisableString UnsentKept => new TranslatableString(getKey(@"unsent_kept"), @"Your unsent flags are kept, but can't be sent while the map can't be reviewed.");

        /// <summary>
        /// "1 unsent flag was for an older version and was removed." or "{0} unsent flags were for an older version and were removed."
        /// </summary>
        public static LocalisableString DiscardedDrafts(int count) => count == 1
            ? new TranslatableString(getKey(@"discarded_drafts_one"), @"1 unsent flag was for an older version and was removed.")
            : new TranslatableString(getKey(@"discarded_drafts"), @"{0} unsent flags were for an older version and were removed.", count);

        /// <summary>
        /// "Delete your review? Its flags are removed for good."
        /// </summary>
        public static LocalisableString DeleteOwnReviewConfirm => new TranslatableString(getKey(@"delete_own_review_confirm"), @"Delete your review? Its flags are removed for good.");

        /// <summary>
        /// "Delete {0}'s review? Its flags are removed for good."
        /// </summary>
        public static LocalisableString DeleteOthersReviewConfirm(string name) => new TranslatableString(getKey(@"delete_others_review_confirm"),
            @"Delete {0}'s review? Its flags are removed for good.", name);

        /// <summary>
        /// "Show answered flags"
        /// </summary>
        public static LocalisableString ShowAnsweredFlags => new TranslatableString(getKey(@"show_answered_flags"), @"Show answered flags");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
