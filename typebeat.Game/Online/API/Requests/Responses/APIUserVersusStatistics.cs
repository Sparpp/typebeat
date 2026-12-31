// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    public class APIUserVersusStatistics
    {
        [JsonProperty("wins")]
        public int Wins;

        [JsonProperty("losses")]
        public int Losses;
    }
}
