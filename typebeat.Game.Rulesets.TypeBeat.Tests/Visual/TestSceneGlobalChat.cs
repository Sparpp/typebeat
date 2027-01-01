// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Chat;
using typebeat.Game.Overlays.Chat.ChannelList;
using typebeat.Game.Overlays.Toolbar;
using typebeat.Game.Screens.Play;
using typebeat.Game.Tests.Visual;
using osuTK.Input;
using MatchType = typebeat.Game.Online.Rooms.MatchType;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Chat as the whole game wires it: the overlay and the message notifier are loaded, the toolbar's chat button sits between
    /// Social and the clock, F8 opens chat ready to type, links in chat open a channel, join a room or spectate, and /watch
    /// spectates.
    /// </summary>
    public partial class TestSceneGlobalChat : OsuGameTestScene
    {
        private const int other_id = 59_001;
        private const long room_id = 59_002;

        private static readonly APIUser other = new APIUser { Id = other_id, Username = "Alto" };

        private readonly List<string> asked = new List<string>();

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private ChatOverlay chat => Game.ChildrenOfType<ChatOverlay>().Single();

        private ChannelManager channelManager => Game.ChildrenOfType<ChannelManager>().Single();

        [SetUpSteps]
        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("serve chat, players and rooms", () =>
            {
                asked.Clear();

                dummyApi.HandleRequest = request =>
                {
                    switch (request)
                    {
                        case GetUserRequest user:
                            asked.Add($"user {user.Lookup}");

                            if (user.Lookup == other.Username || user.Lookup == other_id.ToString())
                            {
                                user.TriggerSuccess(other);
                                return true;
                            }

                            return false;

                        case JoinChannelRequest join:
                            join.TriggerSuccess();
                            return true;

                        case GetMessagesRequest messages:
                            messages.TriggerSuccess(new List<Message>());
                            return true;

                        case GetRoomRequest getRoom when getRoom.RoomId == room_id:
                            asked.Add($"room {getRoom.RoomId}");
                            getRoom.TriggerSuccess(new Room { RoomID = room_id, Name = "Linked room", Type = MatchType.HeadToHead });
                            return true;

                        case LookupUsersRequest lookup:
                            lookup.TriggerSuccess(new GetUsersResponse { Users = lookup.UserIds.Select(id => new APIUser { Id = id, Username = $"Player {id}" }).ToList() });
                            return true;

                        default:
                            return false;
                    }
                };
            });

            AddUntilStep("chat loaded", () => Game.ChildrenOfType<ChatOverlay>().SingleOrDefault()?.IsLoaded == true);
        }

        [Test]
        public void TestTheChatIsWiredIn()
        {
            AddAssert("the message notifier runs", () => Game.ChildrenOfType<MessageNotifier>().Count(), () => Is.EqualTo(1));

            AddAssert("the toolbar's chat button is between Social and the clock", () =>
            {
                var buttons = Game.ChildrenOfType<Toolbar>().Single().ChildrenOfType<ToolbarSocialButton>().Single().Parent!;
                return ((FillFlowContainer)buttons).FlowingChildren.Select(b => b.GetType()).ToArray();
            }, () => Is.EqualTo(new[]
            {
                typeof(ToolbarMusicButton), typeof(ToolbarBeatmapListingButton), typeof(ToolbarSocialButton), typeof(ToolbarChatButton),
                typeof(ToolbarClock), typeof(ToolbarUserButton), typeof(ToolbarNotificationButton),
            }));

            AddAssert("its tooltip", () => chat.Title.ToString() + " / " + chat.Description, () => Is.EqualTo("chat / talk with other players"));
        }

        [Test]
        public void TestF8OpensTheChatReadyToType()
        {
            AddStep("press F8", () => InputManager.Key(Key.F8));
            AddUntilStep("chat shown", () => chat.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("the text box has the keyboard", () => chat.ChildrenOfType<ChatTextBox>().Single().HasFocus);

            AddStep("press F8 again", () => InputManager.Key(Key.F8));
            AddUntilStep("chat hidden", () => chat.State.Value, () => Is.EqualTo(Visibility.Hidden));
        }

        [Test]
        public void TestTheChannelListNamesTheChannels()
        {
            AddStep("in two channels", () =>
            {
                channelManager.JoinChannel(new Channel { Id = 501, Name = "#typebeat", Type = ChannelType.Public });
                channelManager.JoinChannel(new Channel { Id = 502, Name = "#lobby", Type = ChannelType.Public });
            });
            AddStep("press F8", () => InputManager.Key(Key.F8));
            AddUntilStep("both are named in the list",
                () => chat.ChildrenOfType<ChannelListItem>().SelectMany(i => i.ChildrenOfType<SpriteText>()).Select(t => t.Text.ToString()),
                () => Is.SupersetOf(new[] { "#typebeat", "#lobby" }));
        }

        [Test]
        public void TestAChannelLinkOpensTheChannel()
        {
            AddStep("#typebeat is listed", () => ((BindableList<Channel>)channelManager.AvailableChannels).Add(new Channel { Id = 501, Name = "#typebeat", Type = ChannelType.Public }));

            AddStep("click #typebeat", () => Game.HandleLink(MessageFormatter.GetLinkDetails("typebeat://chan/#typebeat")));
            AddUntilStep("chat shown", () => chat.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("on #typebeat", () => channelManager.CurrentChannel.Value?.Name, () => Is.EqualTo("#typebeat"));
        }

        [Test]
        public void TestASpectateLinkSpectatesThePlayer()
        {
            AddStep("click a spectate link", () => Game.HandleLink(MessageFormatter.GetLinkDetails($"typebeat://spectate/{other_id}")));
            AddUntilStep("the player is looked up", () => asked, () => Does.Contain($"user {other_id}"));
            AddUntilStep("spectating", () => Game.ScreenStack.CurrentScreen is SoloSpectatorScreen);
        }

        [Test]
        public void TestARoomLinkJoinsTheRoom()
        {
            AddStep("click a room link", () => Game.HandleLink(MessageFormatter.GetLinkDetails($"typebeat://room/{room_id}")));
            AddUntilStep("the room is looked up", () => asked, () => Does.Contain($"room {room_id}"));
            AddUntilStep("multiplayer opened to join the room", () => Game.ScreenStack.CurrentScreen is Screens.OnlinePlay.Multiplayer.Multiplayer);
        }

        [Test]
        public void TestWatchSpectates()
        {
            Channel channel = null!;

            AddStep("in a channel", () => channel = channelManager.JoinChannel(new Channel { Id = 502, Name = "#lobby", Type = ChannelType.Public }));

            AddStep("/watch with no name", () => channelManager.PostCommand("watch", channel));
            AddUntilStep("how to use it", () => channel.Messages.LastOrDefault()?.Content, () => Is.EqualTo("Usage: /watch [user]"));

            AddStep("/watch yourself", () => channelManager.PostCommand($"watch {API.LocalUser.Value.Username}", channel));
            AddWaitStep("give it time", 5);
            AddAssert("nobody looked up", () => asked, () => Does.Not.Contain($"user {API.LocalUser.Value.Username}"));
            AddAssert("no answer", () => channel.Messages.LastOrDefault()?.Content, () => Is.EqualTo("Usage: /watch [user]"));
            AddAssert("still at the menu", () => Game.ScreenStack.CurrentScreen is not SoloSpectatorScreen);

            AddStep("/watch someone unknown", () => channelManager.PostCommand("watch Nobody", channel));
            AddUntilStep("the existing answer", () => channel.Messages.LastOrDefault()?.Content, () => Is.EqualTo("Could not fetch user 'Nobody'"));

            AddStep("/watch Alto", () => channelManager.PostCommand("watch Alto", channel));
            AddUntilStep("spectating", () => Game.ScreenStack.CurrentScreen is SoloSpectatorScreen);
        }

        [Test]
        public void TestHelpListsWatch()
        {
            Channel channel = null!;

            AddStep("in a channel", () => channel = channelManager.JoinChannel(new Channel { Id = 503, Name = "#lobby", Type = ChannelType.Public }));

            AddStep("/help", () => channelManager.PostCommand("help", channel));
            AddUntilStep("lists /watch under /chat, aligned with it", () => helpLines(channel), () => Does.Contain("/watch [user]    - Spectates the specified user."));
            AddAssert("right after /chat", () => helpLines(channel).IndexOf("/watch [user]    - Spectates the specified user."),
                () => Is.EqualTo(helpLines(channel).IndexOf("/chat [user]     - Opens a new chat tab with the specified user.") + 1));
        }

        /// <summary>The lines of the last message in the channel, whatever line endings the source was checked out with.</summary>
        private static List<string> helpLines(Channel channel)
            => channel.Messages.LastOrDefault()?.Content.Split('\n').Select(l => l.TrimEnd('\r')).ToList() ?? new List<string>();
    }
}
