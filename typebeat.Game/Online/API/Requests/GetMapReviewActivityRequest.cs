// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// The review activity on the signed-in player's own sets since a cursor, and optionally the owners' answers to
    /// the player's own reviews, others' uploads of the player's maps and the player's open invites:
    /// <c>GET /api/v2/me/map-review-activity?since=&amp;answers=1&amp;uploads=1&amp;invites=1</c>.
    /// <see cref="MapReviewNotifier"/> makes it.
    /// </summary>
    public class GetMapReviewActivityRequest : APIRequest<APIMapReviewActivity>
    {
        /// <summary>
        /// The cursor of the last answer, sent back as it came, or null to start from now (no items, only a cursor).
        /// </summary>
        public string? Since { get; }

        /// <summary>
        /// Whether to ask for <see cref="APIMapReviewActivityItem.KIND_ANSWERS"/> items too (backlog 572). The server only
        /// sends them when asked, since a build from before them reads every item as a review; a server from before them
        /// ignores the parameter and sends none.
        /// </summary>
        public bool Answers { get; }

        /// <summary>
        /// Whether to ask for <see cref="APIMapReviewActivityItem.KIND_UPLOAD"/> items too, only sent when asked for the
        /// same reason as <see cref="Answers"/>.
        /// </summary>
        public bool Uploads { get; }

        /// <summary>
        /// The same for <see cref="APIMapReviewActivityItem.KIND_INVITE"/> items.
        /// </summary>
        public bool Invites { get; }

        public GetMapReviewActivityRequest(string? since, bool answers = false, bool uploads = false, bool invites = false)
        {
            Since = since;
            Answers = answers;
            Uploads = uploads;
            Invites = invites;
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();

            if (Since != null)
                req.AddParameter(@"since", Since, RequestParameterType.Query);

            if (Answers)
                req.AddParameter(@"answers", @"1", RequestParameterType.Query);

            if (Uploads)
                req.AddParameter(@"uploads", @"1", RequestParameterType.Query);

            if (Invites)
                req.AddParameter(@"invites", @"1", RequestParameterType.Query);

            return req;
        }

        protected override string Target => @"me/map-review-activity";
    }
}
