// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using typebeat.Game.Graphics;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Screens.OnlinePlay.Components;

namespace typebeat.Game.Screens.OnlinePlay.Multiplayer.Match
{
    /// <summary>
    /// The ready / start / abort button of a multiplayer room. Rooms have no countdowns, so the host starts the match directly.
    /// </summary>
    public partial class MultiplayerReadyButton : ReadyButton
    {
        [Resolved]
        private MultiplayerClient multiplayerClient { get; set; } = null!;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        private MultiplayerRoom? room => multiplayerClient.Room;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            multiplayerClient.RoomUpdated += onRoomUpdated;
            onRoomUpdated();
        }

        private void onRoomUpdated() => Scheduler.AddOnce(() =>
        {
            updateButtonText();
            updateButtonColour();
        });

        private void updateButtonText()
        {
            if (room == null)
            {
                Text = "Ready";
                return;
            }

            var localUser = multiplayerClient.LocalUser;

            int countReady = room.Users.Count(u => u.Role == MultiplayerRoomUserRole.Player && u.State == MultiplayerUserState.Ready);
            int countTotal = room.Users.Count(u => u.Role == MultiplayerRoomUserRole.Player && u.State != MultiplayerUserState.Spectating);
            string countText = $"({countReady} / {countTotal} ready)";

            if (multiplayerClient.IsReferee)
            {
                if (room.State == MultiplayerRoomState.Open)
                    Text = countReady == 0 ? $"Waiting for players... {countText}" : $"Start match {countText}";
                else
                    Text = "Abort match";

                return;
            }

            switch (localUser?.State)
            {
                case MultiplayerUserState.Spectating:
                case MultiplayerUserState.Ready:
                    Text = multiplayerClient.IsHost
                        ? $"Start match {countText}"
                        : $"Waiting for host... {countText}";
                    break;

                default:
                    // Show the abort button for the host as long as gameplay is in progress.
                    if (multiplayerClient.IsHost && room.State != MultiplayerRoomState.Open)
                        Text = "Abort the match";
                    else
                        Text = "Ready";
                    break;
            }
        }

        private void updateButtonColour()
        {
            if (room == null)
            {
                setGreen();
                return;
            }

            var localUser = multiplayerClient.LocalUser;

            switch (localUser?.State)
            {
                default:
                    // Show the abort button for the host as long as gameplay is in progress.
                    if ((multiplayerClient.IsHost || multiplayerClient.IsReferee) && room.State != MultiplayerRoomState.Open)
                        setRed();
                    else
                        setGreen();
                    break;

                case MultiplayerUserState.Spectating:
                case MultiplayerUserState.Ready:
                    if (multiplayerClient.IsHost || multiplayerClient.IsReferee)
                        setGreen();
                    else
                        setYellow();

                    break;
            }

            void setYellow() => BackgroundColour = colours.YellowDark;

            void setGreen() => BackgroundColour = colours.Green;

            void setRed() => BackgroundColour = colours.Red;
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (multiplayerClient.IsNotNull())
                multiplayerClient.RoomUpdated -= onRoomUpdated;
        }
    }
}
