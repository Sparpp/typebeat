// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One player's review of one uploaded version of a set.
    /// </summary>
    public class APIMapReview
    {
        [JsonProperty("id")]
        public long Id { get; set; }

        /// <summary>
        /// The set version this review was made against.
        /// </summary>
        [JsonProperty("version_no")]
        public int VersionNo { get; set; }

        /// <summary>
        /// Whether <see cref="VersionNo"/> is still the set's latest uploaded version.
        /// </summary>
        [JsonProperty("current")]
        public bool Current { get; set; }

        /// <summary>
        /// The author's id, usable even when <see cref="User"/> is missing.
        /// </summary>
        [JsonProperty("user_id")]
        public long UserId { get; set; }

        [JsonProperty("user")]
        public APIUser? User { get; set; }

        [JsonProperty("created_at")]
        public DateTimeOffset CreatedAt { get; set; }

        [JsonProperty("updated_at")]
        public DateTimeOffset UpdatedAt { get; set; }

        /// <summary>
        /// Whether the set's owner hid this review from their tray. Only ever true in the owner's own listing.
        /// </summary>
        [JsonProperty("hidden")]
        public bool Hidden { get; set; }

        /// <summary>
        /// The live flags; withdrawn ones are never sent.
        /// </summary>
        [JsonProperty("flags")]
        public List<APIMapReviewFlag> Flags { get; set; } = [];
    }
}
