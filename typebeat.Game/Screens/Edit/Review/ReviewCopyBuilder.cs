// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using osu.Framework.Extensions;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Models;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;
using Realms;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Builds a <see cref="ReviewCopy"/> from an upload's files: registers them in the shared file store, decodes each
    /// live difficulty the way an import does (<see cref="BeatmapImporter.DecodeBeatmapFile"/>), and fills in what an
    /// import would compute afterwards (star rating, length and BPM, the stored typing facts) by running the ruleset
    /// directly, since <see cref="BeatmapUpdater.Process"/> needs a managed set. Never adds a set or a beatmap to realm.
    /// </summary>
    /// <remarks>Everything here blocks, so it runs off the update thread.</remarks>
    public class ReviewCopyBuilder
    {
        private readonly RealmAccess realm;
        private readonly RealmFileStore files;
        private readonly Func<int, RulesetInfo?> rulesetByOnlineId;

        /// <param name="realm">The game's realm, for the file rows and the reviewer's own per-map offsets.</param>
        /// <param name="storage">The game's storage; files go to its <c>files/</c> folder, where every set's files live.</param>
        /// <param name="rulesetByOnlineId">The local ruleset with an online id, detached (<see cref="RulesetStore.GetRuleset(int)"/>).</param>
        public ReviewCopyBuilder(RealmAccess realm, Storage storage, Func<int, RulesetInfo?> rulesetByOnlineId)
        {
            this.realm = realm;
            this.rulesetByOnlineId = rulesetByOnlineId;

            files = new RealmFileStore(realm, storage);
        }

        /// <summary>
        /// Hashes and decodes one <c>.osu</c> file of an upload.
        /// </summary>
        public ReviewCopyChart ReadChart(string filename, byte[] content)
        {
            using (var stream = new MemoryStream(content, false))
            {
                string md5 = stream.ComputeMD5Hash();
                string sha256 = stream.ComputeSHA2Hash();
                BeatmapImporter.DecodedBeatmapFile? decoded = null;

                try
                {
                    decoded = BeatmapImporter.DecodeBeatmapFile(stream, filename, rulesetByOnlineId, reason => Logger.Log($@"Review copy: {reason}"));
                }
                catch (Exception e)
                {
                    Logger.Log($@"Review copy: could not decode {filename}: {e}");
                }

                return new ReviewCopyChart(filename, content, md5, sha256, decoded);
            }
        }

        /// <summary>
        /// Whether <paramref name="charts"/> hold every live difficulty of <paramref name="listing"/>: for each, a chart
        /// whose md5 is the listed checksum and whose own BeatmapID is the listed id.
        /// </summary>
        public static ReviewCopyCoverage Check(APIMapReviewList listing, IReadOnlyList<ReviewCopyChart> charts)
        {
            if (listing.Beatmaps.Count == 0)
                return ReviewCopyCoverage.Unreadable;

            var result = ReviewCopyCoverage.Covered;

            foreach (var live in listing.Beatmaps)
            {
                var sameBytes = charts.Where(c => string.Equals(c.MD5, live.Checksum, StringComparison.OrdinalIgnoreCase)).ToList();

                if (sameBytes.Any(c => c.Decoded?.BeatmapInfo.OnlineID == live.Id))
                    continue;

                // The listed bytes arrived but could not be read: fetching again will not help.
                if (sameBytes.Count > 0 && sameBytes.All(c => c.Decoded == null))
                    return ReviewCopyCoverage.Unreadable;

                result = ReviewCopyCoverage.Mismatch;
            }

            return result;
        }

        /// <summary>
        /// Whether the file with <paramref name="sha256"/> is in the local file store: a row for it, and the file on disk.
        /// </summary>
        public bool IsPresentLocally(string sha256) => realm.Run(r => isPresent(r, sha256.ToLowerInvariant()));

        /// <summary>
        /// Registers the files and builds the copy of <paramref name="listing"/>'s upload.
        /// </summary>
        /// <param name="listing">The upload's live difficulties, which <paramref name="charts"/> must cover (<see cref="Check"/>).</param>
        /// <param name="charts">The upload's top-level <c>.osu</c> files. Only the live ones become difficulties.</param>
        /// <param name="otherFiles">Every other file of the upload. One without contents must already be in the file store,
        /// unless it is a video, which is left out; but never one that a chart names as its audio (<see cref="ReviewCopyMedia"/>).</param>
        /// <param name="cancellationToken">Stops the build between files.</param>
        /// <exception cref="ReviewCopyMissingFileException">A file without contents is not in the file store.</exception>
        public ReviewCopy Build(APIMapReviewList listing, IReadOnlyList<ReviewCopyChart> charts, IReadOnlyList<ReviewCopyFile> otherFiles, CancellationToken cancellationToken)
        {
            if (Check(listing, charts) != ReviewCopyCoverage.Covered)
                throw new InvalidOperationException(@"The charts do not cover the listing.");

            var live = listing.Beatmaps.Select(b => (Listed: b, Chart: charts.First(c => string.Equals(c.MD5, b.Checksum, StringComparison.OrdinalIgnoreCase)
                                                                                     && c.Decoded?.BeatmapInfo.OnlineID == b.Id)))
                              .ToList();

            var records = new List<ReviewCopyFileRecord>();
            var offsets = new double[live.Count];
            var audio = ReviewCopyMedia.AudioNamedBy(charts.Select(c => c.Content));

            realm.Run(r =>
            {
                // As the importer does: the files go to disk first and their rows are added in one short write after.
                var added = new List<RealmFile>();

                foreach (var (_, chart) in live)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    using (var stream = new MemoryStream(chart.Content, false))
                        added.Add(files.Add(stream, r, false));

                    records.Add(new ReviewCopyFileRecord(chart.Filename, chart.SHA256, chart.Content.Length));
                }

                foreach (var file in otherFiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (file.HasContent)
                    {
                        using (var stream = file.OpenRead())
                        {
                            if (stream != null)
                            {
                                using (var seekable = seekableCopyOf(stream))
                                {
                                    var stored = files.Add(seekable, r, false);
                                    added.Add(stored);
                                    records.Add(new ReviewCopyFileRecord(file.Filename, stored.Hash, seekable.Length));
                                }

                                continue;
                            }
                        }
                    }
                    else if (file.SHA256 != null && isPresent(r, file.SHA256.ToLowerInvariant()))
                    {
                        records.Add(new ReviewCopyFileRecord(file.Filename, file.SHA256.ToLowerInvariant(), file.Size ?? 0));
                        continue;
                    }

                    // Videos are never required: the copy is for placing flags, and the upload's own package leaves them out.
                    // Unless a chart's audio is the video: without it the copy is silent.
                    if (ReviewCopyMedia.MayLeaveOut(file.Filename, audio))
                        continue;

                    throw new ReviewCopyMissingFileException(file.Filename);
                }

                using (var transaction = r.BeginWrite())
                {
                    foreach (var file in added)
                    {
                        if (!file.IsManaged)
                            r.Add(file, true);
                    }

                    transaction.Commit();
                }

                for (int i = 0; i < live.Count; i++)
                    offsets[i] = reviewerOffset(r, listing.SetId, live[i].Listed.Id, live[i].Chart.Decoded!.BeatmapInfo.DifficultyName);
            });

            var set = new BeatmapSetInfo
            {
                OnlineID = (int)listing.SetId,
                DateAdded = DateTimeOffset.UtcNow,
                Protected = true,
            };

            foreach (var record in records)
                set.Files.Add(new RealmNamedFileUsage(new RealmFile { Hash = record.SHA256 }, record.Filename));

            var difficulties = new List<ReviewCopyDifficulty>(live.Count);

            for (int i = 0; i < live.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var (listed, chart) = live[i];
                var decoded = chart.Decoded!;
                var beatmap = decoded.BeatmapInfo;

                beatmap.BeatmapSet = set;
                beatmap.OnlineMD5Hash = beatmap.MD5Hash;

                // So the reviewer judges timing with the offset they play this map at (see FramedBeatmapClock).
                beatmap.UserSettings.Offset = offsets[i];

                computeFacts(beatmap, decoded.Beatmap);

                set.Beatmaps.Add(beatmap);
                difficulties.Add(new ReviewCopyDifficulty(beatmap, listed.Id, chart.Filename, chart.MD5, chart.SHA256, chart.Content));
            }

            return new ReviewCopy(listing.SetId, listing.VersionNo, set, difficulties, records);
        }

        /// <summary>
        /// What an import computes after the decode (<see cref="BeatmapUpdater.Process"/>), straight from the decoded map.
        /// </summary>
        private static void computeFacts(BeatmapInfo beatmap, IBeatmap decoded)
        {
            decoded.BeatmapInfo.Ruleset = beatmap.Ruleset;

            var working = new FlatWorkingBeatmap(decoded);

            try
            {
                beatmap.StarRating = beatmap.Ruleset.CreateInstance().CreateDifficultyCalculator(working).Calculate().StarRating;
            }
            catch (Exception e)
            {
                Logger.Log($@"Review copy: failed to compute the star rating of {beatmap}: {e.Message}");
            }

            beatmap.UpdateStatisticsFromBeatmap(decoded);

            try
            {
                StoredBeatmapFacts.Apply(beatmap, working);
            }
            catch (Exception e)
            {
                beatmap.TargetWpm = StoredBeatmapFacts.UNPROCESSED;
                beatmap.HasIntroBeatdrop = false;
                Logger.Log($@"Review copy: failed to compute the stored typing facts of {beatmap}: {e.Message}");
            }
        }

        /// <summary>
        /// The per-map offset the reviewer set on their own copy of this difficulty: by online id, or by name within their
        /// copy of the set when their difficulty lost its id. 0 when they have none.
        /// </summary>
        private static double reviewerOffset(Realm r, long setId, long beatmapId, string difficultyName)
        {
            int id = (int)beatmapId;

            if (id > 0)
            {
                foreach (var own in r.All<BeatmapInfo>().Where(b => b.OnlineID == id))
                {
                    if (own.BeatmapSet?.DeletePending == false)
                        return own.UserSettings?.Offset ?? 0;
                }
            }

            int ownSetId = (int)setId;

            if (ownSetId > 0)
            {
                foreach (var ownSet in r.All<BeatmapSetInfo>().Where(s => s.OnlineID == ownSetId && !s.DeletePending))
                {
                    foreach (var own in ownSet.Beatmaps)
                    {
                        if (own.DifficultyName == difficultyName)
                            return own.UserSettings?.Offset ?? 0;
                    }
                }
            }

            return 0;
        }

        private bool isPresent(Realm r, string sha256) => r.Find<RealmFile>(sha256) != null && files.Storage.Exists(new RealmFile { Hash = sha256 }.GetStoragePath());

        private static Stream seekableCopyOf(Stream stream)
        {
            if (stream.CanSeek)
                return stream;

            var copy = new MemoryStream();
            stream.CopyTo(copy);
            copy.Seek(0, SeekOrigin.Begin);
            return copy;
        }
    }

    /// <summary>
    /// One top-level <c>.osu</c> file of an upload, hashed and decoded.
    /// </summary>
    public sealed class ReviewCopyChart
    {
        public string Filename { get; }

        public byte[] Content { get; }

        /// <summary>
        /// Lowercase hex, the review listing's checksum.
        /// </summary>
        public string MD5 { get; }

        /// <summary>
        /// Lowercase hex, its name in the file store and in the disk cache.
        /// </summary>
        public string SHA256 { get; }

        /// <summary>
        /// The difficulty it decodes to, or null when it could not be read.
        /// </summary>
        public BeatmapImporter.DecodedBeatmapFile? Decoded { get; }

        internal ReviewCopyChart(string filename, byte[] content, string md5, string sha256, BeatmapImporter.DecodedBeatmapFile? decoded)
        {
            Filename = filename;
            Content = content;
            MD5 = md5;
            SHA256 = sha256;
            Decoded = decoded;
        }

        public override string ToString() => Filename;
    }

    /// <summary>
    /// How an upload's charts compare with a review listing.
    /// </summary>
    public enum ReviewCopyCoverage
    {
        /// <summary>
        /// Every live difficulty is there, with the listed checksum and id.
        /// </summary>
        Covered,

        /// <summary>
        /// Some live difficulty is not: the upload and the listing are of different versions.
        /// </summary>
        Mismatch,

        /// <summary>
        /// A live difficulty's file arrived but could not be read, or the listing has no live difficulty at all.
        /// </summary>
        Unreadable,
    }

    /// <summary>
    /// The copy needs a file that is neither in the fetch nor in the local file store.
    /// </summary>
    public class ReviewCopyMissingFileException : Exception
    {
        public string Filename { get; }

        public ReviewCopyMissingFileException(string filename)
            : base($@"The file {filename} is not available locally.")
        {
            Filename = filename;
        }
    }
}
