// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.Online;
using typebeat.Game.Online.API;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A hub's negotiation is the one request this client makes over HTTP/2 (the SignalR client raises it,
    /// and the hosts the hubs are served from offer HTTP/2). Where HTTP/2 to those hosts fails, which macOS
    /// players reported, no hub ever connected: no multiplayer, no spectating, no presence. The negotiation
    /// is now sent again over HTTP/1.1, and once that has worked the hubs stay on HTTP/1.1 for the session.
    /// </summary>
    [TestFixture]
    public class HubHttpVersionFallbackTest
    {
        private const string negotiate_url = "https://hub.invalid/signalr/multiplayer/negotiate?negotiateVersion=1";

        [SetUp]
        public void SetUp() => HubHttpVersionFallbackHandler.SHARED.Http11Only = false;

        [TearDown]
        public void TearDown() => HubHttpVersionFallbackHandler.SHARED.Http11Only = false;

        [Test]
        public async Task ANegotiationHttp2FailsIsSentAgainOverHttp11()
        {
            var transport = new StubTransport { FailHttp2 = true };
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            using var response = await invoker.SendAsync(negotiation(), CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20, HttpVersion.Version11 }));
                Assert.That(state.Http11Only, Is.True, "HTTP/1.1 completed what HTTP/2 failed");
            });
        }

        [Test]
        public async Task OnceHttp11HasWorkedHttp2IsNotTriedAgain()
        {
            var transport = new StubTransport { FailHttp2 = true };
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            (await invoker.SendAsync(negotiation(), CancellationToken.None).ConfigureAwait(false)).Dispose();
            transport.Versions.Clear();

            (await invoker.SendAsync(negotiation(), CancellationToken.None).ConfigureAwait(false)).Dispose();
            (await invoker.SendAsync(http2(HttpMethod.Get, "https://hub.invalid/signalr/multiplayer?id=abc"), CancellationToken.None).ConfigureAwait(false)).Dispose();

            Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version11, HttpVersion.Version11 }),
                "the next negotiation, and every other request, goes straight to HTTP/1.1");
        }

        [Test]
        public async Task Http2ThatWorksIsLeftAlone()
        {
            var transport = new StubTransport();
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            using var response = await invoker.SendAsync(negotiation(), CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20 }));
                Assert.That(state.Http11Only, Is.False);
            });
        }

        [Test]
        public async Task AResponseOfAnyStatusIsNotAFailure()
        {
            var transport = new StubTransport { Status = HttpStatusCode.Unauthorized };
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            using var response = await invoker.SendAsync(negotiation(), CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20 }), "a refusal reached the server over HTTP/2");
                Assert.That(state.Http11Only, Is.False);
            });
        }

        /// <summary>
        /// HTTP/2 can deliver the headers and then lose the stream. The caller reads the body after the
        /// handler has returned, so the handler reads it first.
        /// </summary>
        [Test]
        public async Task ABodyThatFailsOverHttp2IsAFailure()
        {
            var transport = new StubTransport { FailHttp2Body = true };
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            using var response = await invoker.SendAsync(negotiation(), CancellationToken.None).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(body, Is.EqualTo(StubTransport.NEGOTIATION));
                Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20, HttpVersion.Version11 }));
                Assert.That(state.Http11Only, Is.True);
            });
        }

        /// <summary>
        /// A host that cannot be reached at all fails both, and says nothing about HTTP/2.
        /// </summary>
        [Test]
        public void WhenHttp11FailsTooTheNextAttemptTriesHttp2Again()
        {
            var transport = new StubTransport { FailHttp2 = true, FailHttp11 = true };
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            Assert.ThrowsAsync<HttpRequestException>(() => invoker.SendAsync(negotiation(), CancellationToken.None));

            Assert.Multiple(() =>
            {
                Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20, HttpVersion.Version11 }));
                Assert.That(state.Http11Only, Is.False);
            });
        }

        [Test]
        public void ANegotiationThatWasCancelledIsNotSentAgain()
        {
            using var cancellation = new CancellationTokenSource();
            var transport = new StubTransport { FailHttp2 = true, BeforeFailing = cancellation.Cancel };
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            Assert.ThrowsAsync<HttpRequestException>(() => invoker.SendAsync(negotiation(), cancellation.Token));

            Assert.Multiple(() =>
            {
                Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20 }));
                Assert.That(state.Http11Only, Is.False);
            });
        }

        /// <summary>
        /// Only the negotiation is sent again: it has no body and opens the connection. Another request that
        /// fails is the connector's to retry, by negotiating again.
        /// </summary>
        [Test]
        public void ARequestThatIsNotTheNegotiationIsNotSentAgain()
        {
            var transport = new StubTransport { FailHttp2 = true };
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            Assert.ThrowsAsync<HttpRequestException>(() => invoker.SendAsync(http2(HttpMethod.Get, "https://hub.invalid/signalr/multiplayer?id=abc"), CancellationToken.None));

            var send = http2(HttpMethod.Post, "https://hub.invalid/signalr/multiplayer/negotiate");
            send.Content = new StringContent("{}", Encoding.UTF8);
            Assert.ThrowsAsync<HttpRequestException>(() => invoker.SendAsync(send, CancellationToken.None));

            Assert.Multiple(() =>
            {
                Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20, HttpVersion.Version20 }));
                Assert.That(state.Http11Only, Is.False);
            });
        }

        [Test]
        public async Task ARequestOnHttp11IsPassedThrough()
        {
            var transport = new StubTransport();
            var state = new HubHttpVersionFallbackHandler.VersionState();
            using var invoker = new HttpMessageInvoker(new HubHttpVersionFallbackHandler(transport, "test", state));

            (await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, negotiate_url), CancellationToken.None).ConfigureAwait(false)).Dispose();

            Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version11 }));
        }

        /// <summary>
        /// The whole path, through the real SignalR client configured the way a hub connector configures it:
        /// the client does raise its negotiation to HTTP/2, the handler does sit where it sees that, and the
        /// connector does install it. The stand-in server then offers no transport, so the connection attempt
        /// ends there, after the negotiation this is about.
        /// </summary>
        [Test]
        public void AHubConnectorNegotiatesAgainOverHttp11()
        {
            string storagePath = Path.Combine(Path.GetTempPath(), $"typebeat-hub-http-version-{Guid.NewGuid():N}");

            try
            {
                var config = new OsuConfigManager(new NativeStorage(storagePath));
                var endpoints = new TypebeatEndpointConfiguration();
                var api = new APIAccess(new OsuGameBase(), config, endpoints, "test");

                try
                {
                    // No login, so the connector itself puts nothing on the wire.
                    var connector = (HubClientConnector)api.GetHubConnector("multiplayer", endpoints.MultiplayerUrl)!;
                    var transport = new StubTransport { FailHttp2 = true };

                    HubConnection build() => new HubConnectionBuilder()
                                             .WithUrl("https://hub.invalid/signalr/multiplayer", options =>
                                             {
                                                 connector.ConfigureHttpConnection(options);

                                                 // The connector's own handlers, over the stand-in server instead of the network.
                                                 var configured = options.HttpMessageHandlerFactory;
                                                 options.HttpMessageHandlerFactory = _ => configured?.Invoke(transport) ?? transport;
                                             })
                                             .Build();

                    Assert.That(async () => await build().StartAsync().ConfigureAwait(false), Throws.Exception, "the stand-in server offers no transport");

                    Assert.Multiple(() =>
                    {
                        Assert.That(transport.Paths.Distinct(), Is.EqualTo(new[] { "/signalr/multiplayer/negotiate" }));
                        Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version20, HttpVersion.Version11 }),
                            "the client asked for HTTP/2, and the connector sent the negotiation again over HTTP/1.1");
                        Assert.That(HubHttpVersionFallbackHandler.SHARED.Http11Only, Is.True);
                    });

                    transport.Versions.Clear();

                    Assert.That(async () => await build().StartAsync().ConfigureAwait(false), Throws.Exception);
                    Assert.That(transport.Versions, Is.EqualTo(new[] { HttpVersion.Version11 }), "the next connection attempt does not try HTTP/2 first");

                    connector.Dispose();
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

        private static HttpRequestMessage negotiation() => http2(HttpMethod.Post, negotiate_url);

        /// <summary>
        /// A request as it reaches the handler: the SignalR client has already raised it to HTTP/2.
        /// </summary>
        private static HttpRequestMessage http2(HttpMethod method, string url) => new HttpRequestMessage(method, url) { Version = HttpVersion.Version20 };

        /// <summary>
        /// Stands in for the network: records the HTTP version each request arrived with, and fails the
        /// versions it is told to the way a transport does.
        /// </summary>
        private class StubTransport : HttpMessageHandler
        {
            public const string NEGOTIATION = @"{""connectionId"":""c"",""connectionToken"":""t"",""negotiateVersion"":1,""availableTransports"":[]}";

            public readonly List<Version> Versions = new List<Version>();
            public readonly List<string> Paths = new List<string>();

            public bool FailHttp2;
            public bool FailHttp2Body;
            public bool FailHttp11;
            public HttpStatusCode Status = HttpStatusCode.OK;
            public Action? BeforeFailing;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                bool isHttp2 = request.Version >= HttpVersion.Version20;

                lock (Versions)
                {
                    Versions.Add(request.Version);
                    Paths.Add(request.RequestUri!.AbsolutePath);
                }

                if (isHttp2 ? FailHttp2 : FailHttp11)
                {
                    BeforeFailing?.Invoke();
                    throw new HttpRequestException(isHttp2 ? "The HTTP/2 server sent invalid data on the connection." : "No route to host.");
                }

                var response = new HttpResponseMessage(Status) { RequestMessage = request, Version = request.Version };

                if (isHttp2 && FailHttp2Body)
                    response.Content = new StreamContent(new FailingStream());
                else
                    response.Content = new StringContent(NEGOTIATION, Encoding.UTF8, "application/json");

                return Task.FromResult(response);
            }

            protected override void Dispose(bool disposing)
            {
                // Shared between connections on purpose; there is nothing to release.
            }
        }

        private class FailingStream : Stream
        {
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new IOException("The HTTP/2 stream was reset.");
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
