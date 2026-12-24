// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// A song a map can be of. A player earns pp for their best play per song, across every mapset of it.
    /// </summary>
    public class APISong : IEquatable<APISong>
    {
        /// <summary>
        /// The <see cref="Key"/> of the entry that stands for none of the other songs. It has no names.
        /// </summary>
        public const string NEW = @"new";

        /// <summary>
        /// What names the song in a submission. Only the server reads anything into it.
        /// </summary>
        [JsonProperty(@"key")]
        public string Key { get; set; } = string.Empty;

        [JsonProperty(@"title")]
        public string Title { get; set; } = string.Empty;

        [JsonProperty(@"artist")]
        public string Artist { get; set; } = string.Empty;

        /// <summary>
        /// How many other mapsets of the song the game has.
        /// </summary>
        [JsonProperty(@"maps")]
        public int Maps { get; set; }

        [JsonIgnore]
        public bool IsNew => Key == NEW;

        public bool Equals(APISong? other) => other != null && Key == other.Key;

        public override bool Equals(object? obj) => obj is APISong other && Equals(other);

        // ReSharper disable once NonReadonlyMemberInGetHashCode
        public override int GetHashCode() => Key.GetHashCode();
    }
}
