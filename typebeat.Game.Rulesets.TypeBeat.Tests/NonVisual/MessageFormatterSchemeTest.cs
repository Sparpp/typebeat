// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Pins the typebeat:// scheme rename: OS-registered protocol links (Program.cs → IPC → HandleLink)
    /// and website links must parse into the intended <see cref="LinkAction"/>s.
    /// </summary>
    [TestFixture]
    public class MessageFormatterSchemeTest
    {
        [SetUp]
        public void SetUp() => MessageFormatter.WebsiteRootUrl = "https://typebeat.sh";

        [TestCase("typebeat://b/252238", LinkAction.OpenBeatmap, "252238")]
        [TestCase("typebeat://s/2626", LinkAction.OpenBeatmapSet, "2626")]
        [TestCase("typebeat://dl/2626", LinkAction.OpenBeatmapSet, "2626")]
        [TestCase("typebeat://chan/#lobby", LinkAction.OpenChannel, "#lobby")]
        public void TypebeatSchemeLinkParses(string url, LinkAction expectedAction, string expectedArgument)
        {
            var details = MessageFormatter.GetLinkDetails(url);

            Assert.That(details.Action, Is.EqualTo(expectedAction));
            Assert.That(details.Argument, Is.EqualTo(expectedArgument));
        }

        [Test]
        public void TypebeatSchemeUserIdLinkParses()
        {
            var details = MessageFormatter.GetLinkDetails("typebeat://u/42");

            Assert.That(details.Action, Is.EqualTo(LinkAction.OpenUserProfile));
            Assert.That(details.Argument, Is.InstanceOf<APIUser>());
            Assert.That(((APIUser)details.Argument).Id, Is.EqualTo(42));
        }

        [Test]
        public void TypebeatSchemeUsernameLinkParses()
        {
            var details = MessageFormatter.GetLinkDetails("typebeat://u/mingda");

            Assert.That(details.Action, Is.EqualTo(LinkAction.OpenUserProfile));
            Assert.That(details.Argument, Is.InstanceOf<APIUser>());
            Assert.That(((APIUser)details.Argument).Username, Is.EqualTo("mingda"));
        }

        [TestCase("https://typebeat.sh/beatmapsets/2626", LinkAction.OpenBeatmapSet, "2626")]
        [TestCase("https://typebeat.mingda.sh/beatmapsets/2626", LinkAction.OpenBeatmapSet, "2626")] // pre-move host, from old pasted links
        [TestCase("https://typebeat.sh/beatmaps/252238", LinkAction.OpenBeatmap, "252238")]
        [TestCase("https://typebeat.sh/beatmapsets/2626?diff=252238", LinkAction.OpenBeatmap, "252238")] // what "Copy link" gives for a difficulty
        [TestCase("https://typebeat.sh/beatmapsets/2626?diff=252238&board=ranked", LinkAction.OpenBeatmap, "252238")]
        [TestCase("https://typebeat.sh/beatmapsets/2626?board=unranked&diff=252238#comments", LinkAction.OpenBeatmap, "252238")]
        [TestCase("https://typebeat.sh/beatmapsets/2626?diff=hard", LinkAction.OpenBeatmapSet, "2626")]
        [TestCase("https://typebeat.sh/beatmapsets/2626?comment=slow#comments", LinkAction.OpenBeatmapSet, "2626")]
        [TestCase("https://typebeat.sh/beatmapsets/2626#osu/252238", LinkAction.OpenBeatmap, "252238")] // the address copied links had before
        [TestCase("https://typebeat.sh/beatmapsets?q=love", LinkAction.External, "https://typebeat.sh/beatmapsets?q=love")]
        [TestCase("https://typebeat.sh/wiki/Welcome", LinkAction.OpenWiki, "Welcome")]
        public void WebsiteLinkParses(string url, LinkAction expectedAction, string expectedArgument)
        {
            var details = MessageFormatter.GetLinkDetails(url);

            Assert.That(details.Action, Is.EqualTo(expectedAction));
            Assert.That(details.Argument, Is.EqualTo(expectedArgument));
        }

        /// <summary>osu! links [[page]] to its wiki. There is no wiki here, and the brackets were lost with it.</summary>
        [Test]
        public void DoubleBracketsInChatStayAsTyped()
        {
            var result = MessageFormatter.FormatText("sing [[chorus]] now");

            Assert.That(result.Text, Is.EqualTo("sing [[chorus]] now"));
            Assert.That(result.Links, Is.Empty);
        }

        [Test]
        public void ACopiedDifficultyLinkInChatOpensInGame()
        {
            var link = MessageFormatter.FormatText("try https://typebeat.sh/beatmapsets/2626?diff=252238 next").Links.Single();

            Assert.That(link.Action, Is.EqualTo(LinkAction.OpenBeatmap));
            Assert.That(link.Argument, Is.EqualTo("252238"));
        }

        [TestCase("https://typebeat.sh/users/42")]
        [TestCase("https://typebeat.sh/users/42?tab=maps")]
        [TestCase("https://typebeat.sh/users/42#maps")]
        public void WebsiteUserLinkParses(string url)
        {
            var details = MessageFormatter.GetLinkDetails(url);

            Assert.That(details.Action, Is.EqualTo(LinkAction.OpenUserProfile));
            Assert.That(details.Argument, Is.InstanceOf<APIUser>());
            Assert.That(((APIUser)details.Argument).Id, Is.EqualTo(42));
        }

        // A comment's "[text]()" is a link with nothing in it; indexing its parts threw on every click.
        [TestCase("")]
        [TestCase("/")]
        [TestCase("///")]
        public void AnEmptyLinkIsExternalAndDoesNotThrow(string url)
        {
            var details = MessageFormatter.GetLinkDetails(url);

            Assert.That(details.Action, Is.EqualTo(LinkAction.External));
            Assert.That(details.Argument, Is.EqualTo(url));
        }
    }
}
