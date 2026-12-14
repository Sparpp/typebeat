// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using osu.Framework.Extensions;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// The review copies kept on disk, so a copy can be made again in a later editing visit without downloading the upload
    /// again. One folder per set, <c>review-copies/sets/{set online id}/</c>, holding <c>copy.json</c> (the version, when it
    /// was last written, every file's name, SHA-256 and size, and each difficulty's online id, file name, md5 and SHA-256)
    /// and each difficulty's <c>.osu</c> as <c>{sha256}.osu</c>.
    /// </summary>
    /// <remarks>
    /// <para>Only the charts are kept here. Every other file lives in the shared file store, where the copy found or put it;
    /// one that nothing else uses is removed by the cleanup at the next start, which is why a cache entry is only usable
    /// while every file it lists (videos aside) is still in the store.</para>
    /// <para>The rest of <c>review-copies/</c> belongs to the review session (held edits, base records); nothing here
    /// touches it.</para>
    /// </remarks>
    public class ReviewCopyCache
    {
        public const string DIRECTORY = @"review-copies";

        public const string SETS_DIRECTORY = DIRECTORY + @"/sets";

        public const string ENTRY_FILENAME = @"copy.json";

        /// <summary>
        /// How long an entry nobody wrote to or used is kept (<see cref="Sweep"/>).
        /// </summary>
        public static readonly TimeSpan MAX_AGE = TimeSpan.FromDays(30);

        /// <summary>
        /// The layout of <c>copy.json</c>, so a later build can tell an older file apart.
        /// </summary>
        private const int file_version = 1;

        private readonly Storage storage;

        public ReviewCopyCache(Storage storage)
        {
            this.storage = storage;
        }

        public static string PathFor(long setId) => $@"{SETS_DIRECTORY}/{setId}";

        /// <summary>
        /// The entry for a set, or null when there is none or it cannot be read. An unreadable entry is dropped.
        /// </summary>
        internal ReviewCopyCacheEntry? Read(long setId)
        {
            string path = $@"{PathFor(setId)}/{ENTRY_FILENAME}";

            try
            {
                if (!storage.Exists(path))
                    return null;

                using (var stream = storage.GetStream(path))
                using (var reader = new StreamReader(stream))
                {
                    var entry = JsonConvert.DeserializeObject<ReviewCopyCacheEntry>(reader.ReadToEnd());

                    if (entry == null || entry.Version != file_version || entry.SetId != setId)
                        throw new InvalidDataException(@"The file is not a review copy of this set.");

                    return entry;
                }
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not read the review copy at {path}; it will be fetched again: {e}");
                Drop(setId);
                return null;
            }
        }

        /// <summary>
        /// Whether <paramref name="entry"/> can make the copy of <paramref name="listing"/>'s upload with no network: the
        /// same version, every live difficulty listed with its checksum and its chart on disk, and every other file it
        /// lists still in the local file store, videos aside unless a chart names one as its audio (<see cref="ReviewCopyMedia"/>).
        /// </summary>
        internal bool CanServe(ReviewCopyCacheEntry entry, APIMapReviewList listing, Func<string, bool> isPresentLocally)
        {
            if (entry.SetId != listing.SetId || entry.VersionNo != listing.VersionNo || listing.Beatmaps.Count == 0)
                return false;

            foreach (var live in listing.Beatmaps)
            {
                var cached = entry.Beatmaps.FirstOrDefault(b => b.Id == live.Id);

                if (cached == null || !string.Equals(cached.MD5, live.Checksum, StringComparison.OrdinalIgnoreCase))
                    return false;

                if (!storage.Exists(chartPath(entry.SetId, cached.SHA256)))
                    return false;
            }

            var charts = new List<byte[]>();

            foreach (var cached in entry.Beatmaps)
            {
                if (ReadChart(entry.SetId, cached.SHA256) is byte[] chart)
                    charts.Add(chart);
            }

            var audio = ReviewCopyMedia.AudioNamedBy(charts);

            foreach (var file in OtherFiles(entry))
            {
                if (!ReviewCopyMedia.MayLeaveOut(file.Filename, audio) && !isPresentLocally(file.SHA256))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// The files of an entry that are not one of its charts.
        /// </summary>
        internal static IEnumerable<ReviewCopyCacheEntry.CachedFile> OtherFiles(ReviewCopyCacheEntry entry)
            => entry.Files.Where(f => !entry.Beatmaps.Any(b => string.Equals(b.Filename, f.Filename, StringComparison.OrdinalIgnoreCase)));

        /// <summary>
        /// A cached chart's bytes, or null when it is missing or unreadable.
        /// </summary>
        internal byte[]? ReadChart(long setId, string sha256)
        {
            string path = chartPath(setId, sha256);

            try
            {
                if (!storage.Exists(path))
                    return null;

                using (var stream = storage.GetStream(path))
                    return stream.ReadAllBytesToArray();
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not read the cached chart at {path}: {e}");
                return null;
            }
        }

        /// <summary>
        /// Replaces the set's folder with <paramref name="copy"/>. A failure is logged and leaves no entry, so the next
        /// visit fetches again. Blocks; for a background thread.
        /// </summary>
        public virtual void Write(ReviewCopy copy, DateTimeOffset now)
        {
            Drop(copy.SetId);

            try
            {
                var directory = storage.GetStorageForDirectory(PathFor(copy.SetId));

                // Written to temporary files and moved into place, so a crash mid-write leaves no half file; the entry goes
                // last, so a folder without one (a crash before it) is never read as a copy.
                foreach (var difficulty in copy.Difficulties)
                {
                    using (var output = directory.CreateFileSafely($@"{difficulty.SHA256}.osu"))
                    using (var chart = difficulty.OpenChart())
                        chart.CopyTo(output);
                }

                writeEntry(directory, new ReviewCopyCacheEntry
                {
                    Version = file_version,
                    SetId = copy.SetId,
                    VersionNo = copy.VersionNo,
                    Written = now,
                    Files = copy.FileRecords.Select(f => new ReviewCopyCacheEntry.CachedFile { Filename = f.Filename, SHA256 = f.SHA256, Size = f.Size }).ToList(),
                    Beatmaps = copy.Difficulties.Select(d => new ReviewCopyCacheEntry.CachedBeatmap { Id = d.OnlineId, Filename = d.Filename, MD5 = d.MD5, SHA256 = d.SHA256 }).ToList(),
                });
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not keep the review copy of set {copy.SetId} on disk: {e}");
                Drop(copy.SetId);
            }
        }

        /// <summary>
        /// Records that an entry was used just now, so <see cref="Sweep"/> leaves a copy that is still being reviewed alone.
        /// </summary>
        internal void Touch(ReviewCopyCacheEntry entry, DateTimeOffset now)
        {
            try
            {
                entry.Written = now;
                writeEntry(storage.GetStorageForDirectory(PathFor(entry.SetId)), entry);
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not update the review copy of set {entry.SetId}: {e}");
            }
        }

        /// <summary>
        /// Removes a set's entry and charts.
        /// </summary>
        public void Drop(long setId)
        {
            try
            {
                if (storage.ExistsDirectory(PathFor(setId)))
                    storage.DeleteDirectory(PathFor(setId));
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not remove the review copy of set {setId}: {e}");
            }
        }

        /// <summary>
        /// Removes every entry last written or used more than <see cref="MAX_AGE"/> before <paramref name="now"/>. A folder
        /// without a readable entry goes by the time its folder was last written.
        /// </summary>
        /// <returns>How many were removed.</returns>
        public int Sweep(DateTimeOffset now)
        {
            int removed = 0;

            try
            {
                if (!storage.ExistsDirectory(SETS_DIRECTORY))
                    return 0;

                var sets = storage.GetStorageForDirectory(SETS_DIRECTORY);

                foreach (string path in sets.GetDirectories(string.Empty).ToArray())
                {
                    string name = Path.GetFileName(path.TrimEnd('/', '\\'));

                    if (now - lastWritten(sets, name) <= MAX_AGE)
                        continue;

                    try
                    {
                        sets.DeleteDirectory(name);
                        removed++;
                    }
                    catch (Exception e)
                    {
                        Logger.Log($@"Could not remove the stale review copy {name}: {e}");
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not sweep the stale review copies: {e}");
            }

            return removed;
        }

        private static DateTimeOffset lastWritten(Storage sets, string name)
        {
            try
            {
                string entryPath = $@"{name}/{ENTRY_FILENAME}";

                if (sets.Exists(entryPath))
                {
                    using (var stream = sets.GetStream(entryPath))
                    using (var reader = new StreamReader(stream))
                    {
                        var entry = JsonConvert.DeserializeObject<ReviewCopyCacheEntry>(reader.ReadToEnd());

                        if (entry != null)
                            return entry.Written;
                    }
                }
            }
            catch
            {
                // an unreadable entry goes by its folder's time below.
            }

            return new DateTimeOffset(Directory.GetLastWriteTimeUtc(sets.GetFullPath(name)), TimeSpan.Zero);
        }

        private static void writeEntry(Storage directory, ReviewCopyCacheEntry entry)
        {
            using (var stream = directory.CreateFileSafely(ENTRY_FILENAME))
            using (var writer = new StreamWriter(stream))
                writer.Write(JsonConvert.SerializeObject(entry, Formatting.Indented));
        }

        private static string chartPath(long setId, string sha256) => $@"{PathFor(setId)}/{sha256}.osu";

    }

    /// <summary>
    /// The contents of a review copy's <c>copy.json</c>.
    /// </summary>
    internal class ReviewCopyCacheEntry
    {
        [JsonProperty("version")]
        public int Version { get; set; }

        [JsonProperty("set_id")]
        public long SetId { get; set; }

        [JsonProperty("version_no")]
        public int VersionNo { get; set; }

        /// <summary>
        /// When the entry was last written or used.
        /// </summary>
        [JsonProperty("written")]
        public DateTimeOffset Written { get; set; }

        [JsonProperty("files")]
        public List<CachedFile> Files { get; set; } = new List<CachedFile>();

        [JsonProperty("beatmaps")]
        public List<CachedBeatmap> Beatmaps { get; set; } = new List<CachedBeatmap>();

        public class CachedFile
        {
            [JsonProperty("name")]
            public string Filename { get; set; } = string.Empty;

            [JsonProperty("sha256")]
            public string SHA256 { get; set; } = string.Empty;

            [JsonProperty("size")]
            public long Size { get; set; }
        }

        public class CachedBeatmap
        {
            [JsonProperty("id")]
            public long Id { get; set; }

            [JsonProperty("file")]
            public string Filename { get; set; } = string.Empty;

            [JsonProperty("md5")]
            public string MD5 { get; set; } = string.Empty;

            [JsonProperty("sha256")]
            public string SHA256 { get; set; } = string.Empty;
        }
    }
}
