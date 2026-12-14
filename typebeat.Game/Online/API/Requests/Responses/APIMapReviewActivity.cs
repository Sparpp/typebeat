// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// New reviews and new flags on the signed-in player's own sets since a cursor, and when asked for, the owners'
    /// answers to the player's own reviews, oldest first, one item per review.
    /// </summary>
    public class APIMapReviewActivity
    {
        /// <summary>
        /// What to send as the next request's <c>since</c>. Opaque: kept and sent back exactly as it came. Missing only
        /// when the answer is not this feed's (a server without the route answers the path with its profile).
        /// </summary>
        [JsonProperty("cursor")]
        public string? Cursor { get; set; }

        /// <summary>
        /// Whether more activity already follows <see cref="Cursor"/>, so it is worth asking again straight away.
        /// </summary>
        [JsonProperty("more")]
        public bool More { get; set; }

        [JsonProperty("items")]
        public List<APIMapReviewActivityItem> Items { get; set; } = [];
    }
}
