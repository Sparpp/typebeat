// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    public class APIDanmuPosted
    {
        [JsonProperty("id")]
        public long Id { get; set; }

        [JsonProperty("time")]
        public int Time { get; set; }

        [JsonProperty("text")]
        public string Text { get; set; } = string.Empty;

        /// <summary>"held" until the server's check has looked at it.</summary>
        [JsonProperty("state")]
        public string State { get; set; } = string.Empty;

        /// <summary>How many of the player's oldest danmu on the difficulty went to make room for this one.</summary>
        [JsonProperty("erased")]
        public int Erased { get; set; }
    }
}
