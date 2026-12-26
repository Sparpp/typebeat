// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Testing;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.BeatmapListing;
using typebeat.Game.Overlays.Dashboard;
using typebeat.Game.Overlays.Toolbar;
using typebeat.Game.Tests.Visual;
using osuTK.Input;
using MatchType = typebeat.Game.Online.Rooms.MatchType;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The social features as the whole game wires them: the toolbar's social button (and its F9 hotkey) opens the dashboard
    /// with the friends list, the online list and the user search, the friend presence notices run, the metadata hub is
    /// configured on the server's own path, and a room invitation's notification takes the player into multiplayer to join
    /// the room (the room join itself is <see cref="TestSceneMultiplayerInvites"/>).
    /// </summary>
    public partial class TestSceneSocialEntryPoints : OsuGameTestScene
    {
        [Test]
        public void TestToolbarOpensTheDashboard()
        {
            DashboardOverlay dashboard = null!;

            AddUntilStep("dashboard loaded", () => (dashboard = Game.ChildrenOfType<DashboardOverlay>().SingleOrDefault()!) != null);
            AddAssert("the toolbar has the social button", () => Game.ChildrenOfType<ToolbarSocialButton>().Count(), () => Is.EqualTo(1));

            AddStep("press the social button", () => Game.ChildrenOfType<ToolbarSocialButton>().Single().TriggerClick());
            AddUntilStep("dashboard shown", () => dashboard.State.Value, () => Is.EqualTo(Visibility.Visible));

            AddAssert("friends, online and search tabs", () => dashboard.ChildrenOfType<TabControl<DashboardOverlayTabs>>().First().Items,
                () => Is.EqualTo(new[] { DashboardOverlayTabs.Friends, DashboardOverlayTabs.CurrentlyPlaying, DashboardOverlayTabs.UserSearch }));

            AddStep("press it again", () => Game.ChildrenOfType<ToolbarSocialButton>().Single().TriggerClick());
            AddUntilStep("dashboard hidden", () => dashboard.State.Value, () => Is.EqualTo(Visibility.Hidden));

            AddStep("press F9", () => InputManager.Key(Key.F9));
            AddUntilStep("dashboard shown by the hotkey", () => dashboard.State.Value, () => Is.EqualTo(Visibility.Visible));

            AddAssert("friend presence notices run", () => Game.ChildrenOfType<FriendPresenceNotifier>().Count(), () => Is.EqualTo(1));
        }

        [Test]
        public void TestTheMetadataHubIsOnTheServersPath()
        {
            AddAssert("production", () => new TypebeatEndpointConfiguration().MetadataUrl, () => Is.EqualTo("https://typebeat.sh/signalr/metadata"));
            AddAssert("a local server", () => new TypebeatEndpointConfiguration("http://localhost:5089").MetadataUrl, () => Is.EqualTo("http://localhost:5089/signalr/metadata"));
        }

        /// <summary>
        /// The language on a map's page is a link to the listing's language filter; it answered that the link type is not supported.
        /// </summary>
        [Test]
        public void TestALanguageLinkOpensTheListingFiltered()
        {
            BeatmapListingOverlay listing = null!;
            int notificationsBefore = 0;

            AddUntilStep("listing loaded", () => (listing = Game.ChildrenOfType<BeatmapListingOverlay>().SingleOrDefault()!) != null);
            AddStep("click the language", () =>
            {
                notificationsBefore = Game.Notifications.UnreadCount.Value;
                Game.HandleLink(new LinkDetails(LinkAction.FilterBeatmapSetLanguage, SearchLanguage.Japanese));
            });

            AddUntilStep("listing shown", () => listing.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("filtered to the language", () => listing.ChildrenOfType<BeatmapListingSearchControl>().SingleOrDefault()?.Language.Value, () => Is.EqualTo(SearchLanguage.Japanese));
            AddAssert("nothing was refused", () => Game.Notifications.UnreadCount.Value, () => Is.EqualTo(notificationsBefore));
        }

        [Test]
        public void TestInvitationNotificationOpensMultiplayer()
        {
            const int host_id = 58_801;
            const long room_id = 58_802;

            AddStep("serve the room and its host", () => ((DummyAPIAccess)API).HandleRequest = req =>
            {
                switch (req)
                {
                    case GetRoomRequest getRoom when getRoom.RoomId == room_id:
                        getRoom.TriggerSuccess(new Room { RoomID = room_id, Name = "Invite room", Type = MatchType.HeadToHead });
                        return true;

                    case LookupUsersRequest lookup:
                        lookup.TriggerSuccess(new GetUsersResponse { Users = lookup.UserIds.Select(id => new APIUser { Id = id, Username = $"Player {id}" }).ToList() });
                        return true;

                    default:
                        return false;
                }
            });

            AddStep("the host invites the local user", () =>
                ((IMultiplayerClient)Game.ChildrenOfType<MultiplayerClient>().Single()).Invited(host_id, room_id, "secret"));

            MultiplayerInvitationNotification? invitation = null;
            AddUntilStep("invitation posted", () => (invitation = Game.Notifications.ChildrenOfType<MultiplayerInvitationNotification>().SingleOrDefault()) != null);

            AddStep("activate it", () => invitation!.Activated!.Invoke());
            AddUntilStep("multiplayer opened to join the room", () => Game.ScreenStack.CurrentScreen is Screens.OnlinePlay.Multiplayer.Multiplayer);
        }
    }
}
