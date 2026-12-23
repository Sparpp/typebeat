// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// The <c>filter</c> parameter of <see cref="GetSpotlightRankingsRequest"/>, sent as its lowercased name.
    /// </summary>
    public enum RankingsSortCriteria
    {
        All,
        Friends
    }
}
