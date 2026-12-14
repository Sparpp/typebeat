// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// "View in browser" opens the set page on the difficulty, in the form the website reads (GitHub issue 57).
    /// </summary>
    [TestFixture]
    public class BeatmapOnlineUrlTest
    {
        [Test]
        public void TestBeatmapLinkNamesTheDifficultyInTheQuery()
        {
            var api = new DummyAPIAccess();
            var beatmap = new BeatmapInfo { OnlineID = 456, BeatmapSet = new BeatmapSetInfo { OnlineID = 123 } };

            Assert.That(beatmap.GetOnlineURL(api), Is.EqualTo($"{api.Endpoints.WebsiteUrl}/beatmapsets/123?diff=456"));
            Assert.That(beatmap.GetOnlineURL(api, new TypeBeatRuleset().RulesetInfo), Is.EqualTo($"{api.Endpoints.WebsiteUrl}/beatmapsets/123?diff=456"));
        }

        [Test]
        public void TestNoLinkWithoutOnlineIds()
        {
            Assert.That(new BeatmapInfo { BeatmapSet = new BeatmapSetInfo { OnlineID = 123 } }.GetOnlineURL(new DummyAPIAccess()), Is.Null);
        }
    }
}
