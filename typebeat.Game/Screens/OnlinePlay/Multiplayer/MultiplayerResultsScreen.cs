// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.Rooms;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.OnlinePlay.Playlists;

namespace typebeat.Game.Screens.OnlinePlay.Multiplayer
{
    public partial class MultiplayerResultsScreen : PlaylistItemScoreResultsScreen
    {
        // Everyone in the room is on the list, and that is what matters here.
        protected override bool ShowDetailsAfterPlay => false;

        public MultiplayerResultsScreen(ScoreInfo score, long roomId, PlaylistItem playlistItem)
            : base(score, roomId, playlistItem)
        {
        }
    }
}
