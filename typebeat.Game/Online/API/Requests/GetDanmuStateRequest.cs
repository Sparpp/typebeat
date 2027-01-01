// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>Where the player's own danmu stands with the server's check.</summary>
    public class GetDanmuStateRequest : APIRequest<APIDanmuState>
    {
        public readonly long DanmuId;

        public GetDanmuStateRequest(long danmuId)
        {
            DanmuId = danmuId;
        }

        protected override string Target => $@"danmu/{DanmuId}";
    }
}
