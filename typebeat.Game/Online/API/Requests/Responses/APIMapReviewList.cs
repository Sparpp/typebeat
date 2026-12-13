// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// Everything the editor needs to show a set's reviews: who owns it, whether it can be reviewed now,
    /// the checksums of its live difficulties, and the reviews themselves.
    /// </summary>
    public class APIMapReviewList
    {
        [JsonProperty("set_id")]
        public long SetId { get; set; }

        [JsonProperty("owner_id")]
        public long OwnerId { get; set; }

        /// <summary>
        /// Whether new flags can be placed on the set right now.
        /// </summary>
        [JsonProperty("reviewable")]
        public bool Reviewable { get; set; }

        /// <summary>
        /// Whether the caller is a moderator of this set (and so may delete anyone's review).
        /// </summary>
        [JsonProperty("can_moderate")]
        public bool CanModerate { get; set; }

        /// <summary>
        /// The set's latest uploaded version, 0 when there is none.
        /// </summary>
        [JsonProperty("version_no")]
        public int VersionNo { get; set; }

        /// <summary>
        /// The set's live difficulties.
        /// </summary>
        [JsonProperty("beatmaps")]
        public List<APIMapReviewBeatmap> Beatmaps { get; set; } = [];

        /// <summary>
        /// Current round first with the caller's own first, then older rounds newest first.
        /// </summary>
        [JsonProperty("reviews")]
        public List<APIMapReview> Reviews { get; set; } = [];
    }
}
