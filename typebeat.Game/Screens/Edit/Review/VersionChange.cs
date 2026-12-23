// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>One thing that changed between two versions of a map.</summary>
    /// <param name="Difficulty">Index into the compared difficulties, or null for a change every one of them has.</param>
    /// <param name="Place">Where, such as: line 12 "hello". Lines are counted in the newer version, or in the older one for a line that is gone.</param>
    /// <param name="Text">What happened, such as: starts 40 ms later.</param>
    /// <param name="Flag">The change's anchor on the older version, for <see cref="IReviewChangeConverter.TimeOf"/>.</param>
    public sealed record VersionChange(int? Difficulty, string Place, string Text, APIMapReviewFlag Flag);
}
