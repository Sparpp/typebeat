// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// The community recommended sets the first-run setup offers in place of maps shipped with the install
    /// (<c>GET beatmapsets/recommended</c>).
    /// </summary>
    public class GetRecommendedBeatmapSetsRequest : APIRequest<GetRecommendedBeatmapSetsResponse>
    {
        protected override string Target => @"beatmapsets/recommended";

        // public read: a fresh install asks for it before anyone has signed in.
        public override bool AllowsAnonymous => true;
    }
}
