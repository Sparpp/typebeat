// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// The review activity on the signed-in player's own sets since a cursor:
    /// <c>GET /api/v2/me/map-review-activity?since=</c>. <see cref="MapReviewNotifier"/> makes it.
    /// </summary>
    public class GetMapReviewActivityRequest : APIRequest<APIMapReviewActivity>
    {
        /// <summary>
        /// The cursor of the last answer, sent back as it came, or null to start from now (no items, only a cursor).
        /// </summary>
        public string? Since { get; }

        public GetMapReviewActivityRequest(string? since)
        {
            Since = since;
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();

            if (Since != null)
                req.AddParameter(@"since", Since, RequestParameterType.Query);

            return req;
        }

        protected override string Target => @"me/map-review-activity";
    }
}
