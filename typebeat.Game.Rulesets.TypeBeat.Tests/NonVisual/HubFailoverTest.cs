// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.Online;
using typebeat.Game.Online.API;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The SignalR hubs follow the API host failover (see <see cref="ApiHostFailoverTest"/>). Their URLs are
    /// configured on the root the session starts on and used to be captured once, so a session pinned to the
    /// direct-origin host kept its hubs on the Cloudflare host that had just failed it, reconnecting there in
    /// a loop. They are now resolved on the current root for every connection attempt, and a hub that is not
    /// connected when the failover fires tries again at once.
    /// </summary>
    [TestFixture]
    public class HubFailoverTest
    {
        private const string proxied_root = "https://typebeat.sh";
        private const string direct_root = "https://bss.typebeat.sh";

        [Test]
        public void AHubUrlKeepsItsPathOnTheNewRoot()
        {
            Assert.Multiple(() =>
            {
                Assert.That(HubClientConnector.OnApiRoot($"{proxied_root}/signalr/spectator", proxied_root, direct_root), Is.EqualTo($"{direct_root}/signalr/spectator"));
                Assert.That(HubClientConnector.OnApiRoot($"{proxied_root}/signalr/multiplayer", proxied_root, direct_root), Is.EqualTo($"{direct_root}/signalr/multiplayer"));

                Assert.That(HubClientConnector.OnApiRoot($"{proxied_root}/signalr/spectator", proxied_root, proxied_root), Is.EqualTo($"{proxied_root}/signalr/spectator"),
                    "a session that has not failed over keeps the configured URL");

                Assert.That(HubClientConnector.OnApiRoot("https://hubs.example.com/spectator", proxied_root, direct_root), Is.EqualTo("https://hubs.example.com/spectator"),
                    "a hub on a host of its own does not follow the API");
                Assert.That(HubClientConnector.OnApiRoot("https://typebeat.shop/signalr/spectator", proxied_root, direct_root), Is.EqualTo("https://typebeat.shop/signalr/spectator"),
                    "only the root itself is replaced, never a host it is a prefix of");
            });
        }

        /// <summary>
        /// The real <see cref="APIAccess"/> on the production endpoints, with no login (nothing goes on the
        /// wire): after the failover every hub connector it handed out, and every one it hands out later,
        /// resolves its URL on the direct-origin host, on the same path.
        /// </summary>
        [Test]
        public void AFailedOverSessionResolvesItsHubUrlsOnTheNewRoot()
        {
            string storagePath = Path.Combine(Path.GetTempPath(), $"typebeat-hub-failover-{Guid.NewGuid():N}");

            try
            {
                var config = new OsuConfigManager(new NativeStorage(storagePath));
                var endpoints = new TypebeatEndpointConfiguration();
                var api = new APIAccess(new OsuGameBase(), config, endpoints, "test");

                try
                {
                    var spectator = (HubClientConnector)api.GetHubConnector("spectator", endpoints.SpectatorUrl)!;
                    var multiplayer = (HubClientConnector)api.GetHubConnector("multiplayer", endpoints.MultiplayerUrl)!;
                    var metadata = (HubClientConnector)api.GetHubConnector("metadata", endpoints.MetadataUrl)!;

                    Assert.Multiple(() =>
                    {
                        Assert.That(spectator.Endpoint, Is.EqualTo($"{proxied_root}/signalr/spectator"));
                        Assert.That(multiplayer.Endpoint, Is.EqualTo($"{proxied_root}/signalr/multiplayer"));
                        Assert.That(metadata.Endpoint, Is.EqualTo($"{proxied_root}/signalr/metadata"));
                    });

                    // The transport failure APIAccess fails over on.
                    typeof(APIAccess).GetMethod("handleFailure", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(api, null);

                    Assert.That(endpoints.APIUrl, Is.EqualTo(direct_root), "the session failed over");

                    var later = (HubClientConnector)api.GetHubConnector("later", endpoints.SpectatorUrl)!;

                    Assert.Multiple(() =>
                    {
                        Assert.That(spectator.Endpoint, Is.EqualTo($"{direct_root}/signalr/spectator"));
                        Assert.That(multiplayer.Endpoint, Is.EqualTo($"{direct_root}/signalr/multiplayer"));
                        Assert.That(metadata.Endpoint, Is.EqualTo($"{direct_root}/signalr/metadata"));
                        Assert.That(later.Endpoint, Is.EqualTo($"{direct_root}/signalr/spectator"), "a hub connected after the failover");
                    });

                    spectator.Dispose();
                    multiplayer.Dispose();
                    metadata.Dispose();
                    later.Dispose();
                }
                finally
                {
                    api.Dispose();
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(storagePath, true);
                }
                catch
                {
                    // best effort: the config manager may still hold its file for a moment.
                }
            }
        }

        /// <summary>
        /// The whole path through the real <see cref="APIAccess"/>, on a stand-in pair of hosts: a hub it handed
        /// out is stalled on the host that fails, and the failover the API performs sends that hub to the new
        /// root at once, instead of leaving it there for the HTTP timeout (100 seconds) or the retry back-off
        /// (up to two minutes). The session has no login, so its own loop is stopped and it is put online by
        /// hand, which is the state a hub connects in.
        /// </summary>
        [Test]
        public void TheFailoverSendsAStalledHubToTheNewRootAtOnce()
        {
            using var stalled = new LoopbackServer(answer: false);
            using var answering = new LoopbackServer(answer: true);

            string storagePath = Path.Combine(Path.GetTempPath(), $"typebeat-hub-failover-{Guid.NewGuid():N}");

            try
            {
                var config = new OsuConfigManager(new NativeStorage(storagePath));
                var endpoints = new EndpointConfiguration
                {
                    APIUrl = stalled.Root,
                    WebsiteUrl = stalled.Root,
                    SpectatorUrl = $"{stalled.Root}/signalr/spectator",
                };
                var api = new APIAccess(new OsuGameBase(), config, endpoints, "test", new ApiHostSelector(stalled.Root, answering.Root));
                var state = (Bindable<APIState>)typeof(APIAccess).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(api)!;

                try
                {
                    goOnline(api, state);

                    using var spectator = (HubClientConnector)api.GetHubConnector("spectator", endpoints.SpectatorUrl)!;

                    waitFor(() => stalled.Paths.Contains("/signalr/spectator/negotiate"), "the hub to stall on the host that fails");

                    // The transport failure APIAccess fails over on.
                    typeof(APIAccess).GetMethod("handleFailure", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(api, null);

                    Assert.That(endpoints.APIUrl, Is.EqualTo(answering.Root), "the session failed over");

                    waitFor(() => answering.Paths.Contains("/signalr/spectator/negotiate"), "the hub to try the new root");
                }
                finally
                {
                    // every connector, the notifications one included, stops trying.
                    state.Value = APIState.Offline;
                    api.Dispose();
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(storagePath, true);
                }
                catch
                {
                    // best effort: the config manager may still hold its file for a moment.
                }
            }
        }

        /// <summary>
        /// Stops the API loop of a session with no login, which holds it at <see cref="APIState.Offline"/>, and
        /// puts the session online.
        /// </summary>
        private static void goOnline(APIAccess api, Bindable<APIState> state)
        {
            ((CancellationTokenSource)typeof(APIAccess).GetField("cancellationToken", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(api)!).Cancel();

            // the loop may write Offline once more on its way out.
            waitFor(() =>
            {
                state.Value = APIState.Online;
                Thread.Sleep(200);
                return state.Value == APIState.Online;
            }, "the session to stay online");
        }

        /// <summary>
        /// The cohort the failover exists for sees sustained connections stall on the proxied host, so a hub
        /// attempt there can hang for the whole HTTP timeout. When the root moves, a connector that is not
        /// connected drops that attempt and connects to the new root at once.
        /// </summary>
        [Test]
        public void AHubStalledOnTheFailedHostTriesTheNewRootAtOnce()
        {
            using var stalled = new LoopbackServer(answer: false);
            using var answering = new LoopbackServer(answer: true);

            var api = new DummyAPIAccess();
            api.Endpoints.APIUrl = stalled.Root;

            string configured = $"{stalled.Root}/signalr/spectator";

            using var connector = new HubClientConnector("spectator", () => HubClientConnector.OnApiRoot(configured, stalled.Root, api.Endpoints.APIUrl), api, "test");

            waitFor(() => stalled.Connections > 0, "the hub to reach the stalled host");

            api.Endpoints.APIUrl = answering.Root;
            connector.ApiRootMoved();

            waitFor(() => answering.Paths.Contains("/signalr/spectator/negotiate"), "the hub to try the new root");
        }

        private static void waitFor(Func<bool> condition, string what)
        {
            var stopwatch = Stopwatch.StartNew();

            while (!condition())
            {
                if (stopwatch.Elapsed > TimeSpan.FromSeconds(10))
                    Assert.Fail($"timed out waiting for {what}");

                Thread.Sleep(20);
            }
        }

        /// <summary>
        /// A loopback HTTP endpoint that records the path of every request and either answers it with a 404, or
        /// never answers (a stalled path).
        /// </summary>
        private sealed class LoopbackServer : IDisposable
        {
            private readonly TcpListener listener;
            private readonly bool answer;
            private readonly ConcurrentQueue<string> paths = new ConcurrentQueue<string>();
            private readonly ConcurrentBag<TcpClient> held = new ConcurrentBag<TcpClient>();
            private int connections;
            private volatile bool disposed;

            public string Root { get; }

            public IReadOnlyCollection<string> Paths => paths.ToArray();

            public int Connections => connections;

            public LoopbackServer(bool answer)
            {
                this.answer = answer;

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

                    Interlocked.Increment(ref connections);

                    if (!answer)
                        held.Add(client);

                    new Thread(() => handle(client)) { IsBackground = true }.Start();
                }
            }

            private void handle(TcpClient client)
            {
                try
                {
                    var stream = client.GetStream();
                    var reader = new StreamReader(stream, Encoding.ASCII);
                    string? requestLine = reader.ReadLine();

                    if (requestLine == null)
                        return;

                    string path = requestLine.Split(' ')[1];
                    int query = path.IndexOf('?');
                    paths.Enqueue(query >= 0 ? path[..query] : path);

                    // a stalled path holds the connection (see Dispose) and never answers.
                    if (!answer)
                        return;

                    using (client)
                    {
                        while (!string.IsNullOrEmpty(reader.ReadLine()))
                        {
                        }

                        byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        stream.Write(response, 0, response.Length);
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }
            }

            public void Dispose()
            {
                disposed = true;
                listener.Stop();

                foreach (var client in held)
                    client.Dispose();
            }
        }
    }
}
