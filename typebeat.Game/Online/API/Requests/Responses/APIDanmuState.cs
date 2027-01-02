// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    public class APIDanmuState
    {
        public const string HELD = @"held";
        public const string SHOWN = @"shown";
        public const string REFUSED = @"refused";

        [JsonProperty("id")]
        public long Id { get; set; }

        /// <summary><see cref="HELD"/>, <see cref="SHOWN"/> or <see cref="REFUSED"/>.</summary>
        [JsonProperty("state")]
        public string State { get; set; } = string.Empty;

        /// <summary>The server's message to the author, sent with a refusal.</summary>
        [JsonProperty("message")]
        public string? Message { get; set; }
    }
}
