// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// What an <see cref="IReviewCopySource"/> is doing, for the review tray. Compared by value, so setting the same state
    /// again does not notify.
    /// </summary>
    /// <param name="Phase">The stage it is at.</param>
    /// <param name="Progress">While <see cref="ReviewCopyPhase.Fetching"/>, how much has arrived (0 to 1), or null before
    /// the server says how much there is.</param>
    /// <param name="Message">While <see cref="ReviewCopyPhase.Failed"/>, why, for the player.</param>
    public sealed record ReviewCopyState(ReviewCopyPhase Phase, float? Progress = null, string? Message = null)
    {
        public static readonly ReviewCopyState IDLE = new ReviewCopyState(ReviewCopyPhase.Idle);

        public static readonly ReviewCopyState BUILDING = new ReviewCopyState(ReviewCopyPhase.Building);

        public static ReviewCopyState Fetching(float? progress = null) => new ReviewCopyState(ReviewCopyPhase.Fetching, progress);

        public static ReviewCopyState Failed(string message) => new ReviewCopyState(ReviewCopyPhase.Failed, Message: message);
    }

    public enum ReviewCopyPhase
    {
        /// <summary>
        /// Nothing in progress. The copy in hand, if any, is <see cref="IReviewCopySource.Copy"/>.
        /// </summary>
        Idle,

        /// <summary>
        /// Making the copy from files already here (the disk cache, or a download that just finished). No network.
        /// </summary>
        Building,

        /// <summary>
        /// Downloading the upload.
        /// </summary>
        Fetching,

        /// <summary>
        /// The last attempt failed; <see cref="ReviewCopyState.Message"/> says why. Asking again starts over.
        /// </summary>
        Failed,
    }
}
