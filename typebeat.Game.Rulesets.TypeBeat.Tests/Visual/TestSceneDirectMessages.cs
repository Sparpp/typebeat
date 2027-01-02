// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Chat;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Overlays.Profile;
using typebeat.Game.Overlays.Profile.Header.Components;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Direct messages and blocks against a dummy server: each place a direct message starts from opens one with the right
    /// player, Block asks first and then sends its request, Unblock sends its at once, both flip, a blocked player's messages go,
    /// and the two chat alerts follow their switches.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneDirectMessages : OsuTestScene
    {
        private const int other_id = 58_901;

        private static readonly APIUser other = new APIUser { Id = other_id, Username = "Alto" };

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private ChannelManager channelManager = null!;
        private ChatOverlay chatOverlay = null!;
        private NotificationOverlay notifications = null!;
        private DialogOverlay dialogs = null!;
        private Container content = null!;

        /// <summary>The targets of the direct messages opened on the server, in order.</summary>
        private readonly List<int> openedWith = new List<int>();

        /// <summary>What was asked of the server about blocks, in order.</summary>
        private readonly List<string> blockRequests = new List<string>();

        private bool refuseBlocks;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("serve chat", () =>
            {
                openedWith.Clear();
                blockRequests.Clear();
                refuseBlocks = false;
                dummyApi.LocalUserState.Blocks.Clear();
                config.SetValue(OsuSetting.NotifyOnChatMention, true);
                config.SetValue(OsuSetting.NotifyOnDirectMessage, true);

                dummyApi.HandleRequest = request =>
                {
                    switch (request)
                    {
                        case CreateChannelRequest create:
                            int target = create.Channel.Users.Single().Id;
                            openedWith.Add(target);
                            create.TriggerSuccess(new APIChatChannel { ChannelID = 9000 + openedWith.Count, RecentMessages = new List<Message>() });
                            return true;

                        case GetMessagesRequest messages:
                            messages.TriggerSuccess(new List<Message>());
                            return true;

                        case JoinChannelRequest join:
                            join.TriggerSuccess();
                            return true;

                        case BlockUserRequest block:
                            blockRequests.Add($"block {block.TargetId}");

                            if (refuseBlocks)
                            {
                                block.TriggerFailure(new InvalidOperationException("refused by the server"));
                                return true;
                            }

                            // The server's answer to the block list that follows.
                            dummyApi.LocalUserState.Blocks.Add(new APIRelation { TargetID = block.TargetId, RelationType = RelationType.Block });
                            block.TriggerSuccess();
                            return true;

                        case UnblockUserRequest unblock:
                            blockRequests.Add($"unblock {unblock.TargetId}");
                            dummyApi.LocalUserState.Blocks.RemoveAll(b => b.TargetID == unblock.TargetId);
                            unblock.TriggerSuccess();
                            return true;

                        default:
                            return false;
                    }
                };

                notifications = new NotificationOverlay();
                dialogs = new DialogOverlay();
                channelManager = new ChannelManager(API);
                chatOverlay = new ChatOverlay();

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(ChannelManager), channelManager),
                        (typeof(ChatOverlay), chatOverlay),
                        (typeof(INotificationOverlay), notifications),
                        (typeof(IDialogOverlay), dialogs),
                    },
                    Children = new Drawable[]
                    {
                        channelManager,
                        new MessageNotifier(),
                        content = new Container { RelativeSizeAxes = Axes.Both },
                        chatOverlay,
                        notifications,
                        dialogs,
                    }
                };
            });

            AddUntilStep("loaded", () => chatOverlay.IsLoaded && channelManager.IsLoaded && dialogs.IsLoaded);
        }

        [TearDownSteps]
        public void TearDownSteps()
        {
            AddStep("stop serving", () =>
            {
                dummyApi.HandleRequest = null;
                dummyApi.LocalUserState.Blocks.Clear();
            });
        }

        [Test]
        public void TestTheChatUsernameMenuStartsADirectMessage()
        {
            DrawableChatUsername username = null!;

            AddStep("a username in chat", () => content.Child = username = new DrawableChatUsername(other));
            AddUntilStep("loaded", () => username.IsLoaded);

            AddStep("choose Direct message", () => item(username.ContextMenuItems, "Direct message").Action.Value!.Invoke());
            assertDirectMessageOpened();
        }

        [Test]
        public void TestThePlayerPanelMenuStartsADirectMessage()
        {
            UserListPanel panel = null!;

            AddStep("a player panel", () => content.Child = panel = new UserListPanel(other));
            AddUntilStep("loaded", () => panel.IsLoaded);

            AddStep("choose Direct message", () => item(panel.ContextMenuItems, "Direct message").Action.Value!.Invoke());
            assertDirectMessageOpened();
        }

        [Test]
        public void TestTheProfileButtonStartsADirectMessage()
        {
            MessageUserButton button = null!;

            AddStep("the profile's message button", () => content.Child = button = new MessageUserButton());
            AddUntilStep("loaded", () => button.IsLoaded);

            AddStep("on the local player's own profile", () => button.User.Value = new UserProfileData(API.LocalUser.Value, new TypeBeatRuleset().RulesetInfo));
            AddAssert("it is hidden", () => envelopeShown(button), () => Is.False);

            AddStep("on the profile of a player who takes messages from followed players only",
                () => button.User.Value = new UserProfileData(new APIUser { Id = other_id, Username = "Alto", PMFriendsOnly = true }, new TypeBeatRuleset().RulesetInfo));
            AddAssert("it is hidden", () => envelopeShown(button), () => Is.False);

            AddStep("on another player's profile", () => button.User.Value = new UserProfileData(other, new TypeBeatRuleset().RulesetInfo));
            AddAssert("it shows", () => envelopeShown(button));
            AddAssert("its tooltip", () => button.TooltipText.ToString(), () => Is.EqualTo("Direct message"));

            AddStep("click it", () => button.TriggerClick());
            assertDirectMessageOpened();
        }

        [Test]
        public void TestBlockingAndUnblockingFromTheChatUsernameMenu()
        {
            DrawableChatUsername username = null!;
            Channel channel = null!;

            AddStep("a channel where the player spoke", () =>
            {
                channel = channelManager.JoinChannel(new Channel { Id = 70, Name = "#typebeat", Type = ChannelType.Public });
                channel.AddNewMessages(new Message(1) { ChannelId = 70, Content = "hello", Sender = other, Timestamp = DateTimeOffset.Now });
            });
            AddAssert("their message shows", () => channel.Messages.Count(m => m.SenderId == other_id), () => Is.EqualTo(1));

            AddStep("their username", () => content.Child = username = new DrawableChatUsername(other));
            AddUntilStep("loaded", () => username.IsLoaded);

            AddAssert("offers Block, not Unblock", () => texts(username.ContextMenuItems), () => Does.Contain("Block").And.Not.Contain("Unblock"));
            AddStep("choose Block", () => item(username.ContextMenuItems, "Block").Action.Value!.Invoke());
            assertAskedToBlock();
            confirmBlock();
            AddUntilStep("the block was sent", () => blockRequests, () => Is.EqualTo(new[] { $"block {other_id}" }));
            AddUntilStep("their message is hidden", () => channel.Messages.Count(m => m.SenderId == other_id), () => Is.Zero);

            AddAssert("offers Unblock, not Block", () => texts(username.ContextMenuItems), () => Does.Contain("Unblock").And.Not.Contain("Block"));
            AddStep("choose Unblock", () => item(username.ContextMenuItems, "Unblock").Action.Value!.Invoke());
            AddAssert("without asking", () => dialogs.CurrentDialog, () => Is.Null);
            AddUntilStep("the unblock was sent", () => blockRequests, () => Is.EqualTo(new[] { $"block {other_id}", $"unblock {other_id}" }));
            AddUntilStep("offers Block again", () => texts(username.ContextMenuItems), () => Does.Contain("Block").And.Not.Contain("Unblock"));
        }

        [Test]
        public void TestBlockingFromThePlayerPanelMenu()
        {
            UserListPanel panel = null!;

            AddStep("a player panel", () => content.Child = panel = new UserListPanel(other));
            AddUntilStep("loaded", () => panel.IsLoaded);

            AddStep("choose Block", () => item(panel.ContextMenuItems, "Block").Action.Value!.Invoke());
            assertAskedToBlock();
            confirmBlock();
            AddUntilStep("the block was sent", () => blockRequests, () => Is.EqualTo(new[] { $"block {other_id}" }));
            AddUntilStep("offers Unblock", () => texts(panel.ContextMenuItems), () => Does.Contain("Unblock").And.Not.Contain("Block"));

            AddStep("choose Unblock", () => item(panel.ContextMenuItems, "Unblock").Action.Value!.Invoke());
            AddAssert("without asking", () => dialogs.CurrentDialog, () => Is.Null);
            AddUntilStep("the unblock was sent", () => blockRequests, () => Is.EqualTo(new[] { $"block {other_id}", $"unblock {other_id}" }));
        }

        [Test]
        public void TestCancellingABlockFromTheChatUsernameMenuSendsNothing()
        {
            DrawableChatUsername username = null!;

            AddStep("a username in chat", () => content.Child = username = new DrawableChatUsername(other));
            AddUntilStep("loaded", () => username.IsLoaded);

            AddStep("choose Block", () => item(username.ContextMenuItems, "Block").Action.Value!.Invoke());
            assertAskedToBlock();
            cancelBlock();
            AddWaitStep("give it time", 5);
            AddAssert("nothing was sent", () => blockRequests, () => Is.Empty);
            AddAssert("still offers Block", () => texts(username.ContextMenuItems), () => Does.Contain("Block").And.Not.Contain("Unblock"));
        }

        [Test]
        public void TestCancellingABlockFromThePlayerPanelMenuSendsNothing()
        {
            UserListPanel panel = null!;

            AddStep("a player panel", () => content.Child = panel = new UserListPanel(other));
            AddUntilStep("loaded", () => panel.IsLoaded);

            AddStep("choose Block", () => item(panel.ContextMenuItems, "Block").Action.Value!.Invoke());
            assertAskedToBlock();
            cancelBlock();
            AddWaitStep("give it time", 5);
            AddAssert("nothing was sent", () => blockRequests, () => Is.Empty);
            AddAssert("still offers Block", () => texts(panel.ContextMenuItems), () => Does.Contain("Block").And.Not.Contain("Unblock"));
        }

        [Test]
        public void TestARefusedBlockIsShownWithTheServersWords()
        {
            UserListPanel panel = null!;

            AddStep("the server refuses blocks", () => refuseBlocks = true);
            AddStep("a player panel", () => content.Child = panel = new UserListPanel(other));
            AddUntilStep("loaded", () => panel.IsLoaded);

            AddStep("choose Block", () => item(panel.ContextMenuItems, "Block").Action.Value!.Invoke());
            confirmBlock();
            AddUntilStep("the refusal is shown", () => notifications.AllNotifications.Select(n => n.Text.ToString()), () => Does.Contain("refused by the server"));
            AddAssert("still offers Block", () => texts(panel.ContextMenuItems), () => Does.Contain("Block").And.Not.Contain("Unblock"));
        }

        [Test]
        public void TestADirectMessageIsAnnouncedWhileTheSwitchIsOn()
        {
            Channel pm = null!;

            AddStep("a direct message channel", () => pm = channelManager.JoinChannel(new Channel(other)));
            AddUntilStep("opened with the server", () => pm.Id, () => Is.GreaterThan(0));

            AddStep("a message arrives", () => pm.AddNewMessages(message(pm.Id, 1, "a word")));
            AddUntilStep("announced", () => notifications.AllNotifications.OfType<MessageNotifier.PrivateMessageNotification>().Count(), () => Is.EqualTo(1));

            AddStep("switch it off", () => config.SetValue(OsuSetting.NotifyOnDirectMessage, false));
            AddStep("another message arrives", () => pm.AddNewMessages(message(pm.Id, 2, "another word")));
            AddWaitStep("give it time", 5);
            AddAssert("not announced", () => notifications.AllNotifications.OfType<MessageNotifier.PrivateMessageNotification>().Count(), () => Is.EqualTo(1));
        }

        [Test]
        public void TestAMentionIsAnnouncedWhileTheSwitchIsOn()
        {
            Channel channel = null!;

            AddStep("a public channel", () => channel = channelManager.JoinChannel(new Channel { Id = 71, Name = "#lobby", Type = ChannelType.Public }));

            AddStep("someone says the player's name", () => channel.AddNewMessages(message(71, 1, $"hi {API.LocalUser.Value.Username}")));
            AddUntilStep("announced", () => notifications.AllNotifications.OfType<MessageNotifier.MentionNotification>().Count(), () => Is.EqualTo(1));

            AddStep("someone says something else", () => channel.AddNewMessages(message(71, 2, "hi everyone")));
            AddWaitStep("give it time", 5);
            AddAssert("not announced", () => notifications.AllNotifications.OfType<MessageNotifier.MentionNotification>().Count(), () => Is.EqualTo(1));

            AddStep("switch it off", () => config.SetValue(OsuSetting.NotifyOnChatMention, false));
            AddStep("someone says the name again", () => channel.AddNewMessages(message(71, 3, $"hi again {API.LocalUser.Value.Username}")));
            AddWaitStep("give it time", 5);
            AddAssert("not announced", () => notifications.AllNotifications.OfType<MessageNotifier.MentionNotification>().Count(), () => Is.EqualTo(1));
        }

        [Test]
        public void TestNowPlayingNamesNoRuleset()
        {
            var song = new BeatmapInfo { Metadata = { Artist = "Artist", Title = "Song" } };

            AddStep("typing with Double Time", () =>
            {
                SelectedMods.Value = new[] { new TypeBeatModDoubleTime() };
                session.SetValue<UserActivity?>(Static.UserOnlineActivity, new UserActivity.InSoloGame(song, new TypeBeatRuleset().RulesetInfo));
            });
            postNowPlaying();
            AddUntilStep("is typing, with no ruleset", () => posted, () => Is.EqualTo($"is typing {song.GetDisplayTitle()} +DT"));

            AddStep("mapping", () =>
            {
                SelectedMods.Value = Array.Empty<Mod>();
                session.SetValue<UserActivity?>(Static.UserOnlineActivity, new UserActivity.EditingBeatmap(song));
            });
            postNowPlaying();
            AddUntilStep("is mapping", () => posted, () => Is.EqualTo($"is mapping {song.GetDisplayTitle()}"));

            AddStep("listening", () => session.SetValue<UserActivity?>(Static.UserOnlineActivity, null));
            postNowPlaying();
            AddUntilStep("is listening to", () => posted, () => Is.EqualTo($"is listening to {Beatmap.Value.BeatmapInfo.GetDisplayTitle()}"));
        }

        private readonly SessionStatics session = new SessionStatics();

        private string? posted;

        private void postNowPlaying()
        {
            AddStep("post /np", () =>
            {
                posted = null;

                var target = new PostTarget(text => posted = text);

                content.Child = new DependencyProvidingContainer
                {
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(IChannelPostTarget), target),
                        (typeof(SessionStatics), session),
                    },
                    Children = new Drawable[] { target, new NowPlayingCommand(new Channel()) },
                };
            });
        }

        private void assertAskedToBlock()
        {
            AddUntilStep("asks first", () => dialogs.CurrentDialog, () => Is.InstanceOf<ConfirmBlockActionDialog>());
            AddAssert("naming the player", () => dialogs.CurrentDialog!.BodyText.ToString(),
                () => Is.EqualTo("Block Alto? They won't be able to message you, and you won't see their messages."));
            AddAssert("its confirm button says Block", () => dialogs.CurrentDialog!.Buttons.OfType<PopupDialogDangerousButton>().Single().Text.ToString(),
                () => Is.EqualTo("Block"));
            AddAssert("nothing sent yet", () => blockRequests, () => Is.Empty);
        }

        private void confirmBlock() => AddStep("confirm", () => dialogs.CurrentDialog!.PerformAction<PopupDialogDangerousButton>());

        private void cancelBlock() => AddStep("cancel", () => dialogs.CurrentDialog!.PerformAction<PopupDialogCancelButton>());

        private void assertDirectMessageOpened()
        {
            AddUntilStep("the chat shows", () => chatOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("on a direct message with the player", () => channelManager.CurrentChannel.Value?.Type == ChannelType.PM
                                                                         && channelManager.CurrentChannel.Value.Users.Single().Id == other_id);
            AddUntilStep("opened with the server", () => openedWith, () => Is.EqualTo(new[] { other_id }));
        }

        private static Message message(long channelId, long id, string content) => new Message(id)
        {
            ChannelId = channelId,
            Content = content,
            Sender = other,
            Timestamp = DateTimeOffset.Now,
        };

        /// <summary>Whether the button's envelope is drawn: it and everything between it and the button are present.</summary>
        private static bool envelopeShown(MessageUserButton button)
        {
            Drawable? drawable = button.ChildrenOfType<SpriteIcon>().Single(i => i.Icon.Equals(FontAwesome.Solid.Envelope));

            for (; drawable != null && drawable != button; drawable = drawable.Parent)
            {
                if (!drawable.IsPresent)
                    return false;
            }

            return true;
        }

        private static OsuMenuItem item(IEnumerable<MenuItem> items, string text) => items.OfType<OsuMenuItem>().Single(i => i.Text.Value.ToString() == text);

        private static string[] texts(IEnumerable<MenuItem> items) => items.OfType<OsuMenuItem>().Select(i => i.Text.Value.ToString()).ToArray();

        private partial class PostTarget : Component, IChannelPostTarget
        {
            private readonly Action<string> onPost;

            public PostTarget(Action<string> onPost)
            {
                this.onPost = onPost;
            }

            public void PostMessage(string text, bool isAction = false, Channel? target = null) => onPost(text);
        }
    }
}
