// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using osu.Framework.Logging;
using osu.Framework.Platform;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// A difficulty's unsaved edits, held while its editor makes way for a review: the editor's state as the undo history
    /// encodes it, and the md5 of the saved file it was made on.
    /// </summary>
    /// <param name="BeatmapId">The local id of the reviewer's own difficulty.</param>
    /// <param name="BaseMD5">The md5 of that difficulty's saved file when the edits were held. They only go back onto that file.</param>
    /// <param name="State">The edited map, encoded.</param>
    public sealed record ReviewHeldEdits(Guid BeatmapId, string BaseMD5, string State);

    /// <summary>
    /// Held edits kept on disk at <c>review-copies/held/{beatmap id}.json</c>, so leaving the editor (or a crash) while a review
    /// is on does not lose them: they come back the next time that difficulty is opened (with a warning when its saved file has
    /// changed since they were made on it). A file whose difficulty no longer exists is swept away (<see cref="SweepOrphans"/>).
    /// </summary>
    internal class ReviewHeldEditsStore
    {
        public const string DIRECTORY = ReviewCopyCache.DIRECTORY + @"/held";

        /// <summary>
        /// The layout of the file itself, so a later build can tell an older file apart.
        /// </summary>
        private const int file_version = 1;

        private readonly Storage storage;

        public ReviewHeldEditsStore(Storage storage)
        {
            this.storage = storage;
        }

        public static string PathFor(Guid beatmapId) => $@"{DIRECTORY}/{beatmapId}.json";

        /// <summary>
        /// Whether there is a file of edits held for a difficulty, read or not.
        /// </summary>
        public bool Exists(Guid beatmapId)
        {
            try
            {
                return storage.Exists(PathFor(beatmapId));
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not look for the held edits of {beatmapId}: {e}");
                return false;
            }
        }

        /// <summary>
        /// The edits held for a difficulty, or null when there are none or they cannot be read.
        /// </summary>
        public ReviewHeldEdits? Load(Guid beatmapId)
        {
            string path = PathFor(beatmapId);

            try
            {
                if (!storage.Exists(path))
                    return null;

                using (var stream = storage.GetStream(path))
                using (var reader = new StreamReader(stream))
                {
                    var file = JsonConvert.DeserializeObject<HeldFile>(reader.ReadToEnd());

                    if (file == null || file.Version != file_version || file.BeatmapId != beatmapId || string.IsNullOrEmpty(file.State))
                        throw new InvalidDataException(@"The file holds no edits for this difficulty.");

                    return new ReviewHeldEdits(file.BeatmapId, file.BaseMD5, file.State);
                }
            }
            catch (Exception e)
            {
                Logger.Error(e, $@"Could not read the held edits at {path}.");
                return null;
            }
        }

        /// <summary>
        /// Writes the edits, replacing any held for the same difficulty. A failure is logged; the session still has them in memory.
        /// </summary>
        public void Save(ReviewHeldEdits edits)
        {
            try
            {
                var directory = storage.GetStorageForDirectory(DIRECTORY);

                // Written to a temporary file and moved into place, so a crash mid-write keeps what was there.
                using (var stream = directory.CreateFileSafely($@"{edits.BeatmapId}.json"))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(JsonConvert.SerializeObject(new HeldFile
                    {
                        Version = file_version,
                        BeatmapId = edits.BeatmapId,
                        BaseMD5 = edits.BaseMD5,
                        State = edits.State,
                    }, Formatting.Indented));
                }
            }
            catch (Exception e)
            {
                Logger.Error(e, $@"Could not keep the held edits of {edits.BeatmapId} on disk.");
            }
        }

        public void Delete(Guid beatmapId)
        {
            string path = PathFor(beatmapId);

            try
            {
                if (storage.Exists(path))
                    storage.Delete(path);
            }
            catch (Exception e)
            {
                Logger.Error(e, $@"Could not remove the held edits at {path}.");
            }
        }

        /// <summary>
        /// Removes the held edits of every difficulty that no longer exists (an update of the set replaced it, or it was
        /// deleted), since nothing could ever give them back. Blocks; for a background thread.
        /// </summary>
        /// <param name="exists">Whether the difficulty with a local id still exists.</param>
        /// <returns>How many were removed.</returns>
        public int SweepOrphans(Func<Guid, bool> exists)
        {
            int removed = 0;

            try
            {
                if (!storage.ExistsDirectory(DIRECTORY))
                    return 0;

                var directory = storage.GetStorageForDirectory(DIRECTORY);

                foreach (string path in directory.GetFiles(string.Empty, @"*.json").ToArray())
                {
                    // Anything else here (a file part way through being written) is not held edits.
                    if (!Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var beatmapId) || exists(beatmapId))
                        continue;

                    try
                    {
                        directory.Delete(Path.GetFileName(path));
                        removed++;
                    }
                    catch (Exception e)
                    {
                        Logger.Log($@"Could not remove the held edits of {beatmapId}, which no longer exists: {e}");
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not sweep the held edits of difficulties that no longer exist: {e}");
            }

            if (removed > 0)
                Logger.Log($@"Removed the held edits of {removed} difficulties that no longer exist.");

            return removed;
        }

        private class HeldFile
        {
            [JsonProperty("version")]
            public int Version { get; set; }

            [JsonProperty("beatmap_id")]
            public Guid BeatmapId { get; set; }

            [JsonProperty("base_md5")]
            public string BaseMD5 { get; set; } = string.Empty;

            [JsonProperty("state")]
            public string State { get; set; } = string.Empty;
        }
    }
}
