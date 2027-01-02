// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>One danmu on a difficulty: what was written and the beatmap time (ms) it was written at.</summary>
    public class APIDanmu
    {
        [JsonProperty("id")]
        public long Id { get; set; }

        [JsonProperty("time")]
        public int Time { get; set; }

        [JsonProperty("text")]
        public string Text { get; set; } = string.Empty;

        /// <summary>Whether it is the caller's own, which is sent while it is still held.</summary>
        [JsonProperty("own")]
        public bool Own { get; set; }
    }
}
