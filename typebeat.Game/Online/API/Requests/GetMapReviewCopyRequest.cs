// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// What a review copy of a set is built from, its .osu files inline:
    /// <c>GET /api/v2/beatmapsets/{setId}/reviews/copy</c>. Signed in only, and not counted as a download. The server
    /// answers 404 for a set the caller cannot see or that has no stored files, and 429 when asked too often.
    /// </summary>
    /// <remarks>
    /// Only a server that sends <see cref="APIMapReviewList.OsuHistory"/> has this route.
    /// </remarks>
    public class GetMapReviewCopyRequest : APIRequest<APIMapReviewCopy>
    {
        public long SetId { get; }

        public GetMapReviewCopyRequest(long setId)
        {
            SetId = setId;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews/copy";
    }
}
