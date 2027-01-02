// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Globalization;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>A difficulty's danmu, sorted by time, optionally without one player's (a replay's own player).</summary>
    public class GetBeatmapDanmuRequest : APIRequest<APIDanmuList>
    {
        public readonly long BeatmapId;
        public readonly long? ExcludeUserId;

        public GetBeatmapDanmuRequest(long beatmapId, long? excludeUserId = null)
        {
            BeatmapId = beatmapId;
            ExcludeUserId = excludeUserId;
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();

            if (ExcludeUserId != null)
                req.AddParameter(@"exclude_user", ExcludeUserId.Value.ToString(CultureInfo.InvariantCulture), RequestParameterType.Query);

            return req;
        }

        protected override string Target => $@"beatmaps/{BeatmapId}/danmu";
    }
}
