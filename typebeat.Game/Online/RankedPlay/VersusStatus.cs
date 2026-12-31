// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using MessagePack;

namespace typebeat.Game.Online.RankedPlay
{
    [Serializable]
    [MessagePackObject]
    public class VersusStatus
    {
        /// <summary>
        /// Whether Versus is switched on.
        /// </summary>
        [Key(0)]
        public bool Enabled { get; set; }

        /// <summary>
        /// The WPM cards are dealt around, null until enough songs qualify.
        /// </summary>
        [Key(1)]
        public int? Wpm { get; set; }

        /// <summary>
        /// How many songs qualify so far, up to <see cref="RequiredSongs"/>.
        /// </summary>
        [Key(2)]
        public int Songs { get; set; }

        [Key(3)]
        public int RequiredSongs { get; set; }

        /// <summary>
        /// Whether the languages leave enough songs for a deck at this user's level.
        /// </summary>
        [Key(4)]
        public bool EnoughSongs { get; set; }

        /// <summary>
        /// A match still running which the user dropped out of or left, and can join again.
        /// </summary>
        [Key(5)]
        public long? RejoinRoomId { get; set; }

        [Key(6)]
        public string? RejoinPassword { get; set; }
    }
}
