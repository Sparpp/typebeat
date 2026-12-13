// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One review's activity on one of the player's own sets: a review started, or flags added to an earlier one.
    /// </summary>
    public class APIMapReviewActivityItem
    {
        /// <summary>
        /// A review started after the cursor.
        /// </summary>
        public const string KIND_REVIEW = @"review";

        /// <summary>
        /// Flags added after the cursor to a review started before it.
        /// </summary>
        public const string KIND_FLAGS = @"flags";

        /// <summary>
        /// <see cref="KIND_REVIEW"/> or <see cref="KIND_FLAGS"/>. Any other value is read as a review.
        /// </summary>
        [JsonProperty("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonProperty("set_id")]
        public long SetId { get; set; }

        [JsonProperty("artist")]
        public string Artist { get; set; } = string.Empty;

        [JsonProperty("title")]
        public string Title { get; set; } = string.Empty;

        [JsonProperty("review_id")]
        public long ReviewId { get; set; }

        [JsonProperty("reviewer_id")]
        public long ReviewerId { get; set; }

        [JsonProperty("reviewer_username")]
        public string ReviewerUsername { get; set; } = string.Empty;

        /// <summary>
        /// The live flags it brought: all of a new review's, or the ones just added.
        /// </summary>
        [JsonProperty("flags")]
        public int Flags { get; set; }

        /// <summary>
        /// When its latest flags were placed.
        /// </summary>
        [JsonProperty("at")]
        public DateTimeOffset At { get; set; }

        [JsonIgnore]
        public bool IsAddedFlags => Kind == KIND_FLAGS;
    }
}
