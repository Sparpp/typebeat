// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One live difficulty of a set in a review listing, with the checksum a local copy must match before flags
    /// can be placed on it.
    /// </summary>
    public class APIMapReviewBeatmap
    {
        [JsonProperty("id")]
        public long Id { get; set; }

        /// <summary>
        /// The difficulty name.
        /// </summary>
        [JsonProperty("version")]
        public string Version { get; set; } = string.Empty;

        /// <summary>
        /// The md5 of the difficulty file, lowercase hex.
        /// </summary>
        [JsonProperty("checksum")]
        public string Checksum { get; set; } = string.Empty;

        /// <summary>
        /// The players who accepted this difficulty from the owner. Null when there are none, or the server is from before that.
        /// </summary>
        [JsonProperty("collaborators")]
        public long[]? Collaborators { get; set; }
    }
}
