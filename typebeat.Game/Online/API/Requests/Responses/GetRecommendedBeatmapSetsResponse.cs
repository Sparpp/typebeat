// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// The answer to <see cref="GetRecommendedBeatmapSetsRequest"/>: each set is exactly the shape
    /// <c>beatmapsets/search</c> returns.
    /// </summary>
    public class GetRecommendedBeatmapSetsResponse
    {
        [JsonProperty(@"beatmapsets")]
        public APIBeatmapSet[]? BeatmapSets { get; set; }
    }
}
