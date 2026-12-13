// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// The unsent flags of one player's review of one set, kept on disk at
    /// <c>review-drafts/{user id}/{set online id}.json</c> with the round (the set version) they were placed on,
    /// so a closed editor or a crash does not lose them and a newer upload can tell they no longer apply.
    /// </summary>
    /// <remarks>
    /// A small per-machine JSON file rather than a database row: drafts are disposable, and a new database
    /// column would make the client impossible to downgrade.
    /// </remarks>
    internal class ReviewDraftStore
    {
        public const string DIRECTORY = @"review-drafts";

        /// <summary>
        /// The layout of the file itself, so a later build can tell an older file apart.
        /// </summary>
        private const int file_version = 1;

        private readonly Storage storage;

        public ReviewDraftStore(Storage storage)
        {
            this.storage = storage;
        }

        public static string PathFor(long userId, long setId) => $@"{DIRECTORY}/{userId}/{setId}.json";

        /// <summary>
        /// Reads the drafts of <paramref name="userId"/> for <paramref name="setId"/>. A missing file reads as no drafts
        /// on round 0.
        /// </summary>
        /// <returns>Null when the file could not be read. It is then set aside next to where it was (as
        /// <c>{set online id}.json.unreadable</c>) so nothing writes over it, or left where it is when even that fails.</returns>
        public (int Round, List<APIMapReviewFlag> Flags)? Load(long userId, long setId)
        {
            string path = PathFor(userId, setId);

            try
            {
                if (!storage.Exists(path))
                    return (0, new List<APIMapReviewFlag>());

                using (var stream = storage.GetStream(path))
                using (var reader = new StreamReader(stream))
                {
                    var file = JsonConvert.DeserializeObject<DraftFile>(reader.ReadToEnd());

                    if (file?.Flags == null)
                        throw new InvalidDataException(@"The file holds no list of flags.");

                    // A draft that somehow lost its local id would collide with the next one handed out.
                    var flags = file.Flags.Where(f => f.LocalId < 0).ToList();

                    foreach (var flag in flags)
                        flag.Id = 0;

                    return (file.Round, flags);
                }
            }
            catch (Exception e)
            {
                Logger.Error(e, $@"Could not read the review drafts at {path}; starting with none.");
                setAside(path);
                return null;
            }
        }

        private void setAside(string path)
        {
            string aside = path + @".unreadable";

            try
            {
                if (storage.Exists(aside))
                    storage.Delete(aside);

                storage.Move(path, aside);
            }
            catch (Exception e)
            {
                Logger.Error(e, $@"Could not set the unreadable review drafts at {path} aside.");
            }
        }

        /// <summary>
        /// Writes the drafts, or removes the file when there are none.
        /// </summary>
        public void Save(long userId, long setId, int round, IReadOnlyList<APIMapReviewFlag> flags)
        {
            string path = PathFor(userId, setId);

            try
            {
                if (flags.Count == 0)
                {
                    if (storage.Exists(path))
                        storage.Delete(path);

                    return;
                }

                var file = new DraftFile
                {
                    Version = file_version,
                    Round = round,
                    Flags = flags.ToList(),
                };

                // Written to a temporary file and moved into place, so a crash mid-write keeps the previous drafts.
                // The per-user directory is created by asking for it.
                var directory = storage.GetStorageForDirectory($@"{DIRECTORY}/{userId}");

                using (var stream = directory.CreateFileSafely($@"{setId}.json"))
                using (var writer = new StreamWriter(stream))
                    writer.Write(JsonConvert.SerializeObject(file, Formatting.Indented));
            }
            catch (Exception e)
            {
                Logger.Error(e, $@"Could not save the review drafts to {path}.");
            }
        }

        private class DraftFile
        {
            [JsonProperty("version")]
            public int Version { get; set; }

            [JsonProperty("round")]
            public int Round { get; set; }

            [JsonProperty("flags")]
            public List<APIMapReviewFlag> Flags { get; set; } = new List<APIMapReviewFlag>();
        }
    }
}
