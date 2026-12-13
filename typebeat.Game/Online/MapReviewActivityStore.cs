// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using osu.Framework.Logging;
using osu.Framework.Platform;

namespace typebeat.Game.Online
{
    /// <summary>
    /// Where <see cref="MapReviewNotifier"/> is up to, per player on this install, kept in game storage at
    /// <see cref="FILENAME"/>: the cursor of the last answer it acted on, and whether the player's one-time pass over
    /// the reviews from before notifications existed has been made.
    /// </summary>
    /// <remarks>
    /// A small file rather than a config setting, since it is keyed by player, and rather than a database column, which
    /// would make the client impossible to downgrade. Losing it costs at most one repeat of that one-time pass.
    /// </remarks>
    internal class MapReviewActivityStore
    {
        public const string FILENAME = @"map-review-activity.json";

        /// <summary>
        /// The layout of the file itself, so a later build can tell an older file apart.
        /// </summary>
        private const int file_version = 1;

        private readonly Storage storage;
        private readonly Dictionary<long, Entry> players;

        public MapReviewActivityStore(Storage storage)
        {
            this.storage = storage;
            players = load();
        }

        /// <summary>
        /// The cursor to ask from next for <paramref name="userId"/> (null when there is none), and whether their
        /// one-time pass has been made.
        /// </summary>
        public (string? Cursor, bool PassMade) Get(long userId)
            => players.TryGetValue(userId, out var entry) ? (entry.Cursor, entry.PassMade) : (null, false);

        public void Set(long userId, string cursor, bool passMade)
        {
            players[userId] = new Entry { Cursor = cursor, PassMade = passMade };
            save();
        }

        /// <summary>
        /// Drops every player's cursor, so the next check after notifications are turned back on starts from now. A
        /// player whose one-time pass had begun counts as having made it, so turning notifications off and on never
        /// repeats it; a player who never had a check keeps theirs to come.
        /// </summary>
        public void ForgetCursors()
        {
            bool changed = false;

            foreach (var entry in players.Values)
            {
                if (entry.Cursor == null)
                    continue;

                entry.Cursor = null;
                entry.PassMade = true;
                changed = true;
            }

            if (changed)
                save();
        }

        private Dictionary<long, Entry> load()
        {
            try
            {
                if (!storage.Exists(FILENAME))
                    return new Dictionary<long, Entry>();

                using (var stream = storage.GetStream(FILENAME))
                using (var reader = new StreamReader(stream))
                    return JsonConvert.DeserializeObject<StoreFile>(reader.ReadToEnd())?.Players ?? new Dictionary<long, Entry>();
            }
            catch (Exception e)
            {
                // Quietly: this runs in the background, and the cost is one repeat of the one-time pass.
                Logger.Log($@"Could not read {FILENAME}, starting afresh: {e.Message}");
                return new Dictionary<long, Entry>();
            }
        }

        private void save()
        {
            try
            {
                // Written to a temporary file and moved into place, so a crash mid-write keeps the previous one.
                using (var stream = storage.CreateFileSafely(FILENAME))
                using (var writer = new StreamWriter(stream))
                    writer.Write(JsonConvert.SerializeObject(new StoreFile { Version = file_version, Players = players }, Formatting.Indented));
            }
            catch (Exception e)
            {
                Logger.Log($@"Could not save {FILENAME}: {e.Message}");
            }
        }

        private class StoreFile
        {
            [JsonProperty("version")]
            public int Version { get; set; }

            [JsonProperty("players")]
            public Dictionary<long, Entry> Players { get; set; } = new Dictionary<long, Entry>();
        }

        private class Entry
        {
            [JsonProperty("cursor")]
            public string? Cursor { get; set; }

            [JsonProperty("pass_made")]
            public bool PassMade { get; set; }
        }
    }
}
