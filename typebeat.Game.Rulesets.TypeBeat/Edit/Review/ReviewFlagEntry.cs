// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// A flag together with where it points in the lines as they are now.
    /// </summary>
    public readonly record struct ReviewFlagEntry(APIMapReviewFlag Flag, ResolvedAnchor Anchor);
}
