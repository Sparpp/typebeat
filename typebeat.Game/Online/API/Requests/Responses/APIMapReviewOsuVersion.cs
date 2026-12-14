// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One top-level .osu file that one stored version of a set carried, in a review listing's
    /// <see cref="APIMapReviewList.OsuHistory"/>.
    /// </summary>
    public class APIMapReviewOsuVersion
    {
        /// <summary>
        /// The stored version that carried the file. Every version counts, including one an admin cut only to attach a
        /// vocals stem, so this can be higher than the listing's <see cref="APIMapReviewList.VersionNo"/>.
        /// </summary>
        [JsonProperty("version_no")]
        public int VersionNo { get; set; }

        /// <summary>
        /// The SHA-256 of the file's exact bytes, lowercase hex: what <c>BeatmapInfo.Hash</c> holds for a local copy of it.
        /// </summary>
        [JsonProperty("sha256")]
        public string Sha256 { get; set; } = string.Empty;
    }
}
