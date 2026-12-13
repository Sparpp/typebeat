// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Lists a set's map reviews: <c>GET /api/v2/beatmapsets/{setId}/reviews</c>.
    /// </summary>
    public class GetMapReviewsRequest : APIRequest<APIMapReviewList>
    {
        public long SetId { get; }

        public GetMapReviewsRequest(long setId)
        {
            SetId = setId;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews";
    }
}
