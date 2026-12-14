// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One file of the version a review copy is built from (<see cref="APIMapReviewCopy.Files"/>).
    /// </summary>
    public class APIMapReviewCopyFile
    {
        /// <summary>
        /// The file's path inside the set, folders separated by '/'.
        /// </summary>
        [JsonProperty("filename")]
        public string Filename { get; set; } = string.Empty;

        /// <summary>
        /// The SHA-256 of the file's bytes, lowercase hex: what <see cref="DownloadMapReviewFileRequest"/> fetches it by.
        /// </summary>
        [JsonProperty("sha256")]
        public string Sha256 { get; set; } = string.Empty;

        /// <summary>
        /// The file's size in bytes.
        /// </summary>
        [JsonProperty("size")]
        public long Size { get; set; }
    }
}
