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
    /// are on (both null on a flag on a setting, which is for every difficulty). No local id is set.</param>
    /// <param name="Dropped">How many changes were left out because their flags did not fit the room.</param>
    /// <param name="AlreadySaid">How many changes were left out because a flag the reviewer already has says them
    /// (<see cref="ReviewChangeInput.Said"/>).</param>
    public sealed record ReviewChangeResult(IReadOnlyList<APIMapReviewFlag> Flags, int Dropped, int AlreadySaid = 0)
    {
        /// <summary>No changes at all.</summary>
        public static ReviewChangeResult None { get; } = new ReviewChangeResult(Array.Empty<APIMapReviewFlag>(), 0);
    }
}
