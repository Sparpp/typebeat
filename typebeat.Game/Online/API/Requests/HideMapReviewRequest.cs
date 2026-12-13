// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Net.Http;
using Newtonsoft.Json;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// The set owner hides a review from their own tray, or shows it again:
    /// <c>POST /api/v2/beatmapsets/{setId}/reviews/{reviewId}/hide</c> with <c>{"hidden": bool}</c>,
    /// answering with the review.
    /// </summary>
    public class HideMapReviewRequest : APIRequest<APIMapReview>
    {
        public long SetId { get; }

        public long ReviewId { get; }

        public bool Hidden { get; }

        /// <summary>
        /// The JSON body exactly as it will be sent.
        /// </summary>
        public string Body { get; }

        public HideMapReviewRequest(long setId, long reviewId, bool hidden)
        {
            SetId = setId;
            ReviewId = reviewId;
            Hidden = hidden;
            Body = JsonConvert.SerializeObject(new { hidden });
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Post;
            req.ContentType = @"application/json";
            req.AddRaw(Body);
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews/{ReviewId}/hide";
    }
}
