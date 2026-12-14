// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Bindables;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Gets a reviewer the <see cref="ReviewCopy"/> of a set's latest upload: the one in hand when it still matches the
    /// listing, else one rebuilt from the disk cache with no network, else a fresh download. <see cref="ReviewCopySource"/>
    /// is the real one; tests of the review session use a fake.
    /// </summary>
    /// <remarks>Every member is called on the update thread, and <see cref="State"/> only changes there.</remarks>
    public interface IReviewCopySource : IDisposable
    {
        /// <summary>
        /// What the source is doing: idle, building, fetching with progress, or failed with a message.
        /// </summary>
        IBindable<ReviewCopyState> State { get; }

        /// <summary>
        /// The copy made last in this session, or null. The same object is handed out for as long as the upload does not
        /// change, so the local ids of its difficulties stay the same. A new upload replaces it only once its own copy is
        /// ready, so until then it can be older than the listing (check with <see cref="ReviewCopy.Matches"/>).
        /// </summary>
        ReviewCopy? Copy { get; }

        /// <summary>
        /// Makes sure there is a copy of the upload <paramref name="listing"/> describes. Supersedes any earlier request:
        /// only the newest one's <paramref name="onReady"/> runs, and asking for the upload already being made carries on
        /// with that work rather than starting again.
        /// </summary>
        /// <param name="listing">The review listing: the set, its version, and its live difficulties with their checksums.</param>
        /// <param name="onReady">Runs on the update thread, never before this returns, once the copy is <see cref="Copy"/>.
        /// Not run when the request fails (<see cref="State"/> says why), is cancelled, or is superseded. The copy may be
        /// of a newer version than <paramref name="listing"/>, when the server's listing had moved on while fetching; then
        /// <see cref="ReviewCopy.Matches"/> is false for the listing that was passed and the review listing should be read again.</param>
        void Ensure(APIMapReviewList listing, Action<ReviewCopy>? onReady = null);

        /// <summary>
        /// Stops a request in progress. <see cref="Copy"/> is kept, and <see cref="State"/> goes back to idle.
        /// </summary>
        void Cancel();

        /// <summary>
        /// Drops the copy of a set and its disk cache, for when the session ends and the player has no unsent flags for it.
        /// </summary>
        void Forget(long setId);

        /// <summary>
        /// Removes disk cache entries left alone for more than 30 days, in the background. For when a session starts.
        /// </summary>
        void SweepStale();
    }
}
