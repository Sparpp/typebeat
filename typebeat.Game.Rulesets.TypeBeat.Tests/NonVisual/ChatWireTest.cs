// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The requests chat and direct messages send, as osu-web's API takes them: the website answers the same paths and fields.
    /// </summary>
    [TestFixture]
    public class ChatWireTest
    {
        private const string api_root = "http://localhost:5089";

        [Test]
        public void BlockingPostsTheTargetToBlocks()
        {
            var web = build(new BlockUserRequest(42));

            Assert.Multiple(() =>
            {
                Assert.That(web.Url, Is.EqualTo($"{api_root}/api/v2/blocks"));
                Assert.That(web.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(parameters(web, @"queryParameters"), Is.EquivalentTo(new[] { "target=42" }));
            });
        }

        [Test]
        public void UnblockingDeletesTheBlock()
        {
            var web = build(new UnblockUserRequest(42));

            Assert.Multiple(() =>
            {
                Assert.That(web.Url, Is.EqualTo($"{api_root}/api/v2/blocks/42"));
                Assert.That(web.Method, Is.EqualTo(HttpMethod.Delete));
            });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheFriendsOnlySwitchIsPutToMyOptions(bool followedOnly)
        {
            var web = build(new UpdateUserOptionsRequest
            {
                UserSettings = new UpdateUserOptionsRequest.UserSettingUpdate { PMFriendsOnly = followedOnly }
            });

            var body = JObject.Parse(rawContent(web));

            Assert.Multiple(() =>
            {
                Assert.That(web.Url, Is.EqualTo($"{api_root}/api/v2/me/options"));
                Assert.That(web.Method, Is.EqualTo(HttpMethod.Put));
                Assert.That(body.Properties().Select(p => p.Name), Is.EqualTo(new[] { "user" }));
                Assert.That(((JObject)body["user"]!).Properties().Select(p => p.Name), Is.EqualTo(new[] { "pm_friends_only" }));
                Assert.That(body["user"]!["pm_friends_only"]!.Value<bool>(), Is.EqualTo(followedOnly));
            });
        }

        [Test]
        public void OpeningADirectMessagePostsTheTargetToChannels()
        {
            var web = build(new CreateChannelRequest(new Channel(new APIUser { Id = 42, Username = "Alto" })));

            Assert.Multiple(() =>
            {
                Assert.That(web.Url, Is.EqualTo($"{api_root}/api/v2/chat/channels"));
                Assert.That(web.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(parameters(web, @"formParameters"), Is.EquivalentTo(new[] { "type=PM", "target_id=42" }));
            });
        }

        [Test]
        public void TheFirstDirectMessageIsPostedToNew()
        {
            var user = new APIUser { Id = 42, Username = "Alto" };
            var message = new Message { Content = "hi", IsAction = false, Uuid = "uuid-1" };

            var web = build(new CreateNewPrivateMessageRequest(user, message));

            Assert.Multiple(() =>
            {
                Assert.That(web.Url, Is.EqualTo($"{api_root}/api/v2/chat/new"));
                Assert.That(web.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(parameters(web, @"formParameters"), Is.EquivalentTo(new[] { "target_id=42", "message=hi", "is_action=false", "uuid=uuid-1" }));
            });
        }

        private static WebRequest build(APIRequest request)
        {
            var api = new DummyAPIAccess();
            api.Endpoints.APIUrl = api_root;
            request.AttachAPI(api);

            // CreateWebRequest is protected all the way up the hierarchy; invoking the base method still dispatches virtually.
            var method = typeof(APIRequest).GetMethod(@"CreateWebRequest", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "APIRequest.CreateWebRequest has been renamed; this pin needs updating.");
            return (WebRequest)method!.Invoke(request, Array.Empty<object>())!;
        }

        /// <summary>
        /// The parameters a request was given, as <c>name=value</c>. They are kept in private fields of osu-framework's
        /// <see cref="WebRequest"/> until it is performed.
        /// </summary>
        private static IEnumerable<string> parameters(WebRequest web, string field)
        {
            object? value = typeof(WebRequest).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(web);
            Assert.That(value, Is.InstanceOf<IEnumerable>(), $"WebRequest.{field} has been renamed; this pin needs updating.");

            foreach (object entry in (IEnumerable)value!)
            {
                Assert.That(entry, Is.InstanceOf<ValueTuple<string, string>>(), $"WebRequest.{field} holds something else now; this pin needs updating.");

                var (name, item) = (ValueTuple<string, string>)entry;
                yield return $"{name}={item}";
            }
        }

        private static string rawContent(WebRequest web)
        {
            object? value = typeof(WebRequest).GetField(@"rawContent", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(web);
            Assert.That(value, Is.InstanceOf<Stream>(), "WebRequest.rawContent has been renamed; this pin needs updating.");

            var stream = (Stream)value!;
            stream.Position = 0;
            return new StreamReader(stream).ReadToEnd();
        }
    }
}
