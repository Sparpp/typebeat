// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One .osu file of a review copy with its exact bytes (<see cref="APIMapReviewCopy.Charts"/>).
    /// </summary>
    public class APIMapReviewCopyChart
    {
        /// <summary>
        /// The SHA-256 of <see cref="Content"/>, lowercase hex, naming the file in <see cref="APIMapReviewCopy.Files"/>.
        /// </summary>
        [JsonProperty("sha256")]
        public string Sha256 { get; set; } = string.Empty;

        /// <summary>
        /// The file's bytes, exactly as stored (base64 on the wire), so its md5 is the checksum the listing gives.
        /// </summary>
        [JsonProperty("content")]
        public byte[] Content { get; set; } = [];
    }
}
