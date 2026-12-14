// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using osu.Framework.Logging;
using osu.Framework.Platform;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// The base records of a set, kept at <c>review-copies/bases/{set online id}.json</c>: for each live difficulty, the
    /// version and checksums it had when the game last saw the reviewer's copy of it unedited. A difficulty edited since is
    /// known by them to have started from that version, which tells an outdated copy from an edited one on a server that
    /// sends no upload history, and warns when edits started from an older upload.
    /// </summary>
    internal class ReviewBaseRecordStore
    {
        public const string DIRECTORY = ReviewCopyCache.DIRECTORY + @"/bases";

        /// <summary>
        /// The layout of the file itself, so a later build can tell an older file apart.
        /// </summary>
        private const int file_version = 1;

        private readonly Storage storage;

        public ReviewBaseRecordStore(Storage storage)
        {
            this.storage = storage;
        }

        public static string PathFor(long setId) => $@"{DIRECTORY}/{setId}.json";

        /// <summary>
        /// The records of a set by online id: empty when there are none or they cannot be read.
        /// </summary>
        public Dictionary<long, ReviewBaseRecord> Load(long setId)
        {
            string path = PathFor(setId);
            var records = new Dictionary<long, ReviewBaseRecord>();

            try
            {
                if (!storage.Exists(path))
                    return records;

                using (var stream = storage.GetStream(path))
                using (var reader = new StreamReader(stream))
                {
                    var file = JsonConvert.DeserializeObject<BaseFile>(reader.ReadToEnd());

                    if (file == null || file.Version != file_version || file.SetId != setId)
                        throw new InvalidDataException(@"The file holds no base records of this set.");

                    foreach (var beatmap in file.Beatmaps)
                    {
                        if (beatmap.Id > 0 && !string.IsNullOrEmpty(beatmap.MD5))
                            records[beatmap.Id] = new ReviewBaseRecord(beatmap.MD5, beatmap.SHA256, beatmap.VersionNo);
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not read the base records at {path}; starting with none: {e}");
                records.Clear();
            }

            return records;
        }

        public void Save(long setId, IReadOnlyDictionary<long, ReviewBaseRecord> records)
        {
            try
            {
                var directory = storage.GetStorageForDirectory(DIRECTORY);

                using (var stream = directory.CreateFileSafely($@"{setId}.json"))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(JsonConvert.SerializeObject(new BaseFile
                    {
                        Version = file_version,
                        SetId = setId,
                        Beatmaps = records.OrderBy(r => r.Key).Select(r => new BaseFile.Beatmap
                        {
                            Id = r.Key,
                            MD5 = r.Value.MD5,
                            SHA256 = r.Value.SHA256,
                            VersionNo = r.Value.VersionNo,
                        }).ToList(),
                    }, Formatting.Indented));
                }
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not keep the base records of set {setId} on disk: {e}");
            }
        }

        private class BaseFile
        {
            [JsonProperty("version")]
            public int Version { get; set; }

            [JsonProperty("set_id")]
            public long SetId { get; set; }

            [JsonProperty("beatmaps")]
            public List<Beatmap> Beatmaps { get; set; } = new List<Beatmap>();

            public class Beatmap
            {
                [JsonProperty("id")]
                public long Id { get; set; }

                [JsonProperty("md5")]
                public string MD5 { get; set; } = string.Empty;

                [JsonProperty("sha256")]
                public string SHA256 { get; set; } = string.Empty;

                [JsonProperty("version_no")]
                public int VersionNo { get; set; }
            }
        }
    }
}
