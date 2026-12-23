// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    public class APIBeatmapSetVersions
    {
        [JsonProperty("versions")]
        public List<APIBeatmapSetVersion> Versions { get; set; } = [];
    }

    public class APIBeatmapSetVersion
    {
        [JsonProperty("version_no")]
        public int VersionNo { get; set; }

        [JsonProperty("created_at")]
        public DateTimeOffset CreatedAt { get; set; }

        /// <summary>Null for a version no player uploaded.</summary>
        [JsonProperty("uploader")]
        public APIUser? Uploader { get; set; }

        [JsonProperty("files")]
        public List<APIMapReviewCopyFile> Files { get; set; } = [];
    }
}
