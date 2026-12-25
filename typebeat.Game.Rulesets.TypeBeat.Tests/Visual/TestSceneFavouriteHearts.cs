// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Beatmaps.Drawables.Cards.Statistics;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.BeatmapSet;
using typebeat.Game.Tests.Visual;
using osuTK;
using CardHeart = typebeat.Game.Beatmaps.Drawables.Cards.Buttons.FavouriteButton;
using PageHeart = typebeat.Game.Overlays.BeatmapSet.Buttons.FavouriteButton;
using ResultsHeart = typebeat.Game.Screens.Ranking.FavouriteButton;
using SongSelectHeart = typebeat.Game.Screens.Select.BeatmapTitleWedge.FavouriteButton;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Every heart of a map shows the same, wherever it was given or taken back, and so does the number beside it.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneFavouriteHearts : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        private DummyAPIAccess dummy => (DummyAPIAccess)API;

        // As each of the screens has it: its own copy of what the server said when it asked.
        private APIBeatmapSet cardSet = null!;
        private Container cards = null!;
        private PageHeart page = null!;
        private BeatmapPicker pageCount = null!;
        private SongSelectHeart songSelect = null!;
        private ResultsHeart results = null!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("show the hearts", () =>
            {
                dummy.LocalUserState.FavouriteChanges.Clear();
                dummy.HandleRequest = request =>
                {
                    switch (request)
                    {
                        case PostBeatmapFavouriteRequest favourite:
                            favourite.TriggerSuccess();
                            return true;

                        case GetBeatmapSetRequest set:
                            set.TriggerSuccess(createSet());
                            return true;

                        default:
                            return false;
                    }
                };

                Child = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        cards = new Container { AutoSizeAxes = Axes.Both, Child = createCard(cardSet = createSet()) },
                        new Container { Size = new Vector2(50), Child = page = new PageHeart() },
                        pageCount = new BeatmapPicker(),
                        songSelect = new SongSelectHeart(),
                        results = new ResultsHeart(new BeatmapSetInfo { OnlineID = 7 }),
                    }
                };

                page.BeatmapSet.Value = createSet();
                pageCount.BeatmapSet = createSet();
                songSelect.SetBeatmapSet(createSet());
                showButtons();
            });
            everyHeartIs(false, 5);
        }

        [TearDownSteps]
        public void TearDownSteps() => AddStep("clean up", () =>
        {
            dummy.HandleRequest = null;
            dummy.LocalUserState.FavouriteChanges.Clear();
        });

        [Test]
        public void TestGivenOnTheMapsPageAndTakenBackInSongSelect()
        {
            AddStep("press the page's", () => page.TriggerClick());
            everyHeartIs(true, 6);
            AddStep("press song select's", () => songSelect.TriggerClick());
            everyHeartIs(false, 5);
        }

        [Test]
        public void TestGivenOnACardThatIsMadeAnew()
        {
            AddStep("press the card's", () => cards.ChildrenOfType<CardHeart>().Single().TriggerClick());
            everyHeartIs(true, 6);
            AddStep("another card size", () =>
            {
                cards.Child = createCard(cardSet);
                showButtons();
            });
            everyHeartIs(true, 6);
        }

        [Test]
        public void TestGivenOnTheResults()
        {
            AddStep("press the results'", () => results.TriggerClick());
            everyHeartIs(true, 6);
        }

        private void everyHeartIs(bool given, int count)
        {
            var icon = given ? FontAwesome.Solid.Heart : FontAwesome.Regular.Heart;

            AddUntilStep("the card's heart", () => shown(cards.ChildrenOfType<CardHeart>().Single()));
            AddUntilStep("the card's number", () => cards.ChildrenOfType<FavouritesStatistic>().Single().Current.Value.FavouriteCount, () => Is.EqualTo(count));
            AddUntilStep("the page's heart", () => shown(page));
            AddUntilStep("the page's number", () => pageCount.ChildrenOfType<SpriteText>().Any(t => t.Text.ToString() == count.ToString()));
            AddUntilStep("song select's number", () => songSelect.Text.ToString(), () => Is.EqualTo(count.ToString()));
            AddUntilStep("the results' heart", () => shown(results));

            bool shown(Drawable button) => button.ChildrenOfType<SpriteIcon>().Any(i => i.Icon.Equals(icon));
        }

        /// <summary>As hovering the card does.</summary>
        private void showButtons() => cards.Child.OnLoadComplete += card => card.ChildrenOfType<CollapsibleButtonContainer>().Single().ShowDetails.Value = true;

        private static BeatmapCard createCard(APIBeatmapSet set) => new BeatmapCardNormal(set) { Action = () => { } };

        private APIBeatmapSet createSet()
        {
            var set = CreateAPIBeatmapSet(Ruleset.Value);
            set.OnlineID = 7;
            set.PlayCount = 1;
            set.HasFavourited = false;
            set.FavouriteCount = 5;
            return set;
        }
    }
}
