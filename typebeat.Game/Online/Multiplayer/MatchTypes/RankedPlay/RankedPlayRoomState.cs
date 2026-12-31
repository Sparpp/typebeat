// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using MessagePack;

namespace typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay
{
    [Serializable]
    [MessagePackObject]
    public class RankedPlayRoomState : MatchRoomState
    {
        /// <summary>
        /// The current room stage.
        /// </summary>
        [Key(0)]
        public RankedPlayStage Stage { get; set; }

        /// <summary>
        /// The current round number (1-based).
        /// </summary>
        [Key(1)]
        public int CurrentRound { get; set; }

        /// <summary>
        /// A multiplier applied to life point damage.
        /// </summary>
        [Key(2)]
        public double DamageMultiplier { get; set; } = 0.5;

        /// <summary>
        /// Both sides of the match, each under the ID of one of its players.
        /// </summary>
        [Key(3)]
        public Dictionary<int, RankedPlayUserInfo> Users { get; set; } = [];

        /// <summary>
        /// The ID of the user currently playing a card.
        /// </summary>
        [Key(4)]
        public int? ActiveUserId { get; set; }

        /// <summary>
        /// The average star rating of all cards.
        /// </summary>
        [Key(5)]
        public double StarRating { get; set; }

        /// <summary>
        /// The winner of the match.
        /// </summary>
        [Key(6)]
        public int? WinningUserId { get; set; }

        /// <summary>
        /// Users who dropped out of or left the running match, and can still join again.
        /// </summary>
        [Key(7)]
        public List<int> DisconnectedUsers { get; set; } = [];

        /// <summary>
        /// The team of each player, 0 or 1. Empty in 1v1. During a match exactly one player of each team is a key of <see cref="Users"/>, which holds the whole team's info.
        /// </summary>
        [Key(8)]
        public Dictionary<int, int> Teams { get; set; } = [];

        /// <summary>
        /// The cards each player settled on in this stage: those to replace while discarding, or the one to play.
        /// </summary>
        [Key(9)]
        public Dictionary<int, RankedPlayCardItem[]> Votes { get; set; } = [];

        /// <summary>
        /// The players who want to forfeit this round, while a teammate still in the match does not.
        /// </summary>
        [Key(10)]
        public List<int> ForfeitVotes { get; set; } = [];

        /// <summary>
        /// Whether the players pick songs from their own maps instead of being dealt cards. Kept for the next match in the room.
        /// </summary>
        [Key(11)]
        public bool OwnMaps { get; set; }

        /// <summary>
        /// With <see cref="OwnMaps"/>, the online IDs of the beatmaps played in this match, whose songs can not be picked again.
        /// </summary>
        [Key(12)]
        public List<int> PlayedBeatmaps { get; set; } = [];

        /// <summary>
        /// The user currently playing a card.
        /// </summary>
        [IgnoreMember]
        public RankedPlayUserInfo? ActiveUser => ActiveUserId == null ? null : Users[ActiveUserId.Value];

        [IgnoreMember]
        public RankedPlayUserInfo? WinningUser => WinningUserId == null ? null : Users[WinningUserId.Value];

        /// <summary>
        /// The key in <see cref="Users"/> of the side a player is on, 0 while there is none.
        /// </summary>
        public int GetSide(int userId) => Teams.TryGetValue(userId, out int team)
            ? Users.Keys.FirstOrDefault(id => Teams.TryGetValue(id, out int other) && other == team)
            : userId;

        /// <summary>
        /// The players of the side with the given key in <see cref="Users"/>, that one first.
        /// </summary>
        public int[] GetPlayers(int side) => Teams.TryGetValue(side, out int team)
            ? Teams.Where(t => t.Value == team).Select(t => t.Key).OrderBy(id => id != side).ToArray()
            : [side];
    }
}
