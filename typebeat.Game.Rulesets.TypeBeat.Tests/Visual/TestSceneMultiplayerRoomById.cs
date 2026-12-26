// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.OnlinePlay.Multiplayer;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A join from Discord, which names a room by its id only: the room is looked up and joined, wherever the player is.
    /// </summary>
    public partial class TestSceneMultiplayerRoomById : OsuGameTestScene
    {
        private const long room_id = 9317;

        [Test]
        public void TestTheRoomIsLookedUpAndJoined()
        {
            AddStep("the room exists", () => answerRoomRequests(request => request.TriggerSuccess(new Room
            {
                RoomID = request.RoomId,
                Name = "Discord room",
                Host = new APIUser { Id = 2, Username = "Host" },
            })));

            AddStep("join it", () => Game.PresentMultiplayerMatch(room_id, "secret"));
            AddUntilStep("multiplayer is open", () => Game.ScreenStack.CurrentScreen is Multiplayer { IsLoaded: true });

            // There is no multiplayer server here, so all there is to see of the join is that it fails.
            AddUntilStep("the room was joined", () => notified("Failed to join multiplayer room."));
        }

        [Test]
        public void TestARoomWhichIsGone()
        {
            AddStep("the room is gone", () => answerRoomRequests(request => request.Fail(new APIException("NotFound", null))));

            AddStep("join it", () => Game.PresentMultiplayerMatch(room_id, "secret"));
            AddUntilStep("the player is told", () => notified($"Could not join multiplayer room, room could not be found (room ID: {room_id})."));
            AddAssert("still in the main menu", () => Game.ScreenStack.CurrentScreen is MainMenu);
        }

        private bool notified(string text) => Game.Notifications.AllNotifications.Any(n => n.Text.ToString().StartsWith(text, StringComparison.Ordinal));

        private void answerRoomRequests(Action<GetRoomRequest> answer) => ((DummyAPIAccess)API).HandleRequest = request =>
        {
            if (request is not GetRoomRequest { RoomId: room_id } roomRequest)
                return false;

            answer(roomRequest);
            return true;
        };
    }
}
