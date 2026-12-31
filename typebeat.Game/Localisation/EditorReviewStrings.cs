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
        /// "Sign in to review maps"
        /// </summary>
        public static LocalisableString SignInToReview => new TranslatableString(getKey(@"sign_in_to_review"), @"Sign in to review maps");

        /// <summary>
        /// "Only uploaded maps can be reviewed"
        /// </summary>
        public static LocalisableString SetNotUploaded => new TranslatableString(getKey(@"set_not_uploaded"), @"Only uploaded maps can be reviewed");

        /// <summary>
        /// "Only uploaded difficulties can be reviewed"
        /// </summary>
        public static LocalisableString DifficultyNotUploaded => new TranslatableString(getKey(@"difficulty_not_uploaded"), @"Only uploaded difficulties can be reviewed");

        /// <summary>
        /// "Reviews are still loading"
        /// </summary>
        public static LocalisableString StillLoading => new TranslatableString(getKey(@"still_loading"), @"Reviews are still loading");

        /// <summary>
        /// "Reviews aren't available for this map"
        /// </summary>
        public static LocalisableString ReviewsUnavailable => new TranslatableString(getKey(@"reviews_unavailable"), @"Reviews aren't available for this map");

        /// <summary>
        /// "You can't review your own map"
        /// </summary>
        public static LocalisableString OwnMap => new TranslatableString(getKey(@"own_map"), @"You can't review your own map");

        /// <summary>
        /// "This map can't be reviewed right now"
        /// </summary>
        public static LocalisableString NotReviewable => new TranslatableString(getKey(@"not_reviewable"), @"This map can't be reviewed right now");

        /// <summary>
        /// "Your copy no longer matches the server's map"
        /// </summary>
        public static LocalisableString OutOfDate => new TranslatableString(getKey(@"out_of_date"), @"Your copy no longer matches the server's map");

        /// <summary>
        /// "A newer version of this map was uploaded"
        /// </summary>
        public static LocalisableString NewerUploadWhileReviewing => new TranslatableString(getKey(@"newer_upload_while_reviewing"),
            @"A newer version of this map was uploaded");

        /// <summary>
        /// "This difficulty is no longer part of the map"
        /// </summary>
        public static LocalisableString DifficultyNotLive => new TranslatableString(getKey(@"difficulty_not_live"), @"This difficulty is no longer part of the map");

        /// <summary>
        /// "Review must be done on the original map"
        /// </summary>
        public static LocalisableString NeedsMapAsUploaded => new TranslatableString(getKey(@"needs_map_as_uploaded"), @"Review must be done on the original map");

        /// <summary>
        /// "Something went wrong. Try again in a moment"
        /// </summary>
        public static LocalisableString WriteFailed => new TranslatableString(getKey(@"write_failed"), @"Something went wrong. Try again in a moment");

        /// <summary>
        /// "That review or flag no longer exists"
        /// </summary>
        public static LocalisableString NoLongerExists => new TranslatableString(getKey(@"no_longer_exists"), @"That review or flag no longer exists");

        /// <summary>
        /// "max flag limit reached"
        /// </summary>
        public static LocalisableString ReviewFull => new TranslatableString(getKey(@"review_full"), @"max flag limit reached");

        /// <summary>
        /// "Your review is full ({0} flags)"
        /// </summary>
        public static LocalisableString ReviewFullSent(int limit) => new TranslatableString(getKey(@"review_full_sent"), @"Your review is full ({0} flags)", limit);

        /// <summary>
        /// "Review sent"
        /// </summary>
        public static LocalisableString ReviewSent => new TranslatableString(getKey(@"review_sent"), @"Review sent");

        /// <summary>
        /// "Flag withdrawn"
        /// </summary>
        public static LocalisableString FlagWithdrawn => new TranslatableString(getKey(@"flag_withdrawn"), @"Flag withdrawn");

        /// <summary>
        /// "Flag updated"
        /// </summary>
        public static LocalisableString FlagEdited => new TranslatableString(getKey(@"flag_edited"), @"Flag updated");

        /// <summary>
        /// "Flag moved. Submit your review to send it again"
        /// </summary>
        public static LocalisableString FlagMoved => new TranslatableString(getKey(@"flag_moved"), @"Flag moved. Submit your review to send it again");

        /// <summary>
        /// "Marked fixed"
        /// </summary>
        public static LocalisableString FlagFixed => new TranslatableString(getKey(@"flag_fixed"), @"Marked fixed");

        /// <summary>
        /// "Marked won't fix"
        /// </summary>
        public static LocalisableString FlagWontFix => new TranslatableString(getKey(@"flag_wont_fix"), @"Marked won't fix");

        /// <summary>
        /// "Flag reopened"
        /// </summary>
        public static LocalisableString FlagReopened => new TranslatableString(getKey(@"flag_reopened"), @"Flag reopened");

        /// <summary>
        /// "About an older version of this difficulty"
        /// </summary>
        public static LocalisableString FlagOutdated => new TranslatableString(getKey(@"flag_outdated"), @"About an older version of this difficulty");

        /// <summary>
        /// "Review hidden"
        /// </summary>
        public static LocalisableString ReviewHidden => new TranslatableString(getKey(@"review_hidden"), @"Review hidden");

        /// <summary>
        /// "Review shown"
        /// </summary>
        public static LocalisableString ReviewShown => new TranslatableString(getKey(@"review_shown"), @"Review shown");

        /// <summary>
        /// "Review deleted"
        /// </summary>
        public static LocalisableString ReviewDeleted => new TranslatableString(getKey(@"review_deleted"), @"Review deleted");

        /// <summary>
        /// "Updating {0}"
        /// </summary>
        public static LocalisableString UpdatingMap(string title) => new TranslatableString(getKey(@"updating_map"), @"Updating {0}", title);

        /// <summary>
        /// "{0} is already updating"
        /// </summary>
        public static LocalisableString AlreadyUpdatingMap(string title) => new TranslatableString(getKey(@"already_updating_map"), @"{0} is already updating", title);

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
        /// "Sign in to see and write reviews"
        /// </summary>
        public static LocalisableString SignInToSeeReviews => new TranslatableString(getKey(@"sign_in_to_see_reviews"), @"Sign in to see and write reviews");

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
        /// "Your local map differs from the server's map"
        /// </summary>
        public static LocalisableString LocalCopyDiffers => new TranslatableString(getKey(@"local_copy_differs"), @"Your local map differs from the server's map");

        /// <summary>
        /// "Your changes started from v{0}"
        /// </summary>
        public static LocalisableString ChangesFromOlderVersion(int version) => new TranslatableString(getKey(@"changes_from_older_version"),
            @"Your changes started from v{0}", version);

        /// <summary>
        /// "Your changes started from an older version"
        /// </summary>
        public static LocalisableString ChangesFromOlderVersionUnnumbered => new TranslatableString(getKey(@"changes_from_older_version_unnumbered"),
            @"Your changes started from an older version");

        /// <summary>
        /// "Discard changes"
        /// </summary>
        public static LocalisableString DiscardChanges => new TranslatableString(getKey(@"discard_changes"), @"Discard changes");

        /// <summary>
        /// "Overwrite your copy with the server's map? Your changes are lost"
        /// </summary>
        public static LocalisableString DiscardSavedChangesConfirm => new TranslatableString(getKey(@"discard_saved_changes_confirm"),
            @"Overwrite your copy with the server's map? Your changes are lost");

        /// <summary>
        /// "Convert local changes to review flags"
        /// </summary>
        public static LocalisableString ConvertLocalChanges => new TranslatableString(getKey(@"convert_local_changes"), @"Convert local changes to review flags");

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
        /// "{0} flags created from your changes"
        /// </summary>
        public static LocalisableString ConvertedFlags(int count) => count == 1
            ? new TranslatableString(getKey(@"converted_flags_one"), @"1 flag created from your changes")
            : new TranslatableString(getKey(@"converted_flags"), @"{0} flags created from your changes", count);

        /// <summary>
        /// "max flag limit reached, {0} changes left out"
        /// </summary>
        public static LocalisableString ConvertedDropped(int count) => count == 1
            ? new TranslatableString(getKey(@"converted_dropped_one"), @"max flag limit reached, 1 change left out")
            : new TranslatableString(getKey(@"converted_dropped"), @"max flag limit reached, {0} changes left out", count);

        /// <summary>
        /// "{0} changes were already flagged"
        /// </summary>
        public static LocalisableString ConvertedAlreadySaid(int count) => count == 1
            ? new TranslatableString(getKey(@"converted_already_said_one"), @"1 change was already flagged")
            : new TranslatableString(getKey(@"converted_already_said"), @"{0} changes were already flagged", count);

        /// <summary>
        /// "All your changes are already flagged"
        /// </summary>
        public static LocalisableString NothingNewToConvert => new TranslatableString(getKey(@"nothing_new_to_convert"),
            @"All your changes are already flagged");

        /// <summary>
        /// "Nothing to convert, your local map matches the server's map"
        /// </summary>
        public static LocalisableString NothingToConvert => new TranslatableString(getKey(@"nothing_to_convert"),
            @"Nothing to convert, your local map matches the server's map");

        /// <summary>
        /// "Couldn't convert your changes"
        /// </summary>
        public static LocalisableString ConvertFailed => new TranslatableString(getKey(@"convert_failed"), @"Couldn't convert your changes");

        /// <summary>
        /// "This kind of map can't be converted"
        /// </summary>
        public static LocalisableString ConvertUnavailable => new TranslatableString(getKey(@"convert_unavailable"), @"This kind of map can't be converted");

        /// <summary>
        /// "The map was updated while converting, try again"
        /// </summary>
        public static LocalisableString MapChangedWhileConverting => new TranslatableString(getKey(@"map_changed_while_converting"),
            @"The map was updated while converting, try again");

        /// <summary>
        /// "Your copy is an older version of the map"
        /// </summary>
        public static LocalisableString OlderVersion => new TranslatableString(getKey(@"older_version"), @"Your copy is an older version of the map");

        /// <summary>
        /// "Update my copy"
        /// </summary>
        public static LocalisableString UpdateMyCopy => new TranslatableString(getKey(@"update_my_copy"), @"Update my copy");

        /// <summary>
        /// "now reviewing (v{0})"
        /// </summary>
        public static LocalisableString ReviewingUploadedMap(int version) => new TranslatableString(getKey(@"reviewing_uploaded_map"),
            @"now reviewing (v{0})", version);

        /// <summary>
        /// "Fetching the map..."
        /// </summary>
        public static LocalisableString FetchingUploadedMap => new TranslatableString(getKey(@"fetching_uploaded_map"), @"Fetching the map...");

        /// <summary>
        /// "Fetching the map ({0}%)..."
        /// </summary>
        public static LocalisableString FetchingUploadedMapProgress(int percent) => new TranslatableString(getKey(@"fetching_uploaded_map_progress"),
            @"Fetching the map ({0}%)...", percent);

        /// <summary>
        /// "Cancel"
        /// </summary>
        public static LocalisableString CancelFetch => new TranslatableString(getKey(@"cancel_fetch"), @"Cancel");

        /// <summary>
        /// "Try again"
        /// </summary>
        public static LocalisableString TryAgain => new TranslatableString(getKey(@"try_again"), @"Try again");

        /// <summary>
        /// "This difficulty isn't on the server"
        /// </summary>
        public static LocalisableString ReviewingOtherDifficulty => new TranslatableString(getKey(@"reviewing_other_difficulty"), @"This difficulty isn't on the server");

        /// <summary>
        /// "Your unsaved changes are kept"
        /// </summary>
        public static LocalisableString HeldEditsKept => new TranslatableString(getKey(@"held_edits_kept"),
            @"Your unsaved changes are kept");

        /// <summary>
        /// "Restored unsaved changes"
        /// </summary>
        public static LocalisableString HeldEditsRestored => new TranslatableString(getKey(@"held_edits_restored"), @"Restored unsaved changes");

        /// <summary>
        /// "Restored unsaved changes, but this difficulty changed since then, so check them before saving"
        /// </summary>
        public static LocalisableString HeldEditsRestoredChanged => new TranslatableString(getKey(@"held_edits_restored_changed"),
            @"Restored unsaved changes, but this difficulty changed since then, so check them before saving");

        /// <summary>
        /// "Updating overwrites your copy and loses your unsaved changes on {0}"
        /// </summary>
        public static LocalisableString UpdateLosesHeldEdits(string difficulties) => new TranslatableString(getKey(@"update_loses_held_edits"),
            @"Updating overwrites your copy and loses your unsaved changes on {0}", difficulties);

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
        /// "No reviews yet"
        /// </summary>
        public static LocalisableString NoReviewsYet => new TranslatableString(getKey(@"no_reviews_yet"), @"No reviews yet");

        /// <summary>
        /// "Show flags"
        /// </summary>
        public static LocalisableString ShowFlags => new TranslatableString(getKey(@"show_flags"), @"Show flags");

        /// <summary>
        /// "Hide flags"
        /// </summary>
        public static LocalisableString HideFlags => new TranslatableString(getKey(@"hide_flags"), @"Hide flags");

        /// <summary>
        /// "Hide review"
        /// </summary>
        public static LocalisableString HideReview => new TranslatableString(getKey(@"hide_review"), @"Hide review");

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
        /// "1 unsent flag" or "{0} unsent flags"
        /// </summary>
        public static LocalisableString UnsentCount(int count) => count == 1
            ? new TranslatableString(getKey(@"unsent_count_one"), @"1 unsent flag")
            : new TranslatableString(getKey(@"unsent_count"), @"{0} unsent flags", count);

        /// <summary>
        /// "Your flags can't be sent right now"
        /// </summary>
        public static LocalisableString UnsentKept => new TranslatableString(getKey(@"unsent_kept"), @"Your flags can't be sent right now");

        /// <summary>
        /// "1 flag was removed" or "{0} flags were removed"
        /// </summary>
        public static LocalisableString DiscardedDrafts(int count) => count == 1
            ? new TranslatableString(getKey(@"discarded_drafts_one"), @"1 flag was removed")
            : new TranslatableString(getKey(@"discarded_drafts"), @"{0} flags were removed", count);

        /// <summary>
        /// "Delete your review?"
        /// </summary>
        public static LocalisableString DeleteOwnReviewConfirm => new TranslatableString(getKey(@"delete_own_review_confirm"), @"Delete your review?");

        /// <summary>
        /// "Delete {0}'s review?"
        /// </summary>
        public static LocalisableString DeleteOthersReviewConfirm(string name) => new TranslatableString(getKey(@"delete_others_review_confirm"),
            @"Delete {0}'s review?", name);

        /// <summary>
        /// "Show answered flags"
        /// </summary>
        public static LocalisableString ShowAnsweredFlags => new TranslatableString(getKey(@"show_answered_flags"), @"Show answered flags");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}
