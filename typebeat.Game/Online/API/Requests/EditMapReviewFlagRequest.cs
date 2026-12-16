// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Net.Http;
using Newtonsoft.Json;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Changes one of the caller's own open flags in place:
    /// <c>PATCH /api/v2/beatmapsets/{setId}/reviews/flags/{flagId}</c> with the flag's kind, severity and detail,
    /// answering with the caller's review.
    /// </summary>
    /// <remarks>
    /// Only what the reviewer chooses is sent: <c>kind</c>, <c>severity</c> and the kind's detail (<c>target_ms</c>,
    /// <c>target_count</c>, <c>target_split</c> and <c>text</c>). The flag's place, snapshot and difficulty never change,
    /// so the server judges the new choices against the place it stored. A detail with no value is left out, as a
    /// submission leaves it out, and the server clears it. The body is built when the request is made, so later edits
    /// to the flag do not change what is sent.
    /// </remarks>
    public class EditMapReviewFlagRequest : APIRequest<APIMapReview>
    {
        private static readonly JsonSerializerSettings omit_nulls = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };

        public long SetId { get; }

        public long FlagId { get; }

        /// <summary>
        /// The JSON body exactly as it will be sent.
        /// </summary>
        public string Body { get; }

        /// <param name="setId">The set the flag is on.</param>
        /// <param name="flagId">The sent flag's server id.</param>
        /// <param name="flag">The reviewer's new choices: its kind, severity and detail are sent, nothing else.</param>
        public EditMapReviewFlagRequest(long setId, long flagId, APIMapReviewFlag flag)
        {
            ArgumentNullException.ThrowIfNull(flag);

            SetId = setId;
            FlagId = flagId;
            Body = JsonConvert.SerializeObject(new
            {
                kind = flag.Kind,
                severity = flag.Severity,
                target_ms = flag.TargetMs,
                target_count = flag.TargetCount,
                target_split = flag.TargetSplit,
                text = flag.Text,
            }, omit_nulls);
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Patch;
            req.ContentType = @"application/json";
            req.AddRaw(Body);
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews/flags/{FlagId}";
    }
}
