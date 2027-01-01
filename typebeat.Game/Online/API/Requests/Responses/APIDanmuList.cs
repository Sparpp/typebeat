// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    public class APIDanmuList
    {
        /// <summary>Sorted by time.</summary>
        [JsonProperty("danmu")]
        public List<APIDanmu> Danmu { get; set; } = new List<APIDanmu>();
    }
}
