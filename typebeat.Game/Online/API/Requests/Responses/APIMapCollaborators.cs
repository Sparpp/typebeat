// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// Who works on a set: everyone for its owner, only their own rows for anybody else.
    /// </summary>
    public class APIMapCollaborators
    {
        [JsonProperty("can_invite")]
        public bool CanInvite { get; set; }

        [JsonProperty("collaborators")]
        public APIMapCollaborator[] Collaborators { get; set; } = Array.Empty<APIMapCollaborator>();
    }

    /// <summary>
    /// One player on one difficulty.
    /// </summary>
    public class APIMapCollaborator
    {
        [JsonProperty("beatmap_id")]
        public long BeatmapId { get; set; }

        [JsonProperty("difficulty")]
        public string Difficulty { get; set; } = string.Empty;

        [JsonProperty("user_id")]
        public long UserId { get; set; }

        [JsonProperty("username")]
        public string Username { get; set; } = string.Empty;

        /// <summary>
        /// False while it is an open invite.
        /// </summary>
        [JsonProperty("accepted")]
        public bool Accepted { get; set; }

        /// <summary>
        /// Whether the difficulty is on the map just now; an invite to one that is not cannot be accepted.
        /// </summary>
        [JsonProperty("on_map")]
        public bool OnMap { get; set; }
    }
}
