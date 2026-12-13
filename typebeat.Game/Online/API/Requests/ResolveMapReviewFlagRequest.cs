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
    /// The set owner marks a flag fixed or won't fix, or opens it again:
    /// <c>POST /api/v2/beatmapsets/{setId}/reviews/flags/{flagId}/resolve</c> with <c>{"status": s, "note": t}</c>,
    /// answering with the flag's review.
    /// </summary>
    /// <remarks>
    /// Only <c>wont_fix</c> takes a note (1 to 300 characters); the server refuses one on <c>fixed</c> and <c>open</c>.
    /// </remarks>
    public class ResolveMapReviewFlagRequest : APIRequest<APIMapReview>
    {
        public long SetId { get; }

        public long FlagId { get; }

        public string Status { get; }

        public string? Note { get; }

        /// <summary>
        /// The JSON body exactly as it will be sent.
        /// </summary>
        public string Body { get; }

        public ResolveMapReviewFlagRequest(long setId, long flagId, string status, string? note)
        {
            ArgumentException.ThrowIfNullOrEmpty(status);

            SetId = setId;
            FlagId = flagId;
            Status = status;
            Note = note;
            // fixed and open take no note, so a missing one is left out rather than sent as null.
            Body = note == null ? JsonConvert.SerializeObject(new { status }) : JsonConvert.SerializeObject(new { status, note });
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Post;
            req.ContentType = @"application/json";
            req.AddRaw(Body);
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews/flags/{FlagId}/resolve";
    }
}
