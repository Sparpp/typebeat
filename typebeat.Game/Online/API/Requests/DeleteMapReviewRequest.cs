// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Net.Http;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Deletes a review, by its author while none of its flags is answered, or by a moderator:
    /// <c>DELETE /api/v2/beatmapsets/{setId}/reviews/{reviewId}</c>, answering with <c>{"deleted": true}</c>.
    /// </summary>
    public class DeleteMapReviewRequest : APIRequest<APIMapReviewDeleted>
    {
        public long SetId { get; }

        public long ReviewId { get; }

        public DeleteMapReviewRequest(long setId, long reviewId)
        {
            SetId = setId;
            ReviewId = reviewId;
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Delete;
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews/{ReviewId}";
    }
}
