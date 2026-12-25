// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Placeholders;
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
        private bool nextHasMore;
        private int nextSetId;
        private readonly List<double> failedAt = new List<double>();
        private readonly List<double> answeredAt = new List<double>();
        private int searchesAnswered;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("mock the search", () =>
            {
                nextTotal = 1234;
                nextPageCount = 3;
                nextFails = false;
                nextHasMore = false;
                nextSetId = 1;
                failedAt.Clear();
                answeredAt.Clear();
                searchesAnswered = 0;

                dummyApi.SetState(APIState.Online);
                dummyApi.HandleRequest = request =>
                {
                    if (request is not SearchBeatmapSetsRequest search)
                        return false;

                    if (nextFails)
                    {
                        search.TriggerFailure(new InvalidOperationException(@"search failed"));
                        failedAt.Add(overlay.Time.Current);
                        searchesAnswered++;
                        return true;
                    }

                    search.TriggerSuccess(new SearchBeatmapSetsResponse
                    {
                        BeatmapSets = Enumerable.Range(0, nextPageCount).Select(_ =>
                        {
                            var set = CreateAPIBeatmapSet();
                            set.OnlineID = nextSetId++;
                            return set;
                        }).ToArray(),
                        Total = nextTotal,
                        Cursor = nextHasMore ? new Cursor() : null,
                    });
                    answeredAt.Add(overlay.Time.Current);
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

        /// <summary>
        /// A failed search left the previous search's cards under a loading layer that never went away.
        /// </summary>
        [Test]
        public void TestAFailedSearchCanBeAskedForAgain()
        {
            searchFor("stars>5", total: 1234, cards: 3);
            AddUntilStep("cards shown", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.EqualTo(3));

            AddStep("fail the next search", () => nextFails = true);
            searchFor("stars>6", total: null, cards: 0);
            AddUntilStep("not loading any more", () => !loading());
            AddUntilStep("the failure is shown, not the old cards", () => failure() != null && !overlay.ChildrenOfType<BeatmapCard>().Any());

            AddStep("ask again, still failing", () => failure()!.ChildrenOfType<OsuAnimatedButton>().Single().TriggerClick());
            AddUntilStep("failed again", () => failedAt.Count, () => Is.EqualTo(2));
            AddUntilStep("not loading any more", () => !loading());

            AddStep("answer again", () =>
            {
                nextFails = false;
                nextPageCount = 2;
            });
            AddStep("ask again", () => failure()!.ChildrenOfType<OsuAnimatedButton>().Single().TriggerClick());
            AddUntilStep("the search's cards shown", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.EqualTo(2));
            AddUntilStep("not loading, no failure", () => !loading() && failure() == null);
        }

        /// <summary>
        /// After one failed page the list ended there: no later scroll asked for it again.
        /// </summary>
        [Test]
        public void TestAFailedLaterPageIsAskedForAgain()
        {
            AddStep("more than one page", () => nextHasMore = true);
            searchFor("stars>5", total: 1234, cards: 30);
            AddUntilStep("cards shown", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.EqualTo(30));

            AddStep("fail the next page", () => nextFails = true);
            AddStep("scroll to the end", () => overlay.ChildrenOfType<OverlayScrollContainer>().Single().ScrollToEnd(false));
            AddUntilStep("the page failed", () => failedAt.Count, () => Is.EqualTo(1));

            AddStep("answer again", () => nextFails = false);
            AddUntilStep("the page is there", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.EqualTo(60));
            AddAssert("it was the second page", () => overlay.ChildrenOfType<BeatmapListingFilterControl>().Single().CurrentPage, () => Is.EqualTo(1));
            AddAssert("the server was left alone for a while", () => answeredAt.Last() - failedAt[0], () => Is.GreaterThan(4500));
            AddAssert("the count stayed", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(1234)));
        }

        /// <summary>
        /// A search that only succeeded at the second attempt goes on past its first page like any other.
        /// </summary>
        [Test]
        public void TestASearchAskedForAgainHasLaterPages()
        {
            AddStep("fail the search", () => nextFails = true);
            searchFor("stars>5", total: null, cards: 0);
            AddUntilStep("the failure is shown", () => failure() != null);

            AddStep("answer again, more than one page", () =>
            {
                nextFails = false;
                nextHasMore = true;
                nextTotal = 1234;
                nextPageCount = 30;
            });
            AddStep("ask again", () => failure()!.ChildrenOfType<OsuAnimatedButton>().Single().TriggerClick());
            AddUntilStep("the first page is there", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.EqualTo(30));

            AddStep("scroll to the end", () => overlay.ChildrenOfType<OverlayScrollContainer>().Single().ScrollToEnd(false));
            AddUntilStep("the second page is there", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.GreaterThan(30));
        }

        [Test]
        public void TestOpenedAgain()
        {
            var clock = new StopwatchClock(true);

            searchFor("stars>5", total: 1234, cards: 3);
            AddUntilStep("the listing is there", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.EqualTo(3));

            // The time since the listing was last open has to pass here.
            AddStep("show the listing on a clock of its own", () => Child = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Clock = new FramedClock(clock),
                Child = overlay = new BeatmapListingOverlay { State = { Value = Visibility.Visible } }
            });
            searchFor("stars>5", total: 1234, cards: 30);
            AddUntilStep("cards shown", () => overlay.ChildrenOfType<BeatmapCard>().Count(), () => Is.EqualTo(30));

            int answers = 0;
            AddStep("scroll down", () => scroll().ScrollTo(400, false));
            AddStep("close", () =>
            {
                answers = searchesAnswered;
                overlay.Hide();
            });
            AddUntilStep("closed", () => !overlay.IsPresent);
            AddStep("open again soon", () => overlay.Show());
            AddWaitStep("wait", 10);
            AddAssert("not searched again", () => searchesAnswered, () => Is.EqualTo(answers));
            AddAssert("at the same place", () => scroll().Current, () => Is.EqualTo(400).Within(1));

            AddStep("close", () => overlay.Hide());
            AddUntilStep("closed", () => !overlay.IsPresent);
            AddStep("minutes pass", () =>
            {
                nextTotal = 1235;
                clock.Seek(clock.CurrentTime + 4 * 60000);
            });
            AddStep("open again", () => overlay.Show());
            AddUntilStep("searched again", () => searchesAnswered, () => Is.EqualTo(answers + 1));
            AddUntilStep("with the same words", () => shownCount(), () => Is.EqualTo(BeatmapListingFilterControl.FormatResultCount(1235)));
            AddUntilStep("from the start", () => scroll().Current, () => Is.EqualTo(0).Within(1));

            OverlayScrollContainer scroll() => overlay.ChildrenOfType<OverlayScrollContainer>().Single();
        }

        private bool loading() => overlay.ChildrenOfType<LoadingLayer>().Any(l => l.State.Value == Visibility.Visible);

        private ClickablePlaceholder? failure() => overlay.ChildrenOfType<ClickablePlaceholder>().SingleOrDefault(p => p is not LoginPlaceholder);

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
