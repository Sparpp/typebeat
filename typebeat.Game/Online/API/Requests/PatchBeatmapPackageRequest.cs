// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Net.Http;
using osu.Framework.IO.Network;

namespace typebeat.Game.Online.API.Requests
{
    public class PatchBeatmapPackageRequest : APIUploadRequest
    {
        protected override string Uri
        {
            get
            {
                if (API!.Endpoints.BeatmapSubmissionServiceUrl == null)
                    throw new NotSupportedException("Beatmap submission not supported in this configuration!");

                return $@"{API!.Endpoints.BeatmapSubmissionServiceUrl!}/beatmapsets/{BeatmapSetID}";
            }
        }

        protected override string Target => throw new NotSupportedException();

        public uint BeatmapSetID { get; }

        /// <inheritdoc cref="PutBeatmapSetRequest.BaseVersionNo"/>
        public int BaseVersionNo { get; init; }

        public Dictionary<string, byte[]> FilesChanged { get; } = new Dictionary<string, byte[]>();

        public HashSet<string> FilesDeleted { get; } = new HashSet<string>();

        public PatchBeatmapPackageRequest(uint beatmapSetId)
        {
            BeatmapSetID = beatmapSetId;
        }

        protected override WebRequest CreateWebRequest()
        {
            var request = base.CreateWebRequest();
            request.Method = HttpMethod.Patch;
            request.AddHeader(PutBeatmapSetRequest.BASE_VERSION_HEADER, $@"{BaseVersionNo}");

            foreach ((string filename, byte[] content) in FilesChanged)
                request.AddFile(@"filesChanged", content, filename);

            foreach (string filename in FilesDeleted)
                request.AddParameter(@"filesDeleted", filename, RequestParameterType.Form);

            request.Timeout = 600_000;
            return request;
        }
    }
}
