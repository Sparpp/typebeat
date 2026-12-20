// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's hand of cards: which cards the hand holds at each level, and what clicks, keys and turning do.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHand : ScreenTestScene
    {
        private const int set_count = 4;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private readonly HashSet<Guid> ourSets = new HashSet<Guid>();

        [BackgroundDependencyLoader]
        private void load() => Add(beatmapStore);

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("add mapsets of two difficulties", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;

                    for (int i = 0; i < set_count; i++)
                    {
                        var set = new BeatmapSetInfo();

                        foreach (string name in new[] { "Normal", "Hard" })
                        {
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"hand {i}", Artist = "test" })
                            {
                                DifficultyName = name,
                                BeatmapSet = set,
                            });
                        }

                        r.Add(set);
                        ourSets.Add(set.ID);
                    }
                });
            });

            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards<HandCardMapset>().Count() == set_count && !carousel.IsShuffling);
        }

        [Test]
        public void TestOnlyMapsetCardsAtFirst()
        {
            AddAssert("not inside a mapset", () => carousel.EnteredBeatmapSet, () => Is.Null);
            AddAssert("no difficulty cards", () => liveCards<HandCardDifficulty>().Count(), () => Is.Zero);
            AddAssert("no deck", () => liveCards<HandCardDeck>().Count(), () => Is.Zero);
        }

        [Test]
        public void TestClickSelectsThenGoesInside()
        {
            Guid target = Guid.Empty;

            AddStep("click an unselected mapset", () =>
            {
                var card = nearestUnselectedMapset();
                target = setOf(card);
                click(card);
            });

            AddAssert("it is selected", () => carousel.CurrentBeatmap?.BeatmapSet?.ID, () => Is.EqualTo(target));
            AddWaitStep("give the hand time to react", 10);
            AddAssert("still at the mapset level", () => carousel.EnteredBeatmapSet == null && !carousel.IsShuffling);
            AddAssert("still only mapset cards", () => liveCards<HandCardDifficulty>().Count(), () => Is.Zero);

            AddUntilStep("its card settles in the middle", () => middleMapsetCard() is HandCardMapset card && setOf(card) == target);
            AddStep("click it again", () => click(middleMapsetCard()!));

            AddUntilStep("inside it once the shuffle ends", () => carousel.EnteredBeatmapSet?.BeatmapSet.ID == target && !carousel.IsShuffling);
            AddAssert("no mapset cards", () => liveCards<HandCardMapset>().Count(), () => Is.Zero);
            AddAssert("only its difficulties", () => liveCards<HandCardDifficulty>().Select(c => ((GroupedBeatmap)c.Item!.Model).Beatmap.BeatmapSet!.ID).Distinct(),
                () => Is.EquivalentTo(new[] { target }));
            AddAssert("both of them", () => liveCards<HandCardDifficulty>().Count(), () => Is.EqualTo(2));
            AddAssert("the deck is shown", () => liveCards<HandCardDeck>().Count(), () => Is.EqualTo(1));
            AddAssert("the selection stayed", () => carousel.CurrentBeatmap?.BeatmapSet?.ID, () => Is.EqualTo(target));
        }

        [Test]
        public void TestBackComesOut()
        {
            goInsideSelectedMapset();

            AddStep("press back", () => InputManager.Key(Key.Escape));
            AddUntilStep("back at the mapset level", () => carousel.EnteredBeatmapSet == null && !carousel.IsShuffling);
            AddAssert("mapset cards again", () => liveCards<HandCardMapset>().Count(), () => Is.EqualTo(set_count));
            AddAssert("no difficulty cards", () => liveCards<HandCardDifficulty>().Count(), () => Is.Zero);
            AddAssert("song select is still current", () => songSelect.IsCurrentScreen());
        }

        [Test]
        public void TestArcTurnsOverInsideAMapset()
        {
            AddUntilStep("mapsets: the cards either side lean in", () => leans().Any() && leans().All(l => l < 0));

            goInsideSelectedMapset();
            AddUntilStep("difficulties: the cards either side lean out", () => leans().Any() && leans().All(l => l > 0));

            AddStep("press back", () => InputManager.Key(Key.Escape));
            AddUntilStep("back at the mapset level", () => carousel.EnteredBeatmapSet == null && !carousel.IsShuffling);
            AddUntilStep("mapsets: the cards either side lean in", () => leans().Any() && leans().All(l => l < 0));

            // Positive for a card that leans away from the middle of the hand.
            float[] leans() => liveCards<HandCard>().Where(c => Math.Abs(c.X - handMiddle) > 20).Select(c => c.Rotation * Math.Sign(c.X - handMiddle)).ToArray();
        }

        [Test]
        public void TestEnterOnFreshlySelectedMapsetGoesInside()
        {
            Guid target = Guid.Empty;

            AddStep("click an unselected mapset", () =>
            {
                var card = nearestUnselectedMapset();
                target = setOf(card);
                click(card);
            });

            AddAssert("it is selected", () => carousel.CurrentBeatmap?.BeatmapSet?.ID, () => Is.EqualTo(target));
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("inside it once the shuffle ends", () => carousel.EnteredBeatmapSet?.BeatmapSet.ID == target && !carousel.IsShuffling);
            AddAssert("song select is still current", () => songSelect.IsCurrentScreen());
        }

        [Test]
        public void TestTurningKeepsSelection()
        {
            BeatmapInfo? selected = null;
            Guid middleBefore = Guid.Empty;

            AddUntilStep("selected card settles in the middle", () => middleMapsetCard()?.Selected.Value == true);
            AddStep("remember selection", () =>
            {
                selected = carousel.CurrentBeatmap;
                middleBefore = setOf(middleMapsetCard()!);
            });

            AddStep("move the mouse over the hand", () => InputManager.MoveMouseTo(middleMapsetCard()!.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH / 2, 60))));
            AddStep("turn the hand one notch", () =>
            {
                // Towards whichever side has a neighbour: the selection song select starts with may be the first or the last mapset,
                // and the hand does not turn past its ends.
                bool hasNeighbourToTheRight = liveCards<HandCardMapset>().Any(c => c.X > handMiddle + 2);
                InputManager.ScrollVerticalBy(hasNeighbourToTheRight ? -1 : 1);
            });
            AddUntilStep("another card comes to the middle", () => middleMapsetCard() is HandCardMapset card && setOf(card) != middleBefore);
            AddWaitStep("let it settle", 10);
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));
            AddAssert("the selected mapset still shows as selected", () => liveCards<HandCardMapset>().Count(c => c.Selected.Value), () => Is.EqualTo(1));
        }

        [Test]
        public void TestUpAndDownStepAlongTheHandWithoutSelecting()
        {
            BeatmapInfo? selected = null;
            bool toTheRight = false;

            AddUntilStep("selected card settles in the middle", () => middleMapsetCard()?.Selected.Value == true);
            AddStep("remember selection", () =>
            {
                selected = carousel.CurrentBeatmap;
                toTheRight = liveCards<HandCardMapset>().Any(c => c.X > handMiddle + 2);
            });
            AddStep("press towards a neighbour", () => InputManager.Key(toTheRight ? Key.Down : Key.Up));
            AddUntilStep("the neighbouring card is highlighted", () => liveCards<HandCardMapset>().Any(c => c.KeyboardSelected.Value && !c.Selected.Value));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));
        }

        [Test]
        public void TestLeftAndRightSelectTheNeighbouringMapset()
        {
            BeatmapInfo? selected = null;
            bool toTheRight = false;

            AddUntilStep("selected card settles in the middle", () => middleMapsetCard()?.Selected.Value == true);
            AddStep("remember selection", () =>
            {
                selected = carousel.CurrentBeatmap;
                toTheRight = liveCards<HandCardMapset>().Any(c => c.X > handMiddle + 2);
            });
            AddStep("press towards a neighbour", () => InputManager.Key(toTheRight ? Key.Right : Key.Left));
            AddUntilStep("another mapset is selected", () => carousel.CurrentBeatmap != null && !carousel.CurrentBeatmap.BeatmapSet!.Equals(selected!.BeatmapSet));
        }

        [Test]
        public void TestRandomCanBeRewound()
        {
            BeatmapInfo? before = null;

            AddStep("remember selection", () => before = carousel.CurrentBeatmap);
            AddAssert("random picks a mapset", () => carousel.NextRandom());
            AddUntilStep("the selection moved", () => carousel.CurrentBeatmap != null && !carousel.CurrentBeatmap.Equals(before));
            AddAssert("there is something to rewind to", () => carousel.PreviousRandom());
            AddUntilStep("back on the earlier selection", () => carousel.CurrentBeatmap?.Equals(before) == true);
        }

        private void goInsideSelectedMapset()
        {
            AddUntilStep("selected card settles in the middle", () => middleMapsetCard()?.Selected.Value == true);
            AddStep("click the selected mapset", () => click(middleMapsetCard()!));
            AddUntilStep("inside once the shuffle ends", () => carousel.EnteredBeatmapSet != null && !carousel.IsShuffling);
        }

        private IEnumerable<T> liveCards<T>() where T : HandCard
            => carousel.ChildrenOfType<T>().Where(c => c.Item != null);

        private float handMiddle => carousel.DrawWidth / 2;

        private HandCardMapset nearestUnselectedMapset()
            => liveCards<HandCardMapset>().Where(c => !c.Selected.Value).OrderBy(c => Math.Abs(c.X - handMiddle)).First();

        private HandCardMapset? middleMapsetCard()
            => liveCards<HandCardMapset>().SingleOrDefault(c => Math.Abs(c.X - handMiddle) < 2);

        private static Guid setOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.ID;

        /// <summary>
        /// Clicks near the top of a card, the part of it that is reliably on screen and clear of its neighbours.
        /// </summary>
        private void click(HandCard card)
        {
            InputManager.MoveMouseTo(card.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH / 2, 60)));
            InputManager.Click(MouseButton.Left);
        }
    }
}
