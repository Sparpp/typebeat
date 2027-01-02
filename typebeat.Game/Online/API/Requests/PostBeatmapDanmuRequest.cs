// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Globalization;
using System.Net.Http;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Posts a danmu of the player's on a difficulty. The website keeps their latest few there. The score token is the one of the play it
    /// was written in.
    /// </summary>
    public class PostBeatmapDanmuRequest : APIRequest<APIDanmuPosted>
    {
        public readonly long BeatmapId;
        public readonly int Time;
        public readonly string Text;
        public readonly long ScoreToken;

        public PostBeatmapDanmuRequest(long beatmapId, int time, string text, long scoreToken)
        {
            BeatmapId = beatmapId;
            Time = time;
            Text = text;
            ScoreToken = scoreToken;
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Put;

            req.AddParameter(@"time", Time.ToString(CultureInfo.InvariantCulture));
            req.AddParameter(@"text", Text);
            req.AddParameter(@"score_token", ScoreToken.ToString(CultureInfo.InvariantCulture));

            return req;
        }

        protected override string Target => $@"beatmaps/{BeatmapId}/danmu";
    }
}
