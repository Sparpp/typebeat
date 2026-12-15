// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Login;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Email verification at sign-in: a <c>/me</c> naming the mail method holds the API on the code form, and the
    /// form enters the emailed code once it is typed in full.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSessionVerification : OsuTestScene
    {
        private const string me_with_mail_method = @"{""id"":2,""username"":""player"",""session_verification_method"":""mail""}";

        [Test]
        public void TestMeWithTheMailMethodHoldsTheCodeForm()
        {
            MeServer server = null!;
            APIAccess api = null!;
            string storagePath = Path.Combine(Path.GetTempPath(), $"typebeat-session-verification-{Guid.NewGuid():N}");

            AddStep("sign in against a server whose /me names the mail method", () =>
            {
                server = new MeServer(me_with_mail_method);

                var config = new OsuConfigManager(new NativeStorage(storagePath));
                long expiry = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
                config.SetValue(OsuSetting.Token, $"access|{expiry}|refresh");
                config.SetValue(OsuSetting.Username, "player");

                Add(api = new APIAccess(new OsuGameBase(), config, new EndpointConfiguration { APIUrl = server.Root, WebsiteUrl = server.Root }, "test"));
            });

            AddUntilStep("waiting for the code", () => api.State.Value, () => Is.EqualTo(APIState.RequiresSecondFactorAuth));
            AddAssert("by email", () => api.SessionVerificationMethod, () => Is.EqualTo(SessionVerificationMethod.EmailMessage));
            AddAssert("the user is the one /me named", () => api.LocalUser.Value.Id, () => Is.EqualTo(2));

            AddStep("tear down", () =>
            {
                // signs out first, so the notifications connector stops trying the stand-in server.
                api.Logout();
                Remove(api, true);
                server.Dispose();

                try
                {
                    Directory.Delete(storagePath, true);
                }
                catch
                {
                    // best effort: the config manager may still hold its file for a moment.
                }
            });
        }

        [Test]
        public void TestTheFormEntersTheEmailedCodeOnceTyped()
        {
            string? sentKey = null;

            AddStep("wait for an emailed code", () =>
            {
                var dummy = (DummyAPIAccess)API;
                dummy.SessionVerificationMethod = SessionVerificationMethod.EmailMessage;
                dummy.SetState(APIState.RequiresSecondFactorAuth);
                dummy.HandleRequest = request =>
                {
                    if (request is VerifySessionRequest verify)
                        sentKey = verify.VerificationKey;

                    return false;
                };

                Child = new SecondFactorAuthForm
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                };
            });

            AddStep("type the six digits", () => this.ChildrenOfType<OsuTextBox>().Single().Current.Value = "123456");

            AddAssert("the code was sent", () => sentKey, () => Is.EqualTo("123456"));
            AddAssert("signed in", () => API.State.Value, () => Is.EqualTo(APIState.Online));
        }

        /// <summary>
        /// A loopback HTTP/1.1 server answering <c>/api/v2/me/</c> with a fixed body and everything else with a 404.
        /// </summary>
        private sealed class MeServer : IDisposable
        {
            private readonly TcpListener listener;
            private readonly string meBody;
            private volatile bool disposed;

            public string Root { get; }

            public MeServer(string meBody)
            {
                this.meBody = meBody;

                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Root = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

                new Thread(serve) { IsBackground = true }.Start();
            }

            private void serve()
            {
                while (!disposed)
                {
                    TcpClient client;

                    try
                    {
                        client = listener.AcceptTcpClient();
                    }
                    catch
                    {
                        return;
                    }

                    using (client)
                    using (var stream = client.GetStream())
                    {
                        var reader = new StreamReader(stream, Encoding.ASCII);
                        string? requestLine = reader.ReadLine();

                        if (requestLine == null)
                            continue;

                        while (!string.IsNullOrEmpty(reader.ReadLine()))
                        {
                        }

                        bool isMe = requestLine.Split(' ')[1].StartsWith("/api/v2/me/", StringComparison.Ordinal);

                        byte[] body = Encoding.UTF8.GetBytes(isMe ? meBody : "{}");
                        byte[] head = Encoding.ASCII.GetBytes(
                            $"HTTP/1.1 {(isMe ? "200 OK" : "404 Not Found")}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");

                        stream.Write(head);
                        stream.Write(body);
                        stream.Flush();
                    }
                }
            }

            public void Dispose()
            {
                disposed = true;
                listener.Stop();
            }
        }
    }
}
