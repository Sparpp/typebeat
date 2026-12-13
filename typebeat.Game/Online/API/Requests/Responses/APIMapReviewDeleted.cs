// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// The answer to deleting a review.
    /// </summary>
    public class APIMapReviewDeleted
    {
        [JsonProperty("deleted")]
        public bool Deleted { get; set; }
    }
}
