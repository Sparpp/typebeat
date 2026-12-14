// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// What a review copy of a set is built from (<see cref="GetMapReviewCopyRequest"/>): the file list of the version the
    /// set's download serves, and the exact bytes of every .osu file in it. Any other file is fetched on its own, by its
    /// SHA-256 (<see cref="DownloadMapReviewFileRequest"/>), and only when it is not already present locally.
    /// </summary>
    public class APIMapReviewCopy
    {
        /// <summary>
        /// The set's review round, the same number as the listing's <see cref="APIMapReviewList.VersionNo"/> (0 when the
        /// set has no upload). The files themselves are the latest stored version's, which is that round's upload plus any
        /// file an admin attached since without starting a new round (a vocals stem).
        /// </summary>
        [JsonProperty("version_no")]
        public int VersionNo { get; set; }

        /// <summary>
        /// Every file of the version, video included, ordered by name.
        /// </summary>
        [JsonProperty("files")]
        public List<APIMapReviewCopyFile> Files { get; set; } = [];

        /// <summary>
        /// The bytes of every .osu file in <see cref="Files"/>, one entry per distinct SHA-256, including any .osu inside a
        /// folder (which the importer does not treat as a difficulty). A live difficulty's file has the md5 the listing
        /// gives as its checksum.
        /// </summary>
        [JsonProperty("charts")]
        public List<APIMapReviewCopyChart> Charts { get; set; } = [];
    }
}
