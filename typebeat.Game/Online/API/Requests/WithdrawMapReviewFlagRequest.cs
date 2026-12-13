// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Net.Http;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Withdraws one of the caller's own open flags:
    /// <c>DELETE /api/v2/beatmapsets/{setId}/reviews/flags/{flagId}</c>, answering with the caller's review.
    /// </summary>
    public class WithdrawMapReviewFlagRequest : APIRequest<APIMapReview>
    {
        public long SetId { get; }

        public long FlagId { get; }

        public WithdrawMapReviewFlagRequest(long setId, long flagId)
        {
            SetId = setId;
            FlagId = flagId;
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Delete;
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews/flags/{FlagId}";
    }
}
