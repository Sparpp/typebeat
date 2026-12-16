// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Online;
using typebeat.Game.Online.Chat;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// What the game does with a link it is asked to open in the browser (chat, profiles, map descriptions:
    /// text other people wrote). It opens http, https and mailto, an address of its own without the warning
    /// and any other with it, and refuses the rest: another scheme, an address carrying a user name (what
    /// stands before the @ reads as the host), and a port that is not the one the game itself uses on that
    /// host. Which hosts are the game's own is <see cref="TrustedDomainsTest"/>'s subject.
    /// </summary>
    [TestFixture]
    public class ExternalLinkResolveTest
    {
        private static readonly EndpointConfiguration production = new TypebeatEndpointConfiguration();

        private static readonly EndpointConfiguration development = new EndpointConfiguration
        {
            APIUrl = "http://localhost:5089",
            WebsiteUrl = "http://localhost:5089",
        };

        [TestCase("/home", "https://typebeat.sh/home")]
        [TestCase("https://typebeat.sh/home", "https://typebeat.sh/home")]
        [TestCase("HTTPS://TYPEBEAT.SH/HOME", "https://typebeat.sh/HOME")]
        [TestCase("https://maps.typebeat.sh/previews/1.mp3", "https://maps.typebeat.sh/previews/1.mp3")]
        [TestCase("https://typebeat.mingda.sh/beatmapsets/1", "https://typebeat.mingda.sh/beatmapsets/1")]
        public void TheGamesOwnAddressesOpenWithoutAWarning(string link, string expected)
        {
            Assert.Multiple(() =>
            {
                Assert.That(ExternalLinkOpener.TryResolve(link, production, out string? url, out bool trusted), Is.True);
                Assert.That(url, Is.EqualTo(expected));
                Assert.That(trusted, Is.True);
            });
        }

        [TestCase("https://awebsite.test", "https://awebsite.test/")]
        [TestCase("https://typebeat.sh.evil.test", "https://typebeat.sh.evil.test/")] // a matching prefix is not the host
        [TestCase("//evil.test", "https://evil.test/")] // protocol-relative: not a path on the website
        [TestCase("mailto:user@fake.mail", "mailto:user@fake.mail")]
        public void AnyOtherAddressOpensBehindTheWarning(string link, string expected)
        {
            Assert.Multiple(() =>
            {
                Assert.That(ExternalLinkOpener.TryResolve(link, production, out string? url, out bool trusted), Is.True);
                Assert.That(url, Is.EqualTo(expected));
                Assert.That(trusted, Is.False);
            });
        }

        [TestCase("file:///home")]
        [TestCase("javascript:alert(1)")]
        [TestCase("typebeat://s/123")]
        [TestCase("https://user:pass@typebeat.sh/home")] // credentials, even on the game's own host
        [TestCase("https://typebeat.sh@evil.test/phish")] // the host is evil.test; typebeat.sh is the user name
        [TestCase("https://typebeat.sh:333/home")] // not the port the game talks to typebeat.sh on
        [TestCase("https://maps.typebeat.sh:333/x")]
        [TestCase("https://fake.test:333")]
        [TestCase("http://localhost:8181/admin")] // some other service on the player's own machine
        public void TheRestIsRefused(string link)
        {
            Assert.Multiple(() =>
            {
                Assert.That(ExternalLinkOpener.TryResolve(link, production, out string? url, out bool trusted), Is.False);
                Assert.That(url, Is.Null);
                Assert.That(trusted, Is.False);
            });
        }

        /// <summary>
        /// A development server is on a port of its own, which is then the expected one on that host.
        /// </summary>
        [Test]
        public void AnEndpointsOwnPortIsExpected()
        {
            Assert.Multiple(() =>
            {
                Assert.That(ExternalLinkOpener.TryResolve("/test", development, out string? relative, out bool relativeTrusted), Is.True);
                Assert.That(relative, Is.EqualTo("http://localhost:5089/test"));
                Assert.That(relativeTrusted, Is.True);

                Assert.That(ExternalLinkOpener.TryResolve("http://localhost:5089/test", development, out _, out bool sameTrusted), Is.True);
                Assert.That(sameTrusted, Is.True);

                Assert.That(ExternalLinkOpener.TryResolve("http://localhost:8181/test", development, out _, out _), Is.False, "another port on the same host");
                Assert.That(ExternalLinkOpener.TryResolve("http://localhost/test", development, out _, out _), Is.False, "the default port is not the server's");
            });
        }
    }
}
