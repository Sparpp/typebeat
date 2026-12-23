// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.IO.Network;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>One file of one version of a set. The caller owns the temporary file that <c>Success</c> hands over.</summary>
    public class DownloadBeatmapSetVersionFileRequest : APIDownloadRequest
    {
        public long SetId { get; }

        public int VersionNo { get; }

        public string Sha256 { get; }

        /// <summary>The base class hands it over on success only.</summary>
        public string? TemporaryPath { get; private set; }

        public DownloadBeatmapSetVersionFileRequest(long setId, int versionNo, string sha256)
        {
            SetId = setId;
            VersionNo = versionNo;
            Sha256 = sha256;
        }

        protected override string FileExtension => @".download";

        protected override WebRequest CreateWebRequest()
        {
            var req = (FileWebRequest)base.CreateWebRequest();
            TemporaryPath = req.Filename;

            // as for a set download: the server may first fetch a large file from its storage bucket before the first byte.
            req.Timeout = 60000;
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/versions/{VersionNo}/files/{Sha256}";
    }
}
