// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Notifications.WebSocket;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A room's chat while the connection its messages arrive on drops and comes back. The server sends nothing again, so what
    /// was said in between has to be fetched, and each message still shows once.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneChatReconnect : OsuTestScene
    {
        private const int channel_id = 71;

        private static readonly APIUser other = new APIUser { Id = 2, Username = "Other" };

        private SocketAPIAccess api = null!;
        private ChannelManager manager = null!;
        private Channel channel = null!;

        /// <summary>The channel's messages on the server.</summary>
        private readonly List<Message> stored = new List<Message>();

        /// <summary>The answers to posted messages, held back while this is not null.</summary>
        private List<Action>? heldAnswers;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("join a channel with a message", () =>
            {
                heldAnswers = null;
                stored.Clear();
                store("before", other);

                Children = new Drawable[]
                {
                    api = new SocketAPIAccess { HandleRequest = handleRequest },
                    manager = new ChannelManager(api),
                };
                channel = manager.JoinChannel(new Channel { Id = channel_id, Name = "#room", Type = ChannelType.Multiplayer });
            });
            AddUntilStep("its message is here", () => contents(), () => Is.EqualTo(new[] { "before" }));
        }

        [Test]
        public void TestMessagesFromWhileTheConnectionWasAwayAreFetched()
        {
            AddStep("the connection drops", () => api.Socket.Connected.Value = false);
            AddStep("another player says something", () => store("missed", other));
            AddStep("say something too", () => manager.PostMessage("mine", target: channel));
            AddUntilStep("it was sent", () => channel.Messages.Any(m => m.Content == "mine" && m is not LocalEchoMessage));

            AddStep("the connection comes back", () => api.Socket.Connected.Value = true);
            AddUntilStep("every message is here once", () => contents(), () => Is.EqualTo(new[] { "before", "missed", "mine" }));

            AddStep("a message arrives", () => push(store("after", other)));
            AddUntilStep("it is here once", () => contents(), () => Is.EqualTo(new[] { "before", "missed", "mine", "after" }));
        }

        /// <summary>
        /// The channel's messages can be fetched with the player's own among them before the server has answered its sending.
        /// </summary>
        [Test]
        public void TestAMessageFetchedBeforeItsSendingIsAnsweredShowsOnce()
        {
            AddStep("the connection drops", () => api.Socket.Connected.Value = false);
            AddStep("say something, without an answer yet", () =>
            {
                heldAnswers = new List<Action>();
                manager.PostMessage("mine", target: channel);
            });
            AddUntilStep("the server has it", () => heldAnswers!.Count, () => Is.EqualTo(1));

            AddStep("the connection comes back", () => api.Socket.Connected.Value = true);
            AddUntilStep("it is fetched", () => channel.Messages.Any(m => m.Content == "mine" && m is not LocalEchoMessage));
            AddStep("the server answers", () => heldAnswers!.Single().Invoke());
            AddUntilStep("it is here once", () => contents(), () => Is.EqualTo(new[] { "before", "mine" }));
        }

        private string[] contents() => channel.Messages.Select(m => m.Content).ToArray();

        private Message store(string content, APIUser sender)
        {
            var message = new Message(stored.Count + 1) { ChannelId = channel_id, Content = content, Sender = sender, Timestamp = DateTimeOffset.Now };
            stored.Add(message);
            return message;
        }

        private void push(Message message) => api.Socket.Receive(new SocketMessage
        {
            Event = "chat.message.new",
            Data = JObject.FromObject(new { messages = new[] { message }, users = new[] { message.Sender } }),
        });

        private bool handleRequest(APIRequest request)
        {
            switch (request)
            {
                case GetUpdatesRequest updates:
                    updates.TriggerSuccess(new GetUpdatesResponse { Presence = new List<Channel>(), Messages = new List<Message>() });
                    return true;

                case ListChannelsRequest list:
                    list.TriggerSuccess(new List<Channel>());
                    return true;

                case GetChannelRequest get:
                    get.TriggerSuccess(new GetChannelResponse { Channel = channel, Users = new List<APIUser>() });
                    return true;

                case GetMessagesRequest messages:
                    messages.TriggerSuccess(stored.Select(m => copy(m, string.Empty)).ToList());
                    return true;

                case PostMessageRequest post:
                    var answer = copy(store(post.Message.Content, api.LocalUser.Value), post.Message.Uuid);

                    if (heldAnswers != null)
                        heldAnswers.Add(() => post.TriggerSuccess(answer));
                    else
                        post.TriggerSuccess(answer);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>As the server sends a message: the uuid only on the answer to its sending, not with the channel's messages.</summary>
        private static Message copy(Message message, string uuid) => new Message(message.Id)
        {
            ChannelId = message.ChannelId,
            Content = message.Content,
            Sender = message.Sender,
            Timestamp = message.Timestamp,
            Uuid = uuid,
        };

        private partial class SocketAPIAccess : DummyAPIAccess, IAPIProvider
        {
            public readonly TestSocket Socket = new TestSocket();

            INotificationsClient IAPIProvider.NotificationsClient => Socket;

            IChatClient IAPIProvider.GetChatClient() => new WebSocketChatClient(this);
        }

        private class TestSocket : INotificationsClient
        {
            public readonly BindableBool Connected = new BindableBool(true);

            public IBindable<bool> IsConnected => Connected;

            public event Action<SocketMessage>? MessageReceived;

            public Task SendAsync(SocketMessage message, CancellationToken? cancellationToken = null) => Task.CompletedTask;

            public void Receive(SocketMessage message) => MessageReceived?.Invoke(message);
        }
    }
}
