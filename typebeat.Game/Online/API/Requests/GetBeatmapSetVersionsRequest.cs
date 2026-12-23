// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>A set's uploads, newest first. 404 when the caller may not see them.</summary>
    public class GetBeatmapSetVersionsRequest : APIRequest<APIBeatmapSetVersions>
    {
        public long SetId { get; }

        public GetBeatmapSetVersionsRequest(long setId)
        {
            SetId = setId;
        }

        protected override string Target => $@"beatmapsets/{SetId}/versions";
    }
}
