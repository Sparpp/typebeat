// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Threading;
using NUnit.Framework;
using typebeat.Game.Tests;
using FrameworkWebRequest = osu.Framework.IO.Network.WebRequest;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The guard every test runs under (<see cref="NoRealNetworkAttribute"/>) refuses a request to a real server before
    /// it leaves the machine, by each route the game sends one, and lets loopback through. The refused hosts are under
    /// <c>.invalid</c>, which never resolves, so even a broken guard would reach nothing.
    /// </summary>
    [TestFixture]
    public class RealNetworkGuardTest
    {
        private const string unreachable_host = @"real-network-guard.invalid";

        [Test]
        public void RefusesEverythingButLoopback()
        {
            Assert.Multiple(() =>
            {
                Assert.That(RealNetworkGuard.Refuses(new Uri(@"https://typebeat.sh/api/v2/beatmaps/lookup")), Is.True);
                Assert.That(RealNetworkGuard.Refuses(new Uri(@"wss://typebeat.sh/notifications")), Is.True);
                Assert.That(RealNetworkGuard.Refuses(new Uri(@"http://localhost:5089/api/v2/me")), Is.False);
                Assert.That(RealNetworkGuard.Refuses(new Uri(@"http://127.0.0.1:5089/previews/1.mp3")), Is.False);
                Assert.That(RealNetworkGuard.Refuses(new Uri(@"http://[::1]:5089/")), Is.False);
            });
        }

        [Test]
        public void AnAllowanceLetsRealRequestsThroughUntilDisposed()
        {
            var uri = new Uri(@"https://typebeat.sh/");

            using (RealNetworkGuard.Allow())
            {
                var other = RealNetworkGuard.Allow();
                other.Dispose();
                other.Dispose();

                Assert.That(RealNetworkGuard.Refuses(uri), Is.False, "disposing another allowance twice must not close this one");
            }

            Assert.That(RealNetworkGuard.Refuses(uri), Is.True);
        }

        [Test]
        public void RefusesAnHttpClientRequest()
        {
            using var client = new HttpClient();

            var exception = Assert.CatchAsync(async () => await client.GetAsync($@"https://{unreachable_host}/api").ConfigureAwait(false));

            Assert.That(isRefusal(exception), Is.True, exception?.ToString());
            assertRefused(@"/api");
        }

        /// <summary>
        /// The framework's own request type, which every API request and file download is.
        /// </summary>
        [Test]
        public void RefusesAFrameworkWebRequest()
        {
            using var request = new FrameworkWebRequest($@"https://{unreachable_host}/avatars/1.png");

            var exception = Assert.Catch(() => request.Perform());

            Assert.That(isRefusal(exception), Is.True, exception?.ToString());
            assertRefused(@"/avatars/1.png");
        }

        /// <summary>
        /// The notifications client and the SignalR hubs connect over websockets.
        /// </summary>
        [Test]
        public void RefusesAWebSocket()
        {
            using var socket = new ClientWebSocket();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            var exception = Assert.CatchAsync(async () => await socket.ConnectAsync(new Uri($@"wss://{unreachable_host}/notifications"), cancellation.Token).ConfigureAwait(false));

            Assert.That(isRefusal(exception), Is.True, exception?.ToString());
            assertRefused(@"/notifications");
        }

        /// <summary>
        /// A local server (a loopback listener in a test, or a developer's local typebeat-web) is not a real server.
        /// Nothing listens on port 1, so the connection is refused by the machine itself.
        /// </summary>
        [Test]
        public void LetsLoopbackThrough()
        {
            using var client = new HttpClient();

            var exception = Assert.CatchAsync(async () => await client.GetAsync(@"http://127.0.0.1:1/").ConfigureAwait(false));

            Assert.That(isRefusal(exception), Is.False, exception?.ToString());
            Assert.That(RealNetworkGuard.TakeRefusals(), Is.Empty);
        }

        private static bool isRefusal(Exception? exception)
        {
            for (var e = exception; e != null; e = e.InnerException)
            {
                if (e is RealNetworkRequestException)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Takes the guard's refusals, expecting one for <paramref name="path"/> on the unreachable host among them. Any
        /// other refusal is a leak from elsewhere (a straggler from an earlier fixture) and still fails, as it would
        /// have after this test.
        /// </summary>
        private static void assertRefused(string path)
        {
            var refusals = RealNetworkGuard.TakeRefusals();

            Assert.That(refusals, Has.Some.Contains($@"{unreachable_host}{path}"));
            NoRealNetworkAttribute.FailOnRefusals(refusals.Where(r => !r.Contains(unreachable_host, StringComparison.Ordinal)).ToArray());
        }
    }
}
