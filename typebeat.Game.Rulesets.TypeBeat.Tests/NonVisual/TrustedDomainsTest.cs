// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.IO.Stores;
using typebeat.Game.Online;
using typebeat.Game.Online.Notifications.WebSocket;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Covers the endpoint-host trust logic shared by <see cref="Game.Online.Chat.ExternalLinkOpener"/>
    /// (external link warning suppression) and <see cref="TrustedDomainOnlineStore"/> (online resource lookups).
    /// Notably pins that trust is decided on the parsed host, not a raw string prefix:
    /// "https://typebeat.sh.evil.com" must not pass as trusted.
    /// </summary>
    [TestFixture]
    public partial class TrustedDomainsTest
    {
        [TestCase("https://typebeat.sh")]
        [TestCase("https://TYPEBEAT.SH/beatmapsets/123")]
        [TestCase("https://maps.typebeat.sh/previews/123.mp3")] // subdomain of the apex (future media host)
        [TestCase("https://typebeat.mingda.sh/beatmapsets/123")] // the pre-move host: old pasted links stay trusted
        [TestCase("https://bss.typebeat.mingda.sh/releases")]
        public void TrustedUrls(string url)
            => Assert.That(TrustedDomains.IsTrustedUrl(url, new TypebeatEndpointConfiguration()), Is.True);

        [TestCase("https://typebeat.sh.evil.com/phish")] // the raw prefix bypass this logic replaces
        [TestCase("https://typebeat.sh@evil.com/phish")] // userinfo trick: actual host is evil.com
        [TestCase("https://evil.com/https://typebeat.sh")]
        [TestCase("https://eviltypebeat.sh/x")] // apex must match on a label boundary
        [TestCase("https://evil.sh/x")] // the TLD is not an apex: a two-label endpoint trusts only itself and its subdomains
        [TestCase("https://typebeat.mingda.sh.evil.com/phish")] // the same bypasses against the pre-move host
        [TestCase("https://eviltypebeat.mingda.sh/x")]
        [TestCase("https://mingda.sh")] // the pre-move apex was never type!beat's own domain
        [TestCase("https://maps.mingda.sh/previews/123.mp3")] // nor were its other subdomains
        [TestCase("mailto:someone@typebeat.sh")] // non-web schemes are never a trusted domain
        [TestCase("typebeat://s/123")]
        [TestCase("/beatmapsets/123")] // relative: callers resolve against the website root before checking
        [TestCase("not a url")]
        [TestCase("http://localhost:5089/beatmapsets/123")] // loopback is the dev server's, not production's
        [TestCase("http://127.0.0.1:8080/admin/shutdown?confirm=1")] // a server-supplied avatar must not call local services
        [TestCase("http://[::1]:8080/")]
        public void UntrustedUrls(string url)
            => Assert.That(TrustedDomains.IsTrustedUrl(url, new TypebeatEndpointConfiguration()), Is.False);

        [Test]
        public void LoopbackDevEndpointsRemainTrusted()
        {
            var devEndpoints = new TypebeatEndpointConfiguration("http://localhost:5089");

            Assert.That(TrustedDomains.IsTrustedUrl("http://localhost:5089/beatmapsets/123", devEndpoints), Is.True);
            Assert.That(TrustedDomains.IsTrustedUrl("https://evil.com/", devEndpoints), Is.False);
            // the pre-move production host is only trusted by a client configured against production.
            Assert.That(TrustedDomains.IsTrustedUrl("https://typebeat.mingda.sh/beatmapsets/123", devEndpoints), Is.False);
        }

        /// <summary>
        /// The access token is sent in a header to the notifications socket, at an address a response
        /// names. A production client sent it, unencrypted, to whatever that address was.
        /// </summary>
        [TestCase("wss://typebeat.sh/ws/notifications", true)]
        [TestCase("wss://bss.typebeat.mingda.sh/ws/notifications", true)] // the direct-origin host answers with its own name
        [TestCase("ws://typebeat.sh/ws/notifications", false)] // what a server behind a proxy that loses the scheme would name
        [TestCase("wss://evil.com/ws/notifications", false)]
        [TestCase("ws://127.0.0.1:8080/elsewhere", false)]
        [TestCase("https://typebeat.sh/ws/notifications", false)]
        [TestCase("not a url", false)]
        public void TheNotificationsSocketIsTheServers(string endpoint, bool trusted)
            => Assert.That(WebSocketNotificationsClientConnector.IsTrustedEndpoint(endpoint, new TypebeatEndpointConfiguration()), Is.EqualTo(trusted));

        [Test]
        public void TheDevelopmentServersPlainSocketIsTrustedByADevelopmentClientOnly()
        {
            var devEndpoints = new TypebeatEndpointConfiguration("http://localhost:5089");

            Assert.That(WebSocketNotificationsClientConnector.IsTrustedEndpoint("ws://localhost:5089/ws/notifications", devEndpoints), Is.True);
            Assert.That(WebSocketNotificationsClientConnector.IsTrustedEndpoint("ws://192.168.1.20:5089/ws/notifications", devEndpoints), Is.False);
            Assert.That(WebSocketNotificationsClientConnector.IsTrustedEndpoint("wss://typebeat.sh/ws/notifications", devEndpoints), Is.False);
        }

        /// <summary>
        /// Production beatmap submission is pinned to the direct-origin host that bypasses
        /// Cloudflare (see <see cref="TypebeatEndpointConfiguration.PRODUCTION_BSS_ROOT"/>),
        /// not the CF-proxied website/API root.
        /// </summary>
        [Test]
        public void ProductionBeatmapSubmissionUsesDirectOriginHost()
        {
            var endpoints = new TypebeatEndpointConfiguration();

            Assert.That(endpoints.BeatmapSubmissionServiceUrl, Does.StartWith(TypebeatEndpointConfiguration.PRODUCTION_BSS_ROOT));
        }

        /// <summary>
        /// Regression guard for the dev / TYPEBEAT_API_URL-override path: a non-production
        /// apiRoot must keep deriving BeatmapSubmissionServiceUrl from itself rather than
        /// silently targeting production's direct-origin BSS host.
        /// </summary>
        [Test]
        public void NonProductionApiRootDerivesOwnBeatmapSubmissionUrl()
        {
            var endpoints = new TypebeatEndpointConfiguration("http://localhost:5089");

            Assert.That(endpoints.BeatmapSubmissionServiceUrl, Is.EqualTo("http://localhost:5089/bss"));
        }

        /// <summary>
        /// The API host failover rewrites <see cref="EndpointConfiguration.APIUrl"/> on the instance
        /// <see cref="Game.Online.API.APIAccess"/> holds. The store reads that instance live, so once the flip lands
        /// it trusts the new host. The hosts here deliberately share no apex: production's two do, which is the only
        /// reason a snapshot used to be harmless.
        /// </summary>
        [Test]
        public void StoreTrustsTheHostAFailoverMovedTo()
        {
            var endpoints = new TypebeatEndpointConfiguration("https://typebeat.example");
            var store = new TrustedDomainOnlineStore(endpoints);

            Assert.That(store.IsTrusted("https://fallback.test/covers/1.jpg"), Is.False);

            // exactly what APIAccess does when its host selector pins the fallback.
            endpoints.APIUrl = "https://fallback.test";

            Assert.Multiple(() =>
            {
                Assert.That(store.IsTrusted("https://fallback.test/covers/1.jpg"), Is.True);
                Assert.That(store.IsTrusted("https://typebeat.example/covers/1.jpg"), Is.True, "the website host is unchanged by a failover");
            });
        }

        /// <summary>
        /// The game creates its endpoint configuration once and builds the trusted-domain store from that same
        /// instance, the one it hands to <see cref="Game.Online.API.APIAccess"/>, so the two fail over together.
        /// </summary>
        [Test]
        public void GameStoreSharesTheGameEndpointInstance()
        {
            var game = new StoreProbeGame();

            Assert.That(game.Endpoints, Is.SameAs(game.Endpoints));

            var store = game.CreateStore();
            Assert.That(store, Is.TypeOf<TrustedDomainOnlineStore>());
            Assert.That(((TrustedDomainOnlineStore)store).IsTrusted("https://fallback.test/covers/1.jpg"), Is.False);

            game.Endpoints.APIUrl = "https://fallback.test";

            Assert.That(((TrustedDomainOnlineStore)store).IsTrusted("https://fallback.test/covers/1.jpg"), Is.True);
        }

        /// <summary>
        /// A release build holds the player's sign-in and sends it to its configured server, so only a
        /// debug build lets <c>TYPEBEAT_API_URL</c> choose that server.
        /// </summary>
        [Test]
        public void OnlyADebugBuildTakesTheApiUrlOverride()
        {
            Assert.Multiple(() =>
            {
                Assert.That(OsuGameBase.ApiUrlOverride("http://localhost:5089/", debugBuild: true), Is.EqualTo("http://localhost:5089"));
                Assert.That(OsuGameBase.ApiUrlOverride("http://localhost:5089/", debugBuild: false), Is.Null);
                Assert.That(OsuGameBase.ApiUrlOverride("https://evil.example", debugBuild: false), Is.Null);
                Assert.That(OsuGameBase.ApiUrlOverride(string.Empty, debugBuild: true), Is.Null);
                Assert.That(OsuGameBase.ApiUrlOverride(null, debugBuild: true), Is.Null);
            });
        }

        private partial class StoreProbeGame : OsuGameBase
        {
            public override EndpointConfiguration CreateEndpoints() => new TypebeatEndpointConfiguration("https://typebeat.example");

            public OnlineStore CreateStore() => CreateOnlineStore();
        }
    }
}
