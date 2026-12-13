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
        /// "Your copy of this map differs from the uploaded one. Update it to review (this replaces your copy)."
        /// </summary>
        public static LocalisableString OutOfDate => new TranslatableString(getKey(@"out_of_date"), @"Your copy of this map differs from the uploaded one. Update it to review (this replaces your copy).");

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
        /// "Update map"
        /// </summary>
        public static LocalisableString UpdateMap => new TranslatableString(getKey(@"update_map"), @"Update map");

        /// <summary>
        /// "Updating replaces your copy of the map, along with any changes you made to it."
        /// </summary>
        public static LocalisableString UpdateMapReplacesChanges => new TranslatableString(getKey(@"update_map_replaces_changes"),
            @"Updating replaces your copy of the map, along with any changes you made to it.");

        /// <summary>
        /// "Discard changes and review"
        /// </summary>
        public static LocalisableString DiscardChangesAndReview => new TranslatableString(getKey(@"discard_changes_and_review"), @"Discard changes and review");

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
