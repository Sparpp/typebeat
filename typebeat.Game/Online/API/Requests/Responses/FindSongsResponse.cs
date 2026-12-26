// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    public class FindSongsResponse
    {
        /// <summary>
        /// The songs found, the likeliest first.
        /// </summary>
        [JsonProperty(@"songs")]
        public IReadOnlyList<APISong>? Songs { get; set; } = Array.Empty<APISong>();

        /// <summary>
        /// The <see cref="APISong.Key"/> of the song the map is of already, or null when it has none and the mapper has to
        /// choose. Means nothing in the answer to a search.
        /// </summary>
        [JsonProperty(@"selected")]
        public string? Selected { get; set; }
    }
}
