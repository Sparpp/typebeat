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
using typebeat.Game.Localisation;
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

        private StartRecordingSongSelect songSelect = null!;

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

            AddStep("load song select", () => LoadScreen(songSelect = new StartRecordingSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards<HandCardMapset>().Count() == set_count - 1);
            AddUntilStep("its difficulties are spread out", () => spreadDifficulties().Length, () => Is.EqualTo(2));
            waitForHand();
        }

        [Test]
        public void TestSelectingAMapsetSpreadsItOutAndGathersTheOneBefore()
        {
            Guid before = Guid.Empty;
            Guid target = Guid.Empty;

            AddAssert("the selected mapset's difficulties are in the hand", () => spreadDifficulties().Select(setOf).Distinct(), () => Is.EqualTo(new[] { selectedSet }));
            AddAssert("so is every other mapset", () => liveCards<HandCardMapset>().Select(setOf), () => Is.EquivalentTo(ourSets.Except(new[] { selectedSet })));

            AddStep("click another mapset", () =>
            {
                before = selectedSet;

                var card = nearestMapset();
                target = setOf(card);
                click(card);
            });

            AddAssert("it is selected", () => selectedSet, () => Is.EqualTo(target));
            AddUntilStep("only its difficulties are in the hand", () => spreadDifficulties().Length == 2 && spreadDifficulties().All(c => setOf(c) == target));
            AddUntilStep("every other mapset is, the one before with them", () => liveCards<HandCardMapset>().Select(setOf), () => Is.EquivalentTo(ourSets.Except(new[] { target })));
            AddAssert("that was not the one selected now", () => before, () => Is.Not.EqualTo(target));
            AddAssert("nothing was started", () => songSelect.Started, () => Is.Null);

            waitForHand();
            AddAssert("no card is left over", () => carousel.ChildrenOfType<HandCard>().Where(c => c.IsPresent && c.Item == null && c.Parent != null && c.IsInUse), () => Is.Empty);
        }

        [Test]
        public void TestDifficultiesLieCloserTogetherThanMapsets()
        {
            AddStep("select the first difficulty", () => carousel.CurrentBeatmap = beatmapOf(spreadDifficulties()[0]));
            waitForHand();

            AddAssert("the selected one is clear of the next", () => distanceToNext(spreadDifficulties()[0]), () => Is.EqualTo(HandGeometry.CARD_WIDTH).Within(1));

            AddStep("select the last difficulty", () => carousel.CurrentBeatmap = beatmapOf(spreadDifficulties()[^1]));
            waitForHand();

            AddAssert("others are close together", () => distanceToNext(spreadDifficulties()[0]), () => Is.EqualTo(HandGeometry.DIFFICULTY_STEP).Within(1));
            AddAssert("which is closer than mapsets are", () => HandGeometry.DIFFICULTY_STEP, () => Is.LessThan(HandGeometry.SlotLength * 0.75f));

            AddAssert("mapsets keep their distance, to each other and to the difficulties", () =>
            {
                var cards = handInOrder();
                return Enumerable.Range(0, cards.Length - 1)
                                 .Where(i => cards[i] is HandCardMapset || cards[i + 1] is HandCardMapset)
                                 .All(i => Math.Abs(distanceToNext(cards[i]) - HandGeometry.SlotLength) < 1);
            });
        }

        /// <summary>
        /// The hand stays where it is when another of the difficulties is selected, so that one is still under the mouse.
        /// </summary>
        [TestCase(0, 1)]
        [TestCase(1, 0)]
        public void TestClickingADifficultySelectsItAndAgainStartsIt(int from, int to)
        {
            BeatmapInfo target = null!;
            // The tilt follows the place on the arc, however far the card is lifted.
            float tiltBefore = 0;

            AddStep($"select difficulty {from}", () => carousel.CurrentBeatmap = beatmapOf(spreadDifficulties()[from]));
            waitForHand();

            AddStep($"click the edge of difficulty {to}", () =>
            {
                tiltBefore = spreadDifficulties()[0].Rotation;
                target = beatmapOf(spreadDifficulties()[to]);
                clickAt(spreadDifficulties()[to], 30);
            });
            AddAssert("it is selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(target));
            AddAssert("it is not started", () => songSelect.Started, () => Is.Null);

            waitForHand();
            AddAssert("the hand did not turn", () => spreadDifficulties()[0].Rotation, () => Is.EqualTo(tiltBefore).Within(0.01f));
            AddAssert("the mouse is still on it", () => spreadDifficulties()[to].IsHovered);

            AddStep("click again", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("it is started", () => songSelect.Started, () => Is.EqualTo(target));
        }

        [Test]
        public void TestEnterStartsTheSelectedDifficulty()
        {
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("the selected difficulty is started", () => songSelect.Started != null && songSelect.Started.Equals(carousel.CurrentBeatmap));
        }

        [Test]
        public void TestBackLeavesSongSelect()
        {
            AddStep("press back", () => InputManager.Key(Key.Escape));
            AddUntilStep("song select is left", () => songSelect.IsCurrentScreen(), () => Is.False);
        }

        [Test]
        public void TestRightClickMenuOfADifficultyHasItsMapsetToo()
        {
            AddAssert("everything that can be done with the difficulty", () =>
            {
                var card = spreadDifficulties()[0];
                return songSelect.GetForwardActions(beatmapOf(card)).Select(i => i.Text.Value.ToString()).Except(card.ContextMenuItems.Select(i => i.Text.Value.ToString()));
            }, () => Is.Empty);
            AddAssert("and deleting the mapset", () => spreadDifficulties()[0].ContextMenuItems.Last().Text.Value.ToString(), () => Is.EqualTo(CommonStrings.DeleteWithConfirmation.ToString()));
        }

        [Test]
        public void TestTurningKeepsSelection()
        {
            BeatmapInfo? selected = null;

            AddStep("remember selection", () => selected = carousel.CurrentBeatmap);

            AddStep("move the mouse over the hand", () => InputManager.MoveMouseTo(spreadDifficulties()[0].ToScreenSpace(new Vector2(30, 60))));

            // Towards whichever side has more: the selection song select starts with may be the first or the last mapset, and the hand does not
            // turn past its ends.
            AddRepeatStep("turn the hand a notch", () => InputManager.ScrollVerticalBy(liveCards<HandCardMapset>().Count(c => c.X > handMiddle) * 2 >= set_count - 1 ? -1 : 1), 2);

            AddUntilStep("a mapset comes to rest in the middle", () => liveCards<HandCardMapset>().Any(c => Math.Abs(c.X - handMiddle) < 2));
            waitForHand();
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));
            AddAssert("its difficulties are still spread out", () => spreadDifficulties().Length, () => Is.EqualTo(2));
        }

        [Test]
        public void TestUpAndDownGoThroughTheDifficultiesAndOnToTheMapsets()
        {
            AddStep("select the first difficulty of a mapset that has another right of it", () =>
            {
                var order = carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmap>().ToArray();
                carousel.CurrentBeatmap = order[0].Beatmap;
            });
            AddUntilStep("it is spread out", () => spreadDifficulties().Length == 2 && beatmapOf(spreadDifficulties()[0]).Equals(carousel.CurrentBeatmap));

            AddStep("press down", () => InputManager.Key(Key.Down));
            AddUntilStep("the next difficulty is selected", () => spreadDifficulties()[1].Selected.Value && beatmapOf(spreadDifficulties()[1]).Equals(carousel.CurrentBeatmap));

            AddStep("press down", () => InputManager.Key(Key.Down));
            AddUntilStep("the mapset after it is highlighted", () => handInOrder()[2] is HandCardMapset { KeyboardSelected.Value: true });
            AddAssert("the selection did not change", () => spreadDifficulties()[1].Selected.Value);

            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("that one is spread out", () => spreadDifficulties().Length == 2 && handInOrder()[0] is HandCardMapset && handInOrder()[1] is HandCardDifficulty);
            AddAssert("nothing was started", () => songSelect.Started, () => Is.Null);
        }

        [Test]
        public void TestLeftAndRightSelectTheNeighbouringMapset()
        {
            Guid[] order = Array.Empty<Guid>();
            Guid before = Guid.Empty;

            AddStep("remember the order", () =>
            {
                order = carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmapSet>().Select(s => s.BeatmapSet.ID).ToArray();
                before = selectedSet;
            });
            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the mapset after it is selected", () => selectedSet, () => Is.EqualTo(order[(Array.IndexOf(order, before) + 1) % order.Length]));
            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("the one from before is again", () => selectedSet, () => Is.EqualTo(before));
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

        private IEnumerable<T> liveCards<T>() where T : HandCard
            => carousel.ChildrenOfType<T>().Where(c => c.Item != null);

        private HandCard[] handInOrder() => liveCards<HandCard>().OrderBy(c => c.Item!.CarouselYPosition).ToArray();

        private HandCardDifficulty[] spreadDifficulties() => handInOrder().OfType<HandCardDifficulty>().ToArray();

        private float handMiddle => carousel.DrawWidth / 2;

        private Guid selectedSet => carousel.CurrentBeatmap!.BeatmapSet!.ID;

        private HandCardMapset nearestMapset() => liveCards<HandCardMapset>().OrderBy(c => Math.Abs(c.X - handMiddle)).First();

        private static Guid setOf(HandCard card) => card.Item!.Model is GroupedBeatmapSet set ? set.BeatmapSet.ID : beatmapOf(card).BeatmapSet!.ID;

        private static BeatmapInfo beatmapOf(HandCard card) => ((GroupedBeatmap)card.Item!.Model).Beatmap;

        /// <summary>
        /// How far along the arc the next card to the right is, from the middle of one to the middle of the other.
        /// </summary>
        private float distanceToNext(HandCard card)
        {
            var cards = handInOrder();
            float turn = cards[Array.IndexOf(cards, card) + 1].Rotation - card.Rotation;

            return Math.Abs(turn) / HandGeometry.TILT * MathF.PI / 180 * HandGeometry.RADIUS;
        }

        private void waitForHand()
        {
            Dictionary<HandCard, float> last = new Dictionary<HandCard, float>();

            AddUntilStep("the hand is still", () =>
            {
                var now = carousel.ChildrenOfType<HandCard>().Where(c => c.IsPresent && c.IsInUse).ToDictionary(c => c, c => c.X);
                bool still = now.Count == last.Count && now.All(n => last.TryGetValue(n.Key, out float x) && Math.Abs(x - n.Value) < 0.01f);

                last = now;
                return still;
            });
        }

        /// <summary>
        /// Clicks near the top of a card, the part of it that is reliably on screen.
        /// </summary>
        private void click(HandCard card) => clickAt(card, HandGeometry.CARD_WIDTH / 2);

        private void clickAt(HandCard card, float fromLeft)
        {
            InputManager.MoveMouseTo(card.ToScreenSpace(new Vector2(fromLeft, 60)));
            InputManager.Click(MouseButton.Left);
        }

        /// <summary>
        /// Song select that records the map it was asked to start instead of loading gameplay.
        /// </summary>
        private partial class StartRecordingSongSelect : SoloSongSelect
        {
            public BeatmapInfo? Started { get; private set; }

            protected override void OnStart() => Started = Beatmap.Value.BeatmapInfo;
        }
    }
}
