// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.BeatmapListing;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 474: the beatmap listing shows how many sets the whole search matches ("1,234 results") in the sort row,
    /// from the search response's <c>total</c>, and follows it as the query and filters change. A response without the
    /// field (a server from before it) hides the count instead of claiming "0 results".
    /// </summary>
    [TestFixture]
    public partial class TestSceneBeatmapListingResultCount : OsuTestScene
    {
        private Container overlayHost = null!;
        private BeatmapListingOverlay overlay = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        // What the mocked search answers with: the next response's total and how many cards come back with it.
        private int? nextTotal;
        private int nextPageCount;
        private bool nextFails;
        private int searchesAnswered;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("mock the search", () =>
            {
                nextTotal = 1234;
                nextPageCount = 3;
                nextFails = false;
                searchesAnswered = 0;

                dummyApi.SetState(APIState.Online);
                dummyApi.HandleRequest = request =>
                {
                    if (request is not SearchBeatmapSetsRequest search)
                        return false;

                    if (nextFails)
                    {
                        search.TriggerFailure(new InvalidOperationException(@"search failed"));
                        searchesAnswered++;
                        return true;
                    }

                    search.TriggerSuccess(new SearchBeatmapSetsResponse
                    {
                        BeatmapSets = Enumerable.Range(0, nextPageCount).Select(_ => CreateAPIBeatmapSet()).ToArray(),
                        Total = nextTotal,
                    });
                    searchesAnswered++;
                    return true;
                };
            });

            AddStep("show the listing", () => Child = overlayHost = new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                RelativeSizeAxes = Axes.Both,
                Child = overlay = new BeatmapListingOverlay { State = { Value = Visibility.Visible } }
            });
        }

        [Test]
        public void TestCountFollowsTheSearch()
        {
            searchFor("stars>5", total: 1234, cards: 3);
            AddUntilStep("shows 1,234 results", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(1234)));

            searchFor("stars>9", total: 1, cards: 1);
            AddUntilStep("one is singular", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(1)));

            searchFor("stars>99", total: 0, cards: 0);
            AddUntilStep("none is 0 results", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(0)));

            AddStep("switch the category filter", () =>
            {
                nextTotal = 42;
                nextPageCount = 2;
                overlay.ChildrenOfType<BeatmapListingSearchControl>().Single().Category.Value = SearchCategory.Ranked;
            });
            AddUntilStep("a filter change updates it", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(42)));
        }

        [Test]
        public void TestAServerWithoutATotalHidesTheCount()
        {
            searchFor("stars>5", total: 1234, cards: 3);
            AddUntilStep("count shown", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(1234)));

            searchFor("stars>6", total: null, cards: 3);
            AddUntilStep("count hidden", () => countAlpha(), () => Is.Zero);
        }

        [Test]
        public void TestAFailedSearchHidesTheCount()
        {
            searchFor("stars>5", total: 1234, cards: 3);
            AddUntilStep("count shown", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(1234)));

            // The dimmed old count would otherwise sit there as if it were the failed search's.
            AddStep("fail the next search", () => nextFails = true);
            searchFor("stars>6", total: null, cards: 0);
            AddUntilStep("count hidden", () => countAlpha(), () => Is.Zero);

            AddStep("answer again", () => nextFails = false);
            searchFor("stars>7", total: 12, cards: 3);
            AddUntilStep("count back", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(12)));
        }

        [Test]
        public void TestTheWireField()
        {
            // An older server's answer has no "total": it must read as unknown, never as 0.
            AddAssert("absent reads as unknown",
                () => JsonConvert.DeserializeObject<SearchBeatmapSetsResponse>(@"{""beatmapsets"": [], ""cursor"": null}")!.Total, () => Is.Null);
            AddAssert("present reads as sent",
                () => JsonConvert.DeserializeObject<SearchBeatmapSetsResponse>(@"{""beatmapsets"": [], ""cursor"": null, ""total"": 1234}")!.Total, () => Is.EqualTo(1234));
        }

        private void searchFor(string query, int? total, int cards)
        {
            int answeredBefore = 0;

            AddStep($"search \"{query}\" ({total?.ToString() ?? "no"} total)", () =>
            {
                nextTotal = total;
                nextPageCount = cards;
                answeredBefore = searchesAnswered;
                overlay.ShowWithSearch(query);
            });
            AddUntilStep("search answered", () => searchesAnswered, () => Is.GreaterThan(answeredBefore));
        }

        /// <summary>The fully shown result count in the sort row, or null while none is shown.</summary>
        private string? shownCount()
        {
            var count = resultCountSprite();
            return count.Alpha == 1 ? count.Text.ToString() : null;
        }

        /// <summary>The count's alpha: 1 shown, 0.5 dimmed while a search is in flight, 0 hidden.</summary>
        private float countAlpha() => resultCountSprite().Alpha;

        private OsuSpriteText resultCountSprite() => overlay.ChildrenOfType<BeatmapListingFilterControl>().Single()
                                                           .ChildrenOfType<OsuSpriteText>().Single(t => t.Name == BeatmapListingFilterControl.RESULT_COUNT_NAME);
    }
}
