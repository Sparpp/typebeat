// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Downloads one file of a set's latest version by its SHA-256, for a review copy:
    /// <c>GET /api/v2/beatmapsets/{setId}/reviews/copy/files/{sha256}</c>. The file lands in a temporary file whose path the
    /// <c>Success</c> event hands over; the caller owns it and deletes it once read. Signed in only, and not counted as a
    /// download.
    /// </summary>
    /// <remarks>
    /// The server answers 404 for a set the caller cannot see and for a hash that is not in the latest version's file list
    /// (<see cref="APIMapReviewCopy.Files"/>), and 429 when asked too often.
    /// </remarks>
    public class DownloadMapReviewFileRequest : APIDownloadRequest
    {
        public long SetId { get; }

        /// <summary>
        /// The file's SHA-256, lowercase hex, as <see cref="APIMapReviewCopyFile.Sha256"/> gives it.
        /// </summary>
        public string Sha256 { get; }

        public DownloadMapReviewFileRequest(long setId, string sha256)
        {
            SetId = setId;
            Sha256 = sha256;
        }

        // an extension of its own, as every other download request has: the base renames its temporary file to it, and
        // the file may be anything in the set (the caller knows it by hash, not by name).
        protected override string FileExtension => @".download";

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();

            // as for a set download: the server may first fetch a large file from its storage bucket before the first byte.
            req.Timeout = 60000;
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews/copy/files/{Sha256}";
    }
}
