// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Select.Filter;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's panels above the hand: the song info and the details on the left, the ranking in the middle.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectWings : ScreenTestScene
    {
        private const int set_count = 4;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private BeatmapTitleWedge songInfo => songSelect.ChildrenOfType<BeatmapTitleWedge>().Single();
        private BeatmapDetailsArea details => songSelect.ChildrenOfType<BeatmapDetailsArea>().Single();
        private BeatmapRankingArea ranking => songSelect.ChildrenOfType<BeatmapRankingArea>().Single();

        private BeatmapMetadataWedge metadata => details.ChildrenOfType<BeatmapMetadataWedge>().Single();
        private BeatmapMetadataWedge.DropdownButton dropdownButton => metadata.ChildrenOfType<BeatmapMetadataWedge.DropdownButton>().Single();

        private readonly HashSet<Guid> ourSets = new HashSet<Guid>();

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

                    for (int i = 0; i < set_count; i++)
                    {
                        var set = new BeatmapSetInfo();

                        set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"wings {i}", Artist = "test" })
                        {
                            DifficultyName = "Normal",
                            BeatmapSet = set,
                        });

                        r.Add(set);
                        ourSets.Add(set.ID);
                    }
                });
            });

            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveMapsetCards().Count() == set_count && !carousel.IsShuffling);
            AddUntilStep("panels came in", () => new Drawable[] { songInfo, details, ranking }.All(p => p.Alpha == 1 && p.X == 0));
        }

        [Test]
        public void TestSongInfoDetailsAndRankingShownTogether()
        {
            AddAssert("song select is current", () => songSelect.IsCurrentScreen());
            AddAssert("song info shown", () => songInfo.State.Value == Visibility.Visible && songInfo.IsPresent);
            AddAssert("details shown", () => details.State.Value == Visibility.Visible && details.IsPresent);
            AddAssert("ranking shown", () => ranking.State.Value == Visibility.Visible && ranking.IsPresent);
            AddAssert("details on the left, ranking in the middle", () => rectOf(details).Right < carousel.DrawWidth / 2 && rectOf(ranking).Contains(new Vector2(carousel.DrawWidth / 2, rectOf(ranking).Centre.Y)));
        }

        [Test]
        public void TestSongInfoAndDetailsAreOneBlock()
        {
            AddUntilStep("same right edge", () => Math.Abs(rectOf(songInfo).Right - rectOf(metadata).Right), () => Is.LessThan(0.5f));
            AddUntilStep("no gap between them", () => Math.Abs(rectOf(songInfo).Bottom - rectOf(dropdownButton).Top - 10), () => Is.LessThan(0.5f));
        }

        [Test]
        public void TestFilterDropdownsOnRowsOfTheirOwn()
        {
            RectangleF[] before = [];

            AddUntilStep("one under the other, as wide as each other", () =>
            {
                before = filterDropdowns().Select(rectOf).ToArray();
                return before.Length == 3 && before.All(r => Math.Abs(r.Right - rectOf(searchBox).Right) < 0.5f && Math.Abs(r.Width - before[0].Width) < 0.5f)
                                          && before[0].Bottom <= before[1].Top && before[1].Bottom <= before[2].Top;
            });
            AddAssert("collection, group, sort", () => filterDropdowns()[0].FindClosestParent<CollectionDropdown>() != null
                                                       && filterDropdowns()[2].FindClosestParent<ShearedDropdown<SortMode>>() != null);

            pickGroup("Artist");
            pickGroup("None");

            void pickGroup(string name)
            {
                AddStep("open the middle one", () =>
                {
                    InputManager.MoveMouseTo(filterDropdowns()[1].ScreenSpaceDrawQuad.Centre);
                    InputManager.Click(MouseButton.Left);
                });
                AddUntilStep("its menu is open", () => songSelect.ChildrenOfType<FilterControl>().Single().MenuOpen.Value);
                AddWaitStep("let it open", 10);
                AddAssert("no row moved", () => filterDropdowns().Select(d => rectOf(d).Top), () => Is.EqualTo(before.Select(r => r.Top)).Within(0.5f));
                AddStep($"pick {name}, over the row below", () =>
                {
                    InputManager.MoveMouseTo(filterRows()[2].ChildrenOfType<Menu.DrawableMenuItem>().Single(i => i.Item.Text.Value.ToString() == name));
                    InputManager.Click(MouseButton.Left);
                });
                AddUntilStep("it is picked", () => filterDropdowns()[1].ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == name));
                AddUntilStep("the menu is closed", () => songSelect.ChildrenOfType<FilterControl>().Single().MenuOpen.Value, () => Is.False);
            }
        }

        [Test]
        public void TestFilterRowsCollapseToTheirLabels()
        {
            for (int i = 0; i < 4; i++)
            {
                int row = i;
                RectangleF before = default;

                AddUntilStep($"row {row} is laid out", () => filterRows().Length == 4 && label(row).DrawWidth > 10 && filterRows()[row].DrawWidth > label(row).DrawWidth * 1.5f);
                AddStep("click its label", () =>
                {
                    before = rectOf(filterRows()[row]);
                    clickLabel(row);
                });
                AddUntilStep("only the label is left, at the right", () => Math.Abs(rectOf(filterRows()[row]).Left - rectOf(label(row)).Left) < 0.5f
                                                                            && Math.Abs(rectOf(label(row)).Right - before.Right) < 0.5f);
                AddAssert("no menu opened", () => songSelect.ChildrenOfType<FilterControl>().Single().MenuOpen.Value, () => Is.False);
                AddAssert("the other rows did not change", () => filterRows().Where((r, index) => index != row).All(r => r.Expanded.Value));
                AddStep("click the label again", () => clickLabel(row));
                AddUntilStep("all of it is back", () => Math.Abs(rectOf(filterRows()[row]).Left - before.Left) < 0.5f && Math.Abs(rectOf(filterRows()[row]).Right - before.Right) < 0.5f);
            }
        }

        [Test]
        public void TestCollapsingARowClosesItsMenu()
        {
            AddUntilStep("rows are laid out", () => filterRows().Length == 4 && label(1).DrawWidth > 10 && filterRows()[1].DrawWidth > label(1).DrawWidth * 1.5f);
            AddStep("open collection", () =>
            {
                InputManager.MoveMouseTo(filterDropdowns()[0].ScreenSpaceDrawQuad.Centre);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("open", () => songSelect.ChildrenOfType<FilterControl>().Single().MenuOpen.Value);
            AddStep("click its label", () => clickLabel(1));
            AddUntilStep("closed", () => songSelect.ChildrenOfType<FilterControl>().Single().MenuOpen.Value, () => Is.False);
            AddAssert("collapsed", () => filterRows()[1].Expanded.Value, () => Is.False);
        }

        private Drawable searchBox => songSelect.ChildrenOfType<ShearedSearchTextBox>().Single();

        private FilterControl.CollapsibleRow[] filterRows() => songSelect.ChildrenOfType<FilterControl.CollapsibleRow>().OrderBy(r => rectOf(r).Top).ToArray();

        private Drawable label(int row) => filterRows()[row].ChildrenOfType<FilterControl.CollapsibleRow.LabelButton>().Single();

        private void clickLabel(int row)
        {
            InputManager.MoveMouseTo(label(row));
            InputManager.Click(MouseButton.Left);
        }

        private Drawable[] filterDropdowns() => songSelect.ChildrenOfType<FilterControl>().Single().ChildrenOfType<DropdownHeader>().OrderBy(h => rectOf(h).Top).Cast<Drawable>().ToArray();

        [Test]
        public void TestPanelsStayAboveTheHand()
        {
            foreach (var (name, panel) in new (string, Func<Drawable>)[] { ("song info", () => songInfo), ("details", () => details), ("ranking", () => ranking) })
            {
                AddAssert($"{name} ends above the top of the hand at its inner edge", () =>
                {
                    var rect = rectOf(panel());
                    float middle = carousel.DrawWidth / 2;

                    // The hand reaches highest at the edge of the panel nearest the middle of the screen, or at the middle itself under a panel across it.
                    float innerEdgeDistance = rect.Right < middle ? middle - rect.Right : Math.Max(0, rect.Left - middle);

                    return rect.Bottom <= HandGeometry.ReachAt(innerEdgeDistance, 0, carousel.DrawSize);
                });
            }
        }

        [Test]
        public void TestWheelOverRankingDoesNotTurnTheHand()
        {
            Guid middleBefore = Guid.Empty;

            AddUntilStep("selected card settles in the middle", () => middleMapsetCard()?.Selected.Value == true);
            AddStep("move the mouse over the ranking panel", () => InputManager.MoveMouseTo(ranking.ScreenSpaceDrawQuad.Centre));
            AddWaitStep("let the hand settle", 5);
            AddStep("remember the middle card", () => middleBefore = setOf(middleMapsetCard()!));
            AddStep("turn the wheel", () => InputManager.ScrollVerticalBy(towardsANeighbour()));
            AddWaitStep("give the hand time to turn", 10);
            AddAssert("the same card is in the middle", () => middleMapsetCard() is HandCardMapset card && setOf(card) == middleBefore);
        }

        [Test]
        public void TestWheelOverEmptySpaceTurnsTheHand()
        {
            Guid middleBefore = Guid.Empty;

            AddUntilStep("selected card settles in the middle", () => middleMapsetCard()?.Selected.Value == true);
            AddStep("move the mouse over empty space", () =>
            {
                // Just under the search controls and the buttons at the right, above the band the hand takes input in.
                var cluster = songSelect.ChildrenOfType<FillFlowContainer>().Single(f => f.Name == "Right cluster");
                var clusterBottom = carousel.ToLocalSpace((cluster.ScreenSpaceDrawQuad.BottomLeft + cluster.ScreenSpaceDrawQuad.BottomRight) / 2);

                InputManager.MoveMouseTo(carousel.ToScreenSpace(clusterBottom + new Vector2(0, 12)));
            });
            AddStep("remember the middle card", () => middleBefore = setOf(middleMapsetCard()!));
            AddStep("turn the wheel", () => InputManager.ScrollVerticalBy(towardsANeighbour()));
            AddUntilStep("another card comes to the middle", () => middleMapsetCard() is HandCardMapset card && setOf(card) != middleBefore);
        }

        [Test]
        public void TestDetailsDropdownOpensAndClosesWithTheMouse()
        {
            float closed = 0;

            AddStep("remember the closed height", () => closed = metadata.DrawHeight);
            AddStep("move the mouse onto the arrow", () => InputManager.MoveMouseTo(dropdownButton.ChildrenOfType<SpriteIcon>().Single()));
            AddStep("click", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("dropped down", () => metadata.DrawHeight > closed + 20);
            AddStep("move the mouse along the strip", () => InputManager.MoveMouseTo(dropdownButton.ChildrenOfType<SpriteIcon>().Single(), new Vector2(200, 0)));
            AddStep("click", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("closed again", () => metadata.DrawHeight == closed);
        }

        /// <summary>
        /// A wheel turn towards whichever side has a neighbour: the selection may be the first or the last mapset, and the hand
        /// does not turn past its ends.
        /// </summary>
        private float towardsANeighbour() => liveMapsetCards().Any(c => c.X > carousel.DrawWidth / 2 + 2) ? -1 : 1;

        /// <summary>
        /// Where <paramref name="drawable"/> lies in the hand's space.
        /// </summary>
        private RectangleF rectOf(Drawable drawable)
        {
            var quad = drawable.ScreenSpaceDrawQuad;
            var topLeft = carousel.ToLocalSpace(quad.TopLeft);
            var bottomRight = carousel.ToLocalSpace(quad.BottomRight);

            return new RectangleF(topLeft, bottomRight - topLeft);
        }

        private IEnumerable<HandCardMapset> liveMapsetCards() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null);

        private HandCardMapset? middleMapsetCard()
            => liveMapsetCards().SingleOrDefault(c => Math.Abs(c.X - carousel.DrawWidth / 2) < 2);

        private static Guid setOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.ID;
    }
}
