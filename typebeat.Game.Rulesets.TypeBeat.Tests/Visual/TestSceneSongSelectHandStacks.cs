// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Mapsets of several difficulties in song select's hand: each is a stack of as many cards, and the stacks make room for
    /// their edges to be seen.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHandStacks : ScreenTestScene
    {
        private static readonly int[] difficulties = { 1, 2, 3, 1, 12, 2, 1 };

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private readonly Dictionary<Guid, int> ourSets = new Dictionary<Guid, int>();

        [BackgroundDependencyLoader]
        private void load() => Add(beatmapStore);

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("add mapsets", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;

                    foreach (int count in difficulties)
                    {
                        var set = new BeatmapSetInfo();

                        for (int i = 0; i < count; i++)
                        {
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"stack {ourSets.Count}", Artist = "test" })
                            {
                                DifficultyName = $"{i}",
                                BeatmapSet = set,
                            });
                        }

                        r.Add(set);
                        ourSets.Add(set.ID, count);
                    }
                });
            });

            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && cards().Length > 2 && !carousel.IsShuffling);
            AddStep("select the mapset of twelve", () => select(12));
            AddUntilStep("its card settles in the middle", () => middleCard() is HandCardMapset card && card.Selected.Value && countOf(card) == 12);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestStacksShowTheirEdges(bool raised)
        {
            if (raised)
            {
                AddStep("move the mouse to the hand", () => InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(20, carousel.DrawHeight - 5))));
                AddUntilStep("the hand is raised", () => carousel.Raise == 1);
            }
            else
                AddStep("move the mouse away", () => InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2, 5))));

            AddUntilStep("the hand is still", () => cards().All(c => !c.IsHovered) && carousel.Raise == (raised ? 1 : 0));
            AddWaitStep("let it settle", 10);

            AddAssert("as many cards in each stack as difficulties", () => cards().Select(c => c.StackSize), () => Is.EqualTo(cards().Select(countOf)));
            AddAssert("no stack is covered, and other cards overlap as usual", () =>
            {
                var row = cards();
                var wrong = new List<string>();

                for (int i = 0; i < row.Length - 1; i++)
                {
                    // Along the arc, from the middle of one card's top edge to the next one's.
                    double step = HandGeometry.RADIUS * (row[i + 1].Rotation - row[i].Rotation) / HandGeometry.TILT * Math.PI / 180 * (raised ? 1 : -1);
                    double expected = row[i].StackSize > 1 ? HandGeometry.CARD_WIDTH + HandGeometry.StackWidth(row[i].StackSize) : HandGeometry.SlotLength;

                    if (Math.Abs(step - expected) > 1)
                        wrong.Add($"{row[i].StackSize} cards: {step:0.0} instead of {expected:0.0}");
                }

                return string.Join(", ", wrong);
            }, () => Is.Empty);
        }

        [Test]
        public void TestEdgesArePartOfTheCard()
        {
            AddStep("move the mouse to the last edge", () => InputManager.MoveMouseTo(middleCard()!.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH + HandGeometry.StackWidth(12) - 3, 60))));
            AddUntilStep("the card is hovered", () => middleCard()?.IsHovered == true);
        }

        [Test]
        public void TestOneNotchIsOneCardPastAStack()
        {
            Guid[] order = Array.Empty<Guid>();
            int from = 0;

            AddStep("remember the order", () =>
            {
                order = cards().Select(setOf).ToArray();
                from = Array.IndexOf(order, setOf(middleCard()!));
            });
            AddStep("move the mouse to the hand", () => InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(20, carousel.DrawHeight - 5))));

            AddStep("one notch towards the longer side", () => InputManager.ScrollVerticalBy(from < order.Length - 1 ? -1 : 1));
            AddUntilStep("the next card is in the middle", () => middleCard() is HandCardMapset card && setOf(card) == order[from < order.Length - 1 ? from + 1 : from - 1]);
            AddWaitStep("let it settle", 10);
            AddAssert("and stays there", () => middleCard() is HandCardMapset card && setOf(card) == order[from < order.Length - 1 ? from + 1 : from - 1]);
        }

        private void select(int count)
        {
            var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets.First(s => s.Value == count).Key)!.Beatmaps.First().Detach());
            Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
        }

        /// <summary>
        /// The cards in the hand, from left to right.
        /// </summary>
        private HandCardMapset[] cards() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null).OrderBy(c => c.X).ToArray();

        private HandCardMapset? middleCard() => cards().SingleOrDefault(c => Math.Abs(c.X - carousel.DrawWidth / 2) < 2);

        private static Guid setOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.ID;

        private int countOf(HandCardMapset card) => ourSets[setOf(card)];
    }
}
