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
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Models;
using typebeat.Game.Scoring;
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
        /// <summary>
        /// Whether the cards stand in a ring rather than a row.
        /// </summary>
        protected virtual bool Ring => false;

        private const int set_count = 10;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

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

            AddStep("no star filter left from an earlier test", () =>
            {
                config.GetBindable<double>(OsuSetting.DisplayStarsMinimum).SetDefault();
                config.GetBindable<double>(OsuSetting.DisplayStarsMaximum).SetDefault();
                config.GetBindable<bool>(OsuSetting.SongSelectMetadataExpanded).SetDefault();
            });
            AddStep("cards in a ring or a row", () => config.SetValue(OsuSetting.SongSelectRing, Ring));
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveMapsetCards().Count() == set_count);
            AddUntilStep("panels came in", () => new Drawable[] { songInfo, details, ranking }.All(p => p.Alpha == 1 && p.X == 0));
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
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
            AddUntilStep("no gap between them", () => Math.Abs(rectOf(songInfo).Bottom - rectOf(dropdownButton).Top - 10 / carousel.HandScale), () => Is.LessThan(0.5f));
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

        [Test]
        public void TestHoldingEmptySpaceShowsTheBackground()
        {
            holdAt("under the left panels", () => new Vector2(rectOf(songInfo).Centre.X, rectOf(metadata).Bottom + 40), true);
            holdAt("left of the sort row", () => new Vector2(rectOf(searchBox).Left + 40, rectOf(filterRows()[3]).Centre.Y), true);

            holdAt("under the rows", () => rectOf(filterRows()[3]).Centre + new Vector2(0, 80), true);

            AddStep("collapse every row", () =>
            {
                foreach (var row in filterRows())
                    row.Expanded.Value = false;
            });
            AddUntilStep("collapsed", () => filterRows().All(r => r.DrawWidth < 150));
            holdAt("left of the collapsed rows", () => new Vector2(rectOf(searchBox).Left + 40, rectOf(filterRows()[1]).Centre.Y), true);

            AddStep("hide the leaderboard", () => ranking.ChildrenOfType<BeatmapRankingArea.VisibilityButton>().Single().TriggerClick());
            AddUntilStep("hidden", () => ranking.ChildrenOfType<BeatmapLeaderboardWedge>().Single().IsPresent, () => Is.False);
            holdAt("where the leaderboard was", () => rectOf(ranking).Centre, true);
        }

        [Test]
        public void TestHoldingUnderAShortLeaderboardShowsTheBackground()
        {
            AddStep("add two scores to the selected map", () => realm.Write(r =>
            {
                var beatmap = r.Find<BeatmapInfo>(carousel.CurrentBeatmap!.ID)!;

                for (int i = 0; i < 2; i++)
                    r.Add(new ScoreInfo(beatmap, beatmap.Ruleset, new RealmUser { Username = $"player {i}" }) { TotalScore = 1000 * (i + 1), BeatmapHash = beatmap.Hash });
            }));
            AddUntilStep("both are shown", () => scoreRows().Length == 2 && scoreRows().All(r => r.Alpha == 1 && r.X == 0));

            holdAt("under the scores", () => rectOf(scoreRows()[1]).Centre + new Vector2(0, 80), true);
            holdAt("the bottom of the leaderboard", () => new Vector2(rectOf(ranking).Centre.X, rectOf(ranking).Bottom - 20), true);
            // Last, as letting go of a score opens it.
            holdAt("the last score", () => rectOf(scoreRows()[1]).Centre, false);
        }

        [Test]
        public void TestScoresFadeOutWhereTheListIsCutOff()
        {
            AddStep("add thirty scores to the selected map", () => realm.Write(r =>
            {
                var beatmap = r.Find<BeatmapInfo>(carousel.CurrentBeatmap!.ID)!;

                for (int i = 0; i < 30; i++)
                    r.Add(new ScoreInfo(beatmap, beatmap.Ruleset, new RealmUser { Username = $"player {i}" }) { TotalScore = 1000 * (i + 1), BeatmapHash = beatmap.Hash });
            }));
            AddUntilStep("they are shown", () => scoreRows().Length >= 30 && scoreRows().All(r => r.Alpha == 1 && r.X == 0));

            AddAssert("the first is not faded", () => opacityAt(scoreRows()[0], rectOf(scoreRows()[0]).Bottom), () => Is.EqualTo(1));
            AddAssert("the one cut off is gone right at the cut", () => opacityAt(cutOffRow(), rectOf(ranking).Bottom), () => Is.LessThan(0.05f));

            AddStep("scroll to the end", () => ranking.ChildrenOfType<BeatmapLeaderboardWedge>().Single().ChildrenOfType<OsuScrollContainer>().First().ScrollToEnd(false));
            AddUntilStep("the last is not faded", () => opacityAt(scoreRows()[^1], rectOf(scoreRows()[^1]).Bottom), () => Is.EqualTo(1));

            Drawable cutOffRow() => scoreRows().First(r => rectOf(r).Bottom > rectOf(ranking).Bottom);

            float opacityAt(Drawable row, float y)
            {
                var rect = rectOf(row);
                float top = row.Colour.TopLeft.Linear.A;
                return top + (row.Colour.BottomLeft.Linear.A - top) * (y - rect.Top) / rect.Height;
            }
        }

        private Drawable[] scoreRows() => ranking.ChildrenOfType<BeatmapLeaderboardScore>().Where(r => r.LifetimeEnd == double.MaxValue).OrderBy(r => rectOf(r).Top).Cast<Drawable>().ToArray();

        [Test]
        public void TestHoldingAControlDoesNotShowTheBackground()
        {
            holdAt("song info", () => rectOf(songInfo).Centre, false);
            holdAt("details strip", () => rectOf(dropdownButton).Centre, false);
            holdAt("search box", () => rectOf(searchBox).Centre, false);

            for (int i = 0; i < 4; i++)
            {
                int row = i;
                holdAt($"label of row {row}", () => rectOf(label(row)).Centre, false);
                AddStep("expand every row", () =>
                {
                    foreach (var r in filterRows())
                        r.Expanded.Value = true;
                });
                AddUntilStep("expanded", () => filterRows().All(r => r.DrawWidth > 150));
                holdAt($"the rest of row {row}", () => rectOf(filterRows()[row]).Centre, false);
            }

            AddUntilStep("the sort menu is open", () => songSelect.ChildrenOfType<FilterControl>().Single().MenuOpen.Value);
            AddWaitStep("let it open", 10);
            holdAt("an item of the open menu", () => rectOf(filterRows()[3].ChildrenOfType<Menu.DrawableMenuItem>().First()).Centre, false);
            holdAt("leaderboard", () => rectOf(ranking).Centre, false);
        }

        private void holdAt(string description, Func<Vector2> position, bool showsBackground)
        {
            double start = 0;

            AddStep($"hold the mouse on {description}", () =>
            {
                InputManager.MoveMouseTo(carousel.ToScreenSpace(position()));
                InputManager.PressButton(MouseButton.Left);
                start = Time.Current;
            });

            if (showsBackground)
                AddUntilStep("background shown", () => ((IProvideCursor)songSelect).ProvidingUserCursor);
            else
            {
                AddUntilStep("wait", () => Time.Current - start > 400);
                AddAssert("background not shown", () => ((IProvideCursor)songSelect).ProvidingUserCursor, () => Is.False);
            }

            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("panels are back", () => ((IProvideCursor)songSelect).ProvidingUserCursor, () => Is.False);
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
                AddAssert($"{name} ends above the row of cards", () => rectOf(panel()).Bottom, () => Is.LessThanOrEqualTo(HandGeometry.MiddleTop(carousel.DrawSize)));
        }

        [Test]
        public void TestWheelOverRankingDoesNotTurnTheHand()
        {
            float before = 0;

            AddStep("move the mouse over the ranking panel's controls", () => InputManager.MoveMouseTo(ranking.ChildrenOfType<BeatmapRankingArea.ScopeDropdown.TextHeader>().Single()));
            AddWaitStep("let the hand settle", 15);
            AddStep("turn the wheel", () =>
            {
                before = selectedMapsetCard().X;
                InputManager.ScrollVerticalBy(towardsMore());
            });
            AddWaitStep("give the hand time to turn", 10);
            AddAssert("it did not", () => selectedMapsetCard().X, () => Is.EqualTo(before).Within(1));
        }

        [Test]
        public void TestWheelOverEmptySpaceTurnsTheHand()
        {
            float before = 0;

            // At one end, where it only turns one way.
            AddStep("select the first map", () => carousel.CurrentBeatmap = carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmap>().First().Beatmap);
            AddWaitStep("let the hand settle", 15);
            AddStep("move the mouse over empty space", () =>
            {
                // Just under the search controls and the buttons at the right, above the band the hand takes input in.
                var cluster = songSelect.ChildrenOfType<FillFlowContainer>().Single(f => f.Name == "Right cluster");
                var clusterBottom = carousel.ToLocalSpace((cluster.ScreenSpaceDrawQuad.BottomLeft + cluster.ScreenSpaceDrawQuad.BottomRight) / 2);

                InputManager.MoveMouseTo(carousel.ToScreenSpace(clusterBottom + new Vector2(0, 12)));
            });
            AddStep("turn the wheel", () =>
            {
                before = selectedMapsetCard().X;
                InputManager.ScrollVerticalBy(towardsMore());
            });
            AddUntilStep("the hand turns", () => Math.Abs(selectedMapsetCard().X - before), () => Is.GreaterThan(HandGeometry.SLOT_LENGTH / 2));
        }

        [Test]
        public void TestDetailsDropdownOpensAndClosesWithTheMouse()
        {
            float open = 0;

            // Open by default (OsuSetting.SongSelectMetadataExpanded).
            AddUntilStep("dropped down at first", () => metadata.DrawHeight > 0);
            AddStep("remember the open height", () => open = metadata.DrawHeight);
            AddStep("move the mouse onto the arrow", () => InputManager.MoveMouseTo(dropdownButton.ChildrenOfType<SpriteIcon>().Single()));
            AddStep("click", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("closed", () => metadata.DrawHeight < open - 20);
            AddStep("move the mouse along the strip", () => InputManager.MoveMouseTo(dropdownButton.ChildrenOfType<SpriteIcon>().Single(), new Vector2(200, 0)));
            AddStep("click", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("dropped down again", () => metadata.DrawHeight == open);
        }

        /// <summary>
        /// A wheel turn towards the end of the hand that is further from the selected card: it does not turn past its ends.
        /// </summary>
        private float towardsMore()
        {
            var positions = carousel.GetCarouselItems()!.Where(i => i.IsVisible).Select(i => i.CarouselYPosition).ToArray();
            double selected = selectedMapsetCard().Item!.CarouselYPosition;

            return positions.Max() - selected > selected - positions.Min() ? -1 : 1;
        }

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

        private HandCardMapset selectedMapsetCard() => liveMapsetCards().Single(c => c.Selected.Value);

        private static Guid setOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.ID;
    }
}
