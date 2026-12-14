// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// A set's latest upload, held for a reviewer so the editor can open it while their own copy, edits and all, is
    /// never touched: the hidden review copy.
    /// </summary>
    /// <remarks>
    /// <para><see cref="BeatmapSet"/> is an unmanaged <see cref="BeatmapSetInfo"/> that is never added to realm, so nothing
    /// that queries realm (song select, the playlist, online lookups, score matching by md5) ever sees it, and it can keep
    /// the upload's online ids and md5s without colliding with the reviewer's own copy, which holds the same ids.</para>
    /// <para>Its files are registered in the shared file store (<c>files/</c>), so <c>BeatmapManager.GetWorkingBeatmap</c>
    /// opens its difficulties like any other: the chart, track, background and storyboard are read through
    /// <see cref="BeatmapSetInfo.Files"/>. Those file rows have no users, so the cleanup at the next start removes the
    /// ones nothing else uses; a copy only lives for one editing visit.</para>
    /// <para>It is <see cref="BeatmapSetInfo.Protected"/>, so if it ever ends up as the global beatmap outside the editor,
    /// song select treats it as invalid and picks another.</para>
    /// </remarks>
    public sealed class ReviewCopy
    {
        /// <summary>
        /// The set's online id.
        /// </summary>
        public long SetId { get; }

        /// <summary>
        /// The uploaded version this copy is of (the listing's <see cref="APIMapReviewList.VersionNo"/> it was checked
        /// against).
        /// </summary>
        public int VersionNo { get; }

        /// <summary>
        /// The copy itself. Its <see cref="BeatmapSetInfo.Files"/> lists only files whose contents are present locally,
        /// and its <see cref="BeatmapSetInfo.Beatmaps"/> are the listing's live difficulties, in listing order.
        /// </summary>
        public BeatmapSetInfo BeatmapSet { get; }

        /// <summary>
        /// One entry per live difficulty, in listing order.
        /// </summary>
        public IReadOnlyList<ReviewCopyDifficulty> Difficulties { get; }

        /// <summary>
        /// Every file of the copy with its SHA-256 and size, as the disk cache records them.
        /// </summary>
        internal IReadOnlyList<ReviewCopyFileRecord> FileRecords { get; }

        internal ReviewCopy(long setId, int versionNo, BeatmapSetInfo beatmapSet, IReadOnlyList<ReviewCopyDifficulty> difficulties, IReadOnlyList<ReviewCopyFileRecord> fileRecords)
        {
            SetId = setId;
            VersionNo = versionNo;
            BeatmapSet = beatmapSet;
            Difficulties = difficulties;
            FileRecords = fileRecords;
        }

        /// <summary>
        /// Whether <paramref name="beatmap"/> is one of this copy's difficulties, which is how to tell that the editor is
        /// on the copy rather than on the reviewer's own difficulty with the same online id.
        /// </summary>
        public bool Holds(BeatmapInfo? beatmap) => beatmap?.BeatmapSet != null && beatmap.BeatmapSet.ID == BeatmapSet.ID;

        /// <summary>
        /// The difficulty with <paramref name="onlineId"/>, or null when the copy has none.
        /// </summary>
        public ReviewCopyDifficulty? ForOnlineId(long onlineId)
        {
            foreach (var difficulty in Difficulties)
            {
                if (difficulty.OnlineId == onlineId)
                    return difficulty;
            }

            return null;
        }

        /// <summary>
        /// Whether this copy is the upload <paramref name="listing"/> describes: the same set and version, and exactly
        /// its live difficulties, each with the listed checksum.
        /// </summary>
        public bool Matches(APIMapReviewList listing)
        {
            if (listing.SetId != SetId || listing.VersionNo != VersionNo || listing.Beatmaps.Count != Difficulties.Count)
                return false;

            foreach (var live in listing.Beatmaps)
            {
                var difficulty = ForOnlineId(live.Id);

                if (difficulty == null || !string.Equals(difficulty.MD5, live.Checksum, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }

        public override string ToString() => $@"review copy of set {SetId} v{VersionNo}";
    }

    /// <summary>
    /// One difficulty of a <see cref="ReviewCopy"/>.
    /// </summary>
    public sealed class ReviewCopyDifficulty
    {
        /// <summary>
        /// The difficulty in <see cref="ReviewCopy.BeatmapSet"/>, to open in the editor. Never managed.
        /// </summary>
        public BeatmapInfo BeatmapInfo { get; }

        /// <summary>
        /// The local id of <see cref="BeatmapInfo"/>. Stable for as long as the same <see cref="ReviewCopy"/> is kept.
        /// </summary>
        public Guid LocalId => BeatmapInfo.ID;

        public long OnlineId { get; }

        /// <summary>
        /// The name of its <c>.osu</c> file in the set.
        /// </summary>
        public string Filename { get; }

        /// <summary>
        /// The md5 of its <c>.osu</c> file, lowercase hex: the checksum the review listing names.
        /// </summary>
        public string MD5 { get; }

        /// <summary>
        /// The SHA-256 of its <c>.osu</c> file, lowercase hex: its name in the file store.
        /// </summary>
        public string SHA256 { get; }

        private readonly byte[] chart;

        internal ReviewCopyDifficulty(BeatmapInfo beatmapInfo, long onlineId, string filename, string md5, string sha256, byte[] chart)
        {
            BeatmapInfo = beatmapInfo;
            OnlineId = onlineId;
            Filename = filename;
            MD5 = md5;
            SHA256 = sha256;
            this.chart = chart;
        }

        /// <summary>
        /// The uploaded <c>.osu</c> file, byte for byte.
        /// </summary>
        public Stream OpenChart() => new MemoryStream(chart, false);
    }

    /// <summary>
    /// A file of a <see cref="ReviewCopy"/> as the disk cache records it.
    /// </summary>
    internal readonly record struct ReviewCopyFileRecord(string Filename, string SHA256, long Size);
}
