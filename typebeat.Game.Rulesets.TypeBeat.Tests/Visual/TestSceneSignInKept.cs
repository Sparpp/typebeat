// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A sign-in ends when the server says that it is over, and survives a server that cannot be reached or restarts
    /// while the access token has to be renewed.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneSignInKept : OsuTestScene
    {
        private StubServer server = null!;
        private OsuConfigManager config = null!;
        private APIAccess api = null!;
        private string storagePath = null!;

        private string storedToken => config.Get<string>(OsuSetting.Token) ?? string.Empty;

        [SetUpSteps]
        public void SetUpSteps() => AddStep("start a server", () =>
        {
            server = new StubServer();
            storagePath = Path.Combine(Path.GetTempPath(), $"typebeat-sign-in-kept-{Guid.NewGuid():N}");
        });

        [TearDownSteps]
        public void TearDownSteps() => AddStep("tear down", () =>
        {
            if (api.IsNotNull())
            {
                // signs out first, so the notifications connector stops trying the stand-in server.
                api.Logout();
                Remove(api, true);
                api = null!;
            }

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

        [TestCase(502)]
        [TestCase(429)]
        [TestCase(0)]
        public void TestStartWhileTheServerIsAway(int answer)
        {
            AddStep("the server is away", () => server.TokenAnswer = (answer, string.Empty));
            startWith(accessTokenValid: false);

            AddUntilStep("trying to reconnect", () => api.State.Value, () => Is.EqualTo(APIState.Failing));
            AddAssert("sign-in kept", () => storedToken, () => Does.EndWith("|refresh"));

            AddStep("the server is back", () => server.TokenAnswer = StubServer.NEW_TOKEN);
            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));
            AddAssert("with the new token", () => storedToken, () => Does.StartWith("new access|").And.EndsWith("|new refresh"));
        }

        [Test]
        public void TestTokenRunsOutWhileTheServerIsAway()
        {
            GetFriendsRequest request = null!;

            startWith(accessTokenValid: true);
            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));

            AddStep("the token runs out while the server is away", () =>
            {
                server.TokenAnswer = (502, string.Empty);
                authentication().Token.Value.AccessTokenExpiry = 0;
                api.Queue(request = new GetFriendsRequest());
            });
            AddUntilStep("trying to reconnect", () => api.State.Value, () => Is.EqualTo(APIState.Failing));
            AddAssert("sign-in kept", () => storedToken, () => Does.EndWith("|refresh"));

            AddStep("the server is back", () => server.TokenAnswer = StubServer.NEW_TOKEN);
            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));
            AddUntilStep("what was asked meanwhile is answered", () => request.CompletionState, () => Is.EqualTo(APIRequestCompletionState.Completed));
        }

        [Test]
        public void TestRefreshGoesToTheSecondHost()
        {
            AddStep("start with a first host that cannot be reached", () =>
            {
                string unreachable;

                using (var closed = new StubServer())
                    unreachable = closed.Root;

                start(unreachable, false, new ApiHostSelector(unreachable, server.Root));
            });
            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));
        }

        [Test]
        public void TestRefusedRefreshTokenSignsOut()
        {
            AddStep("the server refuses the token", () => server.TokenAnswer = (400, @"{""error"":""invalid_grant"",""hint"":""expired""}"));
            startWith(accessTokenValid: false);

            AddUntilStep("signed out", () => api.State.Value == APIState.Offline && storedToken.Length == 0);
        }

        [Test]
        public void TestSigningOutDoesNotWaitForARefresh()
        {
            var release = new ManualResetEventSlim();

            AddStep("the server is slow", () => server.HoldToken = release);
            startWith(accessTokenValid: false);
            AddUntilStep("token asked for", () => server.TokenRequests, () => Is.EqualTo(1));

            AddStep("sign out", () =>
            {
                _ = Task.Delay(3000).ContinueWith(_ => release.Set());
                api.Logout();
                Assert.That(release.IsSet, Is.False, "it waited for the server");
            });
            AddUntilStep("the server answers", () => server.TokenAnswers, () => Is.EqualTo(1));
            AddWaitStep("wait", 5);
            AddAssert("still signed out", () => api.State.Value == APIState.Offline && storedToken.Length == 0);
            AddAssert("without an error", () => api.LastLoginError, () => Is.Null);
        }

        [Test]
        public void TestSigningInAgainDuringARefresh()
        {
            var release = new ManualResetEventSlim();

            startWith(accessTokenValid: true);
            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));

            AddStep("the token runs out while the server is slow", () =>
            {
                server.HoldToken = release;
                authentication().Token.Value.AccessTokenExpiry = 0;
            });
            AddUntilStep("token asked for", () => server.TokenRequests, () => Is.EqualTo(1));

            AddStep("sign out and in again", () =>
            {
                api.Logout();
                api.Login("player", "password");
                release.Set();
            });
            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));
            AddAssert("with the new sign-in", () => server.TokenRequests, () => Is.EqualTo(2));
        }

        [Test]
        public void TestRequestsDuringAnOutageShareOneRefresh()
        {
            AddAssert("one refresh for all", () =>
            {
                server.TokenAnswer = (0, string.Empty);

                var auth = new OAuth("id", "secret", new EndpointConfiguration { APIUrl = server.Root }) { TokenString = "access|1|refresh" };

                for (int i = 0; i < 5; i++)
                    Assert.That(auth.RequestAccessToken(), Is.Null);

                return server.TokenRequests;
            }, () => Is.EqualTo(1));

            startWith(accessTokenValid: true);
        }

        [Test]
        public void TestEndedLoginSignsOutOnStart()
        {
            AddStep("the login has ended", () => server.MeAnswer = (401, @"{""error"":""authentication failed""}"));
            startWith(accessTokenValid: true);

            AddUntilStep("signed out", () => api.State.Value == APIState.Offline && storedToken.Length == 0);
        }

        /// <summary>The first host hangs up on everything, or is not there at all; the second one works.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestSigningInMovesToTheOtherHost(bool there)
        {
            StubServer first = null!;

            AddStep("start the game signed out", () =>
            {
                first = new StubServer { TokenAnswer = (0, string.Empty) };

                if (!there)
                    first.Dispose();

                start(first.Root, null, new ApiHostSelector(first.Root, server.Root));
            });
            AddStep("sign in", () => api.Login("player", "password"));

            AddUntilStep("signed in", () => api.State.Value == APIState.Online);
            AddAssert("on the second host", () => first.TokenRequests > 0 == there && server.TokenRequests == 1);
            AddStep("stop the first host", () => first.Dispose());
        }

        /// <summary>A refusal is the answer, from whichever host.</summary>
        [Test]
        public void TestAWrongPasswordStaysOnTheHost()
        {
            StubServer second = null!;

            AddStep("start the game signed out", () =>
            {
                second = new StubServer();
                server.TokenAnswer = (400, @"{""error"":""invalid_grant"",""hint"":""wrong"",""message"":""wrong""}");
                start(server.Root, null, new ApiHostSelector(server.Root, second.Root));
            });
            AddStep("sign in", () => api.Login("player", "wrong"));

            AddUntilStep("refused", () => api.LastLoginError != null && api.State.Value == APIState.Offline);
            AddAssert("asked once, and only there", () => (server.TokenRequests, second.TokenRequests), () => Is.EqualTo((1, 0)));
            AddStep("stop the second host", () => second.Dispose());
        }

        /// <summary>Neither host is there: a stand-in cannot take the registration, which always goes over https.</summary>
        [Test]
        public void TestCreatingAnAccountMovesToTheOtherHost()
        {
            string second = null!;

            AddStep("start the game signed out", () =>
            {
                using var first = new StubServer();
                using var other = new StubServer();
                start(first.Root, null, new ApiHostSelector(first.Root, second = other.Root));
            });

            AddAssert("creating an account fails", () => Task.Run(() => api.CreateAccount("a@example.com", "player", "password")).ContinueWith(t => t.Exception != null).GetResultSafely());
            AddAssert("after the second host was tried", () => api.Endpoints.APIUrl, () => Is.EqualTo(second));
        }

        private OAuth authentication() => (OAuth)typeof(APIAccess).GetField("authentication", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(api)!;

        private void startWith(bool accessTokenValid)
            => AddStep("start the game", () => start(server.Root, accessTokenValid, new ApiHostSelector(server.Root)));

        private void start(string root, bool? accessTokenValid, ApiHostSelector hosts)
        {
            config = new OsuConfigManager(new NativeStorage(storagePath));

            if (accessTokenValid is bool valid)
                config.SetValue(OsuSetting.Token, $"access|{DateTimeOffset.UtcNow.AddHours(valid ? 1 : -1).ToUnixTimeSeconds()}|refresh");
            config.SetValue(OsuSetting.Username, "player");

            Add(api = new APIAccess(new OsuGameBase(), config, new EndpointConfiguration { APIUrl = root, WebsiteUrl = root }, "test", hosts));
        }

        /// <summary>
        /// A loopback HTTP/1.1 server with an answer (status and body) of its own for the token endpoint and for
        /// <c>/me</c>, and an empty list for everything else. Status 0 hangs up without an answer.
        /// </summary>
        private sealed class StubServer : IDisposable
        {
            public static readonly (int, string) NEW_TOKEN = (200, @"{""access_token"":""new access"",""expires_in"":86400,""refresh_token"":""new refresh""}");
            public static readonly (int, string) ME = (200, @"{""id"":2,""username"":""player""}");

            public (int Status, string Body) TokenAnswer = NEW_TOKEN;
            public (int Status, string Body) MeAnswer = ME;

            /// <summary>The token endpoint answers once this is set.</summary>
            public ManualResetEventSlim? HoldToken;

            public int TokenRequests;
            public int TokenAnswers;

            private readonly TcpListener listener;

            public string Root { get; }

            public StubServer()
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Root = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

                new Thread(serve) { IsBackground = true }.Start();
            }

            private void serve()
            {
                while (true)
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

                    new Thread(() => handle(client)) { IsBackground = true }.Start();
                }
            }

            private void handle(TcpClient client)
            {
                try
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        var reader = new StreamReader(stream, Encoding.ASCII);
                        string? path = reader.ReadLine()?.Split(' ')[1];

                        if (path == null)
                            return;

                        int length = 0;
                        string? header;

                        while (!string.IsNullOrEmpty(header = reader.ReadLine()))
                        {
                            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                length = int.Parse(header["Content-Length:".Length..]);
                        }

                        for (int i = 0; i < length; i++)
                            reader.Read();

                        bool isToken = path == "/oauth/token";

                        if (isToken)
                        {
                            Interlocked.Increment(ref TokenRequests);
                            HoldToken?.Wait(TimeSpan.FromSeconds(9));
                        }

                        (int status, string body) = isToken ? TokenAnswer : path.StartsWith("/api/v2/me/", StringComparison.Ordinal) ? MeAnswer : (200, "[]");

                        if (status != 0)
                        {
                            byte[] bytes = Encoding.UTF8.GetBytes(body);
                            stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Answer\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                            stream.Write(bytes);
                            stream.Flush();
                        }

                        if (isToken)
                            Interlocked.Increment(ref TokenAnswers);
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }
            }

            public void Dispose() => listener.Stop();
        }
    }
}
