// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// What <see cref="IReviewChangeConverter"/> gives back.
    /// </summary>
    /// <param name="Flags">The flags, as unsent drafts: kind, must-fix severity, anchor and detail set, and stamped with
    /// the <see cref="APIMapReviewFlag.BeatmapId"/> and <see cref="APIMapReviewFlag.BeatmapMd5"/> of the difficulty they
    /// are on (both null on a whole-set flag). No local id is set.</param>
    /// <param name="Grouped">How many changed times moved with a whole-map or whole-line move and so have no flag of
    /// their own.</param>
    /// <param name="Merged">How many changes were folded into a coarser note so the flags fit the room.</param>
    /// <param name="Dropped">How many changes were left out because even the coarsest notes did not fit the room.</param>
    /// <param name="AlreadySaid">How many changes were left out because a flag the reviewer already has says them
    /// (<see cref="ReviewChangeInput.Said"/>).</param>
    public sealed record ReviewChangeResult(IReadOnlyList<APIMapReviewFlag> Flags, int Grouped, int Merged, int Dropped, int AlreadySaid = 0)
    {
        /// <summary>No changes at all.</summary>
        public static ReviewChangeResult None { get; } = new ReviewChangeResult(Array.Empty<APIMapReviewFlag>(), 0, 0, 0);
    }
}
