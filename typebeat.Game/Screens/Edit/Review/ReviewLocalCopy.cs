// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// How a reviewer's own copy of a set compares with the set's latest upload, which decides where their review happens
    /// (on their own copy, or on the hidden <see cref="ReviewCopy"/>) and what the review tray offers.
    /// </summary>
    public enum ReviewLocalCopy
    {
        /// <summary>
        /// Nothing to compare: no listing yet, no editor on the set, or the player owns it.
        /// </summary>
        None,

        /// <summary>
        /// Every live difficulty is the upload byte for byte and nothing is unsaved: the review happens on the reviewer's own copy.
        /// </summary>
        Same,

        /// <summary>
        /// As <see cref="Same"/>, but the open difficulty has unsaved edits. They are held while the review happens on the
        /// reviewer's own (saved) copy, and come back when it stops.
        /// </summary>
        UnsavedChanges,

        /// <summary>
        /// A live difficulty was edited and saved: the review happens on the review copy.
        /// </summary>
        Changed,

        /// <summary>
        /// Nothing was edited, but a live difficulty is an earlier upload, is missing, or lost its online id: the review happens
        /// on the review copy.
        /// </summary>
        Outdated,
    }

    /// <summary>
    /// How one live difficulty of a review listing compares with the reviewer's own.
    /// </summary>
    public enum ReviewDifficultyCopy
    {
        /// <summary>
        /// The reviewer's file has the listed checksum.
        /// </summary>
        Same,

        /// <summary>
        /// The reviewer's file is an earlier upload of it, left unedited.
        /// </summary>
        Outdated,

        /// <summary>
        /// The reviewer has no difficulty with its online id or its name.
        /// </summary>
        Missing,

        /// <summary>
        /// The reviewer's file has the listed checksum, but their difficulty was only found by its name: it lost its online id,
        /// so no flag placed on it could name the uploaded difficulty. As for a missing one, the review happens on the review copy.
        /// </summary>
        Unlinked,

        /// <summary>
        /// Anything else: the reviewer changed it.
        /// </summary>
        Edited,
    }

    /// <summary>
    /// Which upload a reviewer's saved edits started from, as far as the game can tell.
    /// </summary>
    public enum ReviewChangesBase
    {
        /// <summary>
        /// Nothing is edited, so there is no base to speak of.
        /// </summary>
        None,

        /// <summary>
        /// The edits started from the upload that is current.
        /// </summary>
        Current,

        /// <summary>
        /// The edits started from an earlier upload (<see cref="ReviewLocalCopyResult.BaseVersion"/>, when known), so the
        /// mapper may have changed the same places since.
        /// </summary>
        Older,

        /// <summary>
        /// The game never saw the difficulty unedited, so it cannot tell.
        /// </summary>
        Unknown,
    }

    /// <summary>
    /// The set's <see cref="ReviewLocalCopy"/>, with what the review tray says about it.
    /// </summary>
    /// <param name="State">How the copy compares.</param>
    /// <param name="OlderVersion">For <see cref="ReviewLocalCopy.Outdated"/>, the version the reviewer's copy is of, when known.</param>
    /// <param name="Base">For <see cref="ReviewLocalCopy.Changed"/>, which upload the edits started from.</param>
    /// <param name="BaseVersion">For an <see cref="ReviewChangesBase.Older"/> base, its version when known.</param>
    public readonly record struct ReviewLocalCopyResult(ReviewLocalCopy State, int? OlderVersion = null, ReviewChangesBase Base = ReviewChangesBase.None, int? BaseVersion = null)
    {
        public static readonly ReviewLocalCopyResult NONE = new ReviewLocalCopyResult(ReviewLocalCopy.None);
    }

    /// <summary>
    /// The version and checksums a difficulty had when the game last saw it unedited, the base its later edits started from.
    /// Kept per set by <see cref="ReviewBaseRecordStore"/>.
    /// </summary>
    /// <param name="MD5">The file's md5, lowercase hex.</param>
    /// <param name="SHA256">The file's SHA-256, lowercase hex.</param>
    /// <param name="VersionNo">The uploaded version the file was.</param>
    public sealed record ReviewBaseRecord(string MD5, string SHA256, int VersionNo);

    /// <summary>
    /// Compares a reviewer's own copy of a set with its latest upload, difficulty by difficulty and for the whole set.
    /// </summary>
    /// <remarks>
    /// <para>A difficulty is compared by md5 first: one whose md5 is the listed checksum is <see cref="ReviewDifficultyCopy.Same"/>
    /// whatever else is known about it. Only then does the upload history count: a file whose SHA-256 any stored version carried
    /// is an earlier upload, whichever version number that was (an admin's stem cut carries a version above the round with
    /// nothing new in it, so version numbers are never compared to decide this). A base record says the same for a file seen
    /// on an earlier visit, for a server that sends no history.</para>
    /// <para>Nothing here allocates, so the review tray can ask on every rebuild.</para>
    /// </remarks>
    public static class ReviewLocalCopyClassifier
    {
        /// <summary>
        /// The upload history as the classifier reads it: each SHA-256 (any case) to the newest version that carried it.
        /// Null when <paramref name="listing"/> comes from a server that sends no history.
        /// </summary>
        public static Dictionary<string, int>? HistoryOf(APIMapReviewList listing)
        {
            if (listing.OsuHistory == null)
                return null;

            var history = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in listing.OsuHistory)
            {
                if (string.IsNullOrEmpty(entry.Sha256))
                    continue;

                if (!history.TryGetValue(entry.Sha256, out int known) || entry.VersionNo > known)
                    history[entry.Sha256] = entry.VersionNo;
            }

            return history;
        }

        /// <summary>
        /// The reviewer's difficulty that stands for <paramref name="live"/>: the one with its online id, or else one of the
        /// same name that has no online id of the listing's (it lost its id, or never had one).
        /// </summary>
        public static BeatmapInfo? FindOwn(APIMapReviewList listing, APIMapReviewBeatmap live, IList<BeatmapInfo> own)
        {
            for (int i = 0; i < own.Count; i++)
            {
                if (own[i].OnlineID > 0 && own[i].OnlineID == live.Id)
                    return own[i];
            }

            if (string.IsNullOrEmpty(live.Version))
                return null;

            for (int i = 0; i < own.Count; i++)
            {
                if (string.Equals(own[i].DifficultyName, live.Version, StringComparison.Ordinal) && !isListed(listing, own[i].OnlineID))
                    return own[i];
            }

            return null;
        }

        /// <summary>
        /// How one live difficulty compares.
        /// </summary>
        /// <param name="listing">The review listing.</param>
        /// <param name="live">One of its live difficulties.</param>
        /// <param name="mine">The reviewer's difficulty for it (<see cref="FindOwn"/>), or null.</param>
        /// <param name="history">The upload history (<see cref="HistoryOf"/>), or null.</param>
        /// <param name="bases">The set's base records by online id, or null.</param>
        /// <param name="version">For <see cref="ReviewDifficultyCopy.Outdated"/>, the version the reviewer's file is, when known.</param>
        public static ReviewDifficultyCopy ClassifyDifficulty(APIMapReviewList listing, APIMapReviewBeatmap live, BeatmapInfo? mine, IReadOnlyDictionary<string, int>? history,
                                                              IReadOnlyDictionary<long, ReviewBaseRecord>? bases, out int? version)
        {
            version = null;

            if (mine == null)
                return ReviewDifficultyCopy.Missing;

            if (SameChecksum(mine.MD5Hash, live.Checksum))
                return mine.OnlineID == live.Id ? ReviewDifficultyCopy.Same : ReviewDifficultyCopy.Unlinked;

            if (history != null && !string.IsNullOrEmpty(mine.Hash) && history.TryGetValue(mine.Hash, out int carried))
            {
                version = carried;
                return ReviewDifficultyCopy.Outdated;
            }

            if (bases != null && bases.TryGetValue(live.Id, out var record) && SameChecksum(record.MD5, mine.MD5Hash) && record.VersionNo < listing.VersionNo)
            {
                version = record.VersionNo;
                return ReviewDifficultyCopy.Outdated;
            }

            return ReviewDifficultyCopy.Edited;
        }

        /// <summary>
        /// How the reviewer's copy compares as a whole: <see cref="ReviewLocalCopy.Changed"/> when any difficulty was edited,
        /// else <see cref="ReviewLocalCopy.Outdated"/> when any is an earlier upload, missing or unlinked, else
        /// <see cref="ReviewLocalCopy.UnsavedChanges"/> when the open difficulty has unsaved edits, else <see cref="ReviewLocalCopy.Same"/>.
        /// So <see cref="ReviewLocalCopy.Same"/> and <see cref="ReviewLocalCopy.UnsavedChanges"/> mean every live difficulty is the
        /// reviewer's by its online id, which is what placing flags on their own copy needs.
        /// </summary>
        /// <param name="listing">The review listing.</param>
        /// <param name="own">The reviewer's difficulties of the set.</param>
        /// <param name="unsaved">Whether the open difficulty has unsaved edits.</param>
        /// <param name="history">The upload history (<see cref="HistoryOf"/>), or null.</param>
        /// <param name="bases">The set's base records by online id, or null.</param>
        public static ReviewLocalCopyResult Classify(APIMapReviewList listing, IList<BeatmapInfo> own, bool unsaved, IReadOnlyDictionary<string, int>? history,
                                                     IReadOnlyDictionary<long, ReviewBaseRecord>? bases)
        {
            bool edited = false;
            bool outdated = false;
            bool baseUnknown = false;
            bool baseOlder = false;
            int? olderVersion = null;
            int? baseVersion = null;

            for (int i = 0; i < listing.Beatmaps.Count; i++)
            {
                var live = listing.Beatmaps[i];
                var mine = FindOwn(listing, live, own);

                switch (ClassifyDifficulty(listing, live, mine, history, bases, out int? version))
                {
                    case ReviewDifficultyCopy.Edited:
                        edited = true;

                        switch (baseOf(listing, live, bases, out int? editedFrom))
                        {
                            case ReviewChangesBase.Older:
                                baseOlder = true;
                                baseVersion = min(baseVersion, editedFrom);
                                break;

                            case ReviewChangesBase.Unknown:
                                baseUnknown = true;
                                break;
                        }

                        break;

                    case ReviewDifficultyCopy.Outdated:
                        outdated = true;
                        olderVersion = min(olderVersion, version);
                        break;

                    case ReviewDifficultyCopy.Missing:
                    case ReviewDifficultyCopy.Unlinked:
                        outdated = true;
                        break;
                }
            }

            if (edited)
            {
                // Other difficulties left at an earlier upload say the edited ones most likely started there too.
                if (baseOlder || olderVersion != null)
                    return new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: ReviewChangesBase.Older, BaseVersion: min(baseVersion, olderVersion));

                return new ReviewLocalCopyResult(ReviewLocalCopy.Changed, Base: baseUnknown ? ReviewChangesBase.Unknown : ReviewChangesBase.Current);
            }

            if (outdated)
                return new ReviewLocalCopyResult(ReviewLocalCopy.Outdated, olderVersion);

            return new ReviewLocalCopyResult(unsaved ? ReviewLocalCopy.UnsavedChanges : ReviewLocalCopy.Same);
        }

        /// <summary>
        /// Brings <paramref name="bases"/> up to date with what the reviewer has now: each difficulty that is the upload, or an
        /// earlier upload by the history, is recorded with that version. An edited difficulty keeps the record it has, which
        /// is what says where its edits started.
        /// </summary>
        /// <returns>Whether anything changed.</returns>
        public static bool UpdateBases(APIMapReviewList listing, IList<BeatmapInfo> own, IReadOnlyDictionary<string, int>? history, IDictionary<long, ReviewBaseRecord> bases)
        {
            bool changed = false;

            for (int i = 0; i < listing.Beatmaps.Count; i++)
            {
                var live = listing.Beatmaps[i];
                var mine = FindOwn(listing, live, own);

                if (mine == null || string.IsNullOrEmpty(mine.MD5Hash))
                    continue;

                int versionNo;

                if (SameChecksum(mine.MD5Hash, live.Checksum))
                    versionNo = listing.VersionNo;
                else if (history != null && !string.IsNullOrEmpty(mine.Hash) && history.TryGetValue(mine.Hash, out int carried))
                    versionNo = carried;
                else
                    continue;

                var record = new ReviewBaseRecord(mine.MD5Hash.ToLowerInvariant(), (mine.Hash ?? string.Empty).ToLowerInvariant(), versionNo);

                if (bases.TryGetValue(live.Id, out var known) && known == record)
                    continue;

                bases[live.Id] = record;
                changed = true;
            }

            return changed;
        }

        public static bool SameChecksum(string? local, string? server) => !string.IsNullOrEmpty(local) && string.Equals(local, server, StringComparison.OrdinalIgnoreCase);

        private static ReviewChangesBase baseOf(APIMapReviewList listing, APIMapReviewBeatmap live, IReadOnlyDictionary<long, ReviewBaseRecord>? bases, out int? version)
        {
            version = null;

            if (bases == null || !bases.TryGetValue(live.Id, out var record))
                return ReviewChangesBase.Unknown;

            // Unedited, it was the file the upload still has.
            if (SameChecksum(record.MD5, live.Checksum))
                return ReviewChangesBase.Current;

            if (record.VersionNo < listing.VersionNo)
            {
                version = record.VersionNo;
                return ReviewChangesBase.Older;
            }

            return ReviewChangesBase.Unknown;
        }

        private static bool isListed(APIMapReviewList listing, int onlineId)
        {
            if (onlineId <= 0)
                return false;

            for (int i = 0; i < listing.Beatmaps.Count; i++)
            {
                if (listing.Beatmaps[i].Id == onlineId)
                    return true;
            }

            return false;
        }

        private static int? min(int? a, int? b)
        {
            if (a == null)
                return b;

            if (b == null)
                return a;

            return Math.Min(a.Value, b.Value);
        }
    }
}
