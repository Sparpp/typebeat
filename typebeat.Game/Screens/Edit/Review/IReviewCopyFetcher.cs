// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// One way of getting a set's latest upload from the server for a <see cref="ReviewCopy"/>. The whole package is one
    /// (<see cref="PackageReviewCopyFetcher"/>); a fetcher that takes the charts inline and only the files missing
    /// locally is another. Either hands back the same <see cref="ReviewCopyFetch"/>, so the builder and the disk cache
    /// do not care which one ran.
    /// </summary>
    public interface IReviewCopyFetcher
    {
        /// <summary>
        /// Fetches the latest upload. Called off the update thread.
        /// </summary>
        /// <returns>The upload's files. The caller reads them on any thread and disposes the result.</returns>
        Task<ReviewCopyFetch> FetchAsync(ReviewCopyFetchRequest request, CancellationToken cancellationToken);
    }

    /// <summary>
    /// What a <see cref="IReviewCopyFetcher"/> is asked for.
    /// </summary>
    public sealed class ReviewCopyFetchRequest
    {
        public long SetId => Listing.SetId;

        /// <summary>
        /// The review listing the fetched upload must match: its live difficulties and their checksums.
        /// </summary>
        public APIMapReviewList Listing { get; }

        /// <summary>
        /// Takes the download's progress, from 0 to 1, on any thread.
        /// </summary>
        public Action<float> ReportProgress { get; }

        /// <summary>
        /// Whether the file with a SHA-256 is already in the local file store, so a fetcher that knows the hashes up
        /// front can leave it out (<see cref="ReviewCopyFile.ByHash"/>).
        /// </summary>
        public Func<string, bool> IsPresentLocally { get; }

        public ReviewCopyFetchRequest(APIMapReviewList listing, Action<float> reportProgress, Func<string, bool> isPresentLocally)
        {
            Listing = listing;
            ReportProgress = reportProgress;
            IsPresentLocally = isPresentLocally;
        }
    }

    /// <summary>
    /// The files of a fetched upload, with their names as an import would store them. Disposing it lets go of whatever
    /// backs them (a downloaded package is deleted).
    /// </summary>
    public sealed class ReviewCopyFetch : IDisposable
    {
        public IReadOnlyList<ReviewCopyFile> Files { get; }

        private Action? release;

        public ReviewCopyFetch(IReadOnlyList<ReviewCopyFile> files, Action? release = null)
        {
            Files = files;
            this.release = release;
        }

        public void Dispose()
        {
            var r = release;
            release = null;
            r?.Invoke();
        }
    }

    /// <summary>
    /// One file of an upload: either its contents, or only its hash when the contents are already in the local file store.
    /// </summary>
    public sealed class ReviewCopyFile
    {
        /// <summary>
        /// The name the set stores it under (front slashes, no shared top folder).
        /// </summary>
        public string Filename { get; }

        /// <summary>
        /// Its SHA-256 when known before reading it, otherwise null (it is computed as it is stored).
        /// </summary>
        public string? SHA256 { get; }

        /// <summary>
        /// Its size in bytes when known before reading it.
        /// </summary>
        public long? Size { get; }

        private readonly Func<Stream?>? open;

        /// <summary>
        /// Whether the contents came with the fetch. When false, <see cref="SHA256"/> names a file expected in the local store.
        /// </summary>
        public bool HasContent => open != null;

        private ReviewCopyFile(string filename, string? sha256, long? size, Func<Stream?>? open)
        {
            Filename = filename;
            SHA256 = sha256;
            Size = size;
            this.open = open;
        }

        /// <summary>
        /// Opens the contents, or returns null when there are none to read.
        /// </summary>
        public Stream? OpenRead() => open?.Invoke();

        public static ReviewCopyFile WithContent(string filename, Func<Stream?> open, string? sha256 = null, long? size = null)
            => new ReviewCopyFile(filename, sha256, size, open);

        public static ReviewCopyFile ByHash(string filename, string sha256, long size)
            => new ReviewCopyFile(filename, sha256, size, null);

        public override string ToString() => Filename;
    }
}
