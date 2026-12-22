// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A replay file names its player, and importing one while signed in looks that name up; a wiki link
    /// in someone's comment names a page. Both went into the request's path as written, so a name or
    /// page of dot segments chose the path the signed-in client asked the server for.
    /// </summary>
    [TestFixture]
    public class RequestPathEscapingTest
    {
        [TestCase("../../../admin/thing?confirm=1#")]
        [TestCase("a/../../../../admin/thing")]
        [TestCase("name?key=id&x=")]
        public void AUsernameStaysOneSegmentOfThePath(string username)
        {
            var uri = new Uri(urlFor(username));

            Assert.That(uri.AbsolutePath, Does.StartWith("/api/v2/users/"));
            Assert.That(uri.Query, Is.EqualTo("?key=username"));
            Assert.That(uri.Fragment, Is.Empty);
        }

        [Test]
        public void AnOrdinaryUsernameIsAskedForByName()
            => Assert.That(urlFor("Some [User]_1"), Is.EqualTo("http://localhost/api/v2/users/Some%20%5BUser%5D_1/?key=username"));

        [TestCase("../../../admin/thing?confirm=1#")]
        [TestCase("Main_page/../../../../admin/thing")]
        [TestCase("./.././../admin")]
        public void AWikiPathStaysUnderTheWiki(string path)
        {
            var uri = new Uri(urlFor(new ExposedWikiRequest(path)));

            Assert.That(uri.AbsolutePath, Does.StartWith("/api/v2/wiki/en/"));
            Assert.That(uri.Query, Is.Empty);
            Assert.That(uri.Fragment, Is.Empty);
        }

        [Test]
        public void AnOrdinaryWikiPathKeepsItsSegments()
            => Assert.That(urlFor(new ExposedWikiRequest("Main_page/Getting started")), Is.EqualTo("http://localhost/api/v2/wiki/en/Main_page/Getting%20started"));

        private static string urlFor(string username) => urlFor(new ExposedUserRequest(username));

        private static string urlFor(IExposedRequest request)
        {
            ((APIRequest)request).AttachAPI(new DummyAPIAccess());
            return request.Url;
        }

        private interface IExposedRequest
        {
            string Url { get; }
        }

        private class ExposedUserRequest(string username) : GetUserRequest(username), IExposedRequest
        {
            public string Url => Uri;
        }

        private class ExposedWikiRequest(string path) : GetWikiRequest(path), IExposedRequest
        {
            public string Url => Uri;
        }
    }
}
