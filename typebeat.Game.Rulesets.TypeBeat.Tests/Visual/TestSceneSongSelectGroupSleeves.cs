// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Select.Filter;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's groups as sleeves in the hand: one per group, standing before its songs. A click opens one or closes it again,
    /// leaving the others as they are, and the name of the group in the middle is above the cards.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectGroupSleeves : ScreenTestScene
    {
        /// <summary>
        /// Whether the cards stand in a ring rather than a row.
        /// </summary>
        protected virtual bool Ring => false;

        /// <summary>
        /// Two mapsets under "A", one under "B" and two under "C" when grouped by artist.
        /// </summary>
        private static readonly string[] artists = { "Apple", "Avocado", "Banana", "Cherry", "Coconut" };

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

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

            AddStep("add mapsets by artists under different letters", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;

                    foreach (string artist in artists)
                    {
                        var set = new BeatmapSetInfo();

                        foreach (string name in new[] { "Normal", "Hard" })
                        {
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"tabs {artist}", Artist = artist })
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

            AddStep("group by artist", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.Artist));
            AddStep("cards in a ring or a row", () => config.SetValue(OsuSetting.SongSelectRing, Ring));
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a grouped selection", () => carousel.CurrentGroupedBeatmap?.Group != null && songCards().Any()
                                                                      && difficultyTops().Any() == Ring);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
            AddStep("stop grouping", () =>
                config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
        }

        [Test]
        public void TestGroupsAreSleevesInTheHand()
        {
            GroupDefinition selectedGroup = null!;
            BeatmapInfo? selected = null;

            AddStep("remember selection", () =>
            {
                selectedGroup = carousel.CurrentGroupedBeatmap!.Group!;
                selected = carousel.CurrentBeatmap;
            });
            AddUntilStep("a sleeve per group, in the list's order", () => sleeves().Select(p => p.Group), () => Is.EqualTo(groupsInListOrder()));
            AddUntilStep("the selection's sleeve is open, and only it", () => sleeves().Where(p => p.Expanded.Value).Select(p => p.Group),
                () => Is.EqualTo(new[] { selectedGroup }));
            AddUntilStep("only its mapsets are out", () => songCards().All(c => selectedGroup.Equals(groupOf(c))));
            AddUntilStep("the label names it", () => label().ShownGroup, () => Is.EqualTo(selectedGroup));

            AddStep("click the open sleeve", () => clickSleeve(selectedGroup));
            AddUntilStep("every sleeve is closed", () => sleeves().Count() == 3 && sleeves().All(p => !p.Expanded.Value));
            AddUntilStep("no songs are out", () => songCards().Any(), () => Is.False);
            AddUntilStep("nor the selection's difficulties behind", () => difficultyTops().All(t => t.Alpha < 0.05f));
            AddUntilStep("the sleeve is at rest", () => isAtRest(sleeveOf(selectedGroup)));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));

            AddStep("open it again", () => clickSleeve(selectedGroup));
            AddUntilStep("its mapsets come out", () => songCards().Any() && songCards().All(c => selectedGroup.Equals(groupOf(c))));
            AddUntilStep("the sleeve comes to rest", () => isAtRest(sleeveOf(selectedGroup)));

            AddStep("close it", () => clickSleeve(selectedGroup));
            AddUntilStep("the edges of its first cards show in its opening", () => peekingCardsOut(sleeveOf(selectedGroup)));
            AddUntilStep("its cards are gone", () => !allSongCards().Any(c => c.IsPresent));
        }

        [Test]
        public void TestCardsSlideOutBetweenThePocketAndTheBack()
        {
            GroupDefinition[] groups = null!;
            bool cardsInside = false;
            bool inOrder = true;

            startWithFirstGroupOpen(g => groups = g);

            AddUntilStep("a back for every sleeve", () => carousel.ChildrenOfType<HandSleeveBack>().Count(b => b.IsPresent), () => Is.EqualTo(3));
            AddAssert("a sleeve is larger than a card", () => sleeveOf(groups[1]).Back!.DrawWidth > HandGeometry.CARD_WIDTH && sleeveOf(groups[1]).DrawHeight > HandGeometry.CARD_HEIGHT);
            AddUntilStep("closed sleeves overlap a little", () => sleeveOf(groups[1]).Back!.ScreenSpaceDrawQuad.TopRight.X > sleeveOf(groups[2]).ScreenSpaceDrawQuad.TopLeft.X
                                                               && sleeveOf(groups[1]).ScreenSpaceDrawQuad.TopRight.X < sleeveOf(groups[2]).ScreenSpaceDrawQuad.Centre.X);

            AddStep("open the second, watching its cards", () =>
            {
                toggle(groups[1]);

                // Before the carousel moves on, so as it was last drawn.
                songSelect.OnUpdate += _ =>
                {
                    if (sleeves().SingleOrDefault(p => p.Group.Equals(groups[1])) is not HandCardGroup { Back: HandSleeveBack back } sleeve)
                        return;

                    foreach (var card in songCards().Where(c => groups[1].Equals(groupOf(c))))
                    {
                        // Still in the pocket.
                        if (card.ScreenSpaceDrawQuad.TopLeft.X >= sleeve.ScreenSpaceDrawQuad.TopRight.X - 5)
                            continue;

                        cardsInside = true;
                        inOrder &= sleeve.Depth < card.Depth && card.Depth < back.Depth;
                    }
                };
            });
            openGroupsAre("the first two are open", () => new[] { groups[0], groups[1] });
            AddUntilStep("its cards come out of the pocket", () => songCards().Where(c => groups[1].Equals(groupOf(c))).ToList() is { Count: > 0 } cards
                                                                   && cards.All(c => c.ScreenSpaceDrawQuad.TopLeft.X > sleeveOf(groups[1]).ScreenSpaceDrawQuad.TopRight.X));
            AddAssert("they started in it, between it and the back", () => cardsInside && inOrder);
        }

        [Test]
        public void TestCardsSlideBackInWhileTheHandTurns()
        {
            GroupDefinition[] groups = null!;
            bool cardsInside = false;
            bool inOrder = true;
            bool gap = false;

            startWithFirstGroupOpen(g => groups = g);

            // So that the sleeve starts off to the side, and turns to the middle as its cards go in.
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionAtRest();

            AddStep("close it, watching its cards", () =>
            {
                toggle(groups[0]);

                // Before the carousel moves on, so as it was last drawn.
                songSelect.OnUpdate += _ =>
                {
                    if (sleeves().SingleOrDefault(p => p.Group.Equals(groups[0])) is not HandCardGroup { Back: HandSleeveBack back } sleeve)
                        return;

                    var returning = allSongCards().Where(c => c.LeavingTo != null && c.IsPresent).ToList();

                    foreach (var card in returning.Where(c => c.ScreenSpaceDrawQuad.TopLeft.X < back.ScreenSpaceDrawQuad.TopRight.X - 5))
                    {
                        cardsInside = true;
                        inOrder &= sleeve.Depth < card.Depth && card.Depth < back.Depth;
                    }

                    // Either the cards themselves are there, or their edges.
                    gap |= !sleeve.Expanded.Value && returning.Count == 0 && sleeve.PeekAmount < 1;
                };
            });
            AddUntilStep("the edges of its cards show", () => peekingCardsOut(sleeveOf(groups[0])));
            AddUntilStep("its cards are gone", () => !allSongCards().Any(c => c.IsPresent));
            AddAssert("they went in between the pocket and the back", () => cardsInside && inOrder);
            AddAssert("their edges stayed out", () => !gap);
        }

        [Test]
        public void TestASearchTakesHiddenSongsOutOfAClosedSleeve()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);
            AddUntilStep("both songs of the third group show in its opening", () => titlesIn(groups[2]), () => Is.EqualTo(new[] { "tabs Cherry", "tabs Coconut" }));

            AddStep("search the first away", () => songSelect.ChildrenOfType<FilterControl>().Single().Search("title!=cherry"));
            AddUntilStep("it is not in the list", () => setsInGroup(groups[2]).Count(), () => Is.EqualTo(1));
            AddUntilStep("nor in the opening", () => titlesIn(groups[2]), () => Is.EqualTo(new[] { "tabs Coconut" }));

            AddStep("clear the search", () => songSelect.ChildrenOfType<FilterControl>().Single().Search(string.Empty));
            AddUntilStep("both are back", () => titlesIn(groups[2]), () => Is.EqualTo(new[] { "tabs Cherry", "tabs Coconut" }));

            IEnumerable<string> titlesIn(GroupDefinition group) => sleeveOf(group).PeekingSets.Select(s => s.Metadata.Title);
        }

        [Test]
        public void TestADateRankedMovesASongToItsGroup()
        {
            AddStep("group by date ranked", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.DateRanked));
            AddUntilStep("every song is in one group", () => groups(), () => Is.EqualTo(1));

            setDate("one gets a date", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
            AddUntilStep("it has a group of its own", () => groups(), () => Is.EqualTo(2));
            setDate("the date is taken back", null);
            AddUntilStep("one group again", () => groups(), () => Is.EqualTo(1));

            int groups() => carousel.GetCarouselItems()?.Count(i => i.Model is GroupDefinition) ?? 0;

            void setDate(string description, DateTimeOffset? date) => AddStep(description, () => realm.Write(r => r.All<BeatmapSetInfo>().First(s => !s.DeletePending && !s.Protected).DateRanked = date));
        }

        [Test]
        public void TestOpenedAgainWhileClosing()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionAtRest();

            AddStep("close it", () => toggle(groups[0]));
            AddUntilStep("its cards are on their way in", () => allSongCards().Any(c => c.LeavingTo != null && c.IsPresent));
            AddStep("open it again", () => toggle(groups[0]));
            openGroupsAre("it is open", () => new[] { groups[0] });
            AddUntilStep("each of its songs is there once", () => allSongCards().Count(c => c.IsPresent), () => Is.EqualTo(cardsOf(groups[0])));
            AddUntilStep("they are out of the pocket", () => songCards().All(c => c.ScreenSpaceDrawQuad.TopLeft.X > sleeveOf(groups[0]).ScreenSpaceDrawQuad.TopRight.X));
        }

        [Test]
        public void TestOnlyTheNewSongsGroupIsOpenWhenTheSongChangesOnEntering()
        {
            BeatmapInfo first = null!;
            BeatmapInfo last = null!;
            bool changed = false;

            AddStep("leave", () =>
            {
                first = songsOf(groupsInListOrder().First()).First();
                last = songsOf(groupsInListOrder().Last()).First();
                songSelect.Exit();
            });
            AddUntilStep("left", () => !songSelect.IsCurrentScreen());

            AddStep("enter on a song of the first group, changing to one of the last", () =>
            {
                Beatmap.Value = beatmaps.GetWorkingBeatmap(first);
                songSelect = new SoloSongSelect();
                songSelect.OnUpdate += _ =>
                {
                    if (changed || !songSelect.IsCurrentScreen() || !songSelect.IsFiltering || !first.Equals(carousel.CurrentBeatmap))
                        return;

                    changed = true;
                    Beatmap.Value = beatmaps.GetWorkingBeatmap(last);
                };
                LoadScreen(songSelect);
            });
            AddUntilStep("list is there", () => songSelect.CarouselItemsPresented);
            AddAssert("the song changed before that", () => changed);
            AddUntilStep("the new song is selected", () => carousel.CurrentGroupedBeatmap?.Group != null && last.Equals(carousel.CurrentBeatmap));
            openGroupsAre("only its group is open", () => new[] { groupsInListOrder().Last() });
        }

        [Test]
        public void TestOnlyTheNewSongsGroupIsOpenWhenTheSongChangesWhileRegrouping()
        {
            BeatmapInfo last = null!;

            AddStep("select a song of the first group", () =>
            {
                last = songsOf(groupsInListOrder().Last()).First();
                Beatmap.Value = beatmaps.GetWorkingBeatmap(songsOf(groupsInListOrder().First()).First());
            });
            AddStep("stop grouping", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
            AddUntilStep("not grouped", () => !songSelect.IsFiltering && !groupsInListOrder().Any());

            AddStep("group again, changing to a song of the last group", () =>
            {
                config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.Artist);
                Beatmap.Value = beatmaps.GetWorkingBeatmap(last);
            });
            AddUntilStep("the new song is selected", () => carousel.CurrentGroupedBeatmap?.Group != null && last.Equals(carousel.CurrentBeatmap));
            openGroupsAre("only its group is open", () => new[] { groupsInListOrder().Last() });
        }

        [Test]
        public void TestDifficultyChangedWhileFilteringASingleMapsetIsKept()
        {
            BeatmapInfo[] difficulties = null!;

            AddStep("search for one mapset", () => songSelect.ChildrenOfType<FilterControl>().Single().Search("title=apple"));
            AddUntilStep("only it is listed, selected", () => !songSelect.IsFiltering && carousel.MatchedBeatmapsCount == 2
                                                              && carousel.CurrentGroupedBeatmap?.Group != null
                                                              && Beatmap.Value.BeatmapInfo.Equals(carousel.CurrentBeatmap));
            AddStep("select its first difficulty", () =>
            {
                difficulties = songsOf(groupsInListOrder().Single()).ToArray();
                Beatmap.Value = beatmaps.GetWorkingBeatmap(difficulties[0]);
            });

            AddStep("filter again, changing to its last", () =>
            {
                carousel.Filter(carousel.Criteria!);
                Assert.That(carousel.IsFiltering);
                Beatmap.Value = beatmaps.GetWorkingBeatmap(difficulties[^1]);
            });
            AddUntilStep("it is selected in its group", () => !songSelect.IsFiltering && carousel.CurrentGroupedBeatmap?.Group != null);
            // Longer than the debounce of a selection.
            AddWaitStep("wait", 5);
            AddAssert("the last difficulty is kept", () => Beatmap.Value.BeatmapInfo, () => Is.EqualTo(difficulties[^1]));
            AddAssert("in the carousel too", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficulties[^1]));
        }

        [Test]
        public void TestClosedGroupsStayClosedWhenTheSongChangesToAHiddenOneWhileFiltering()
        {
            BeatmapInfo hidden = null!;

            AddStep("select a song of the first group", () =>
            {
                hidden = songsOf(groupsInListOrder().Last()).First();
                Beatmap.Value = beatmaps.GetWorkingBeatmap(songsOf(groupsInListOrder().First()).First());
            });
            AddStep("search the last group's first song away", () => songSelect.ChildrenOfType<FilterControl>().Single().Search("title!=cherry"));
            AddUntilStep("it is not in the list", () => !songSelect.IsFiltering && carousel.MatchedBeatmapsCount == 8);
            AddStep("close every group", () =>
            {
                foreach (var item in carousel.GetCarouselItems()!.Where(i => i.Model is GroupDefinition && i.IsExpanded).ToArray())
                    carousel.Activate(item);
            });
            openGroupsAre("none is open", Array.Empty<GroupDefinition>);

            AddStep("filter again, changing to the hidden song", () =>
            {
                carousel.Filter(carousel.Criteria!);
                Assert.That(carousel.IsFiltering);
                Beatmap.Value = beatmaps.GetWorkingBeatmap(hidden);
            });
            AddUntilStep("filtered", () => !songSelect.IsFiltering);
            AddWaitStep("wait", 5);
            openGroupsAre("still none is open", Array.Empty<GroupDefinition>);

            AddStep("clear the search", () => songSelect.ChildrenOfType<FilterControl>().Single().Search(string.Empty));
            AddUntilStep("the song is selected in its group", () => carousel.CurrentGroupedBeatmap?.Group != null && hidden.Equals(carousel.CurrentBeatmap));
            openGroupsAre("only its group is open", () => new[] { groupsInListOrder().Last() });
        }

        [Test]
        public void TestSeveralGroupsOpenAtOnce()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);

            AddStep("open the second", () => clickSleeve(groups[1]));
            openGroupsAre("the first two are open", () => new[] { groups[0], groups[1] });
            AddUntilStep("the songs of both are in the hand", () => visibleSongGroups(), () => Is.EqualTo(new[] { groups[0], groups[1] }));

            AddStep("open the third", () => toggle(groups[2]));
            openGroupsAre("all are open", () => groups);
            AddUntilStep("the songs of all are in the hand", () => visibleSongGroups(), () => Is.EqualTo(groups));

            AddStep("close the second", () => toggle(groups[1]));
            openGroupsAre("the others stay open", () => new[] { groups[0], groups[2] });
            AddUntilStep("only its songs are gone", () => visibleSongGroups(), () => Is.EqualTo(new[] { groups[0], groups[2] }));

            AddStep("close both others at once", () =>
            {
                toggle(groups[0]);
                toggle(groups[2]);
            });
            openGroupsAre("none is open", Array.Empty<GroupDefinition>);

            AddStep("select a song of the third", () => carousel.CurrentBeatmap = songsOf(groups[2]).First());
            openGroupsAre("its group opened", () => new[] { groups[2] });
        }

        [Test]
        public void TestArrowsGoPastOpenSleevesAndStopAtClosedOnes()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);

            AddStep("open the second", () => toggle(groups[1]));
            openGroupsAre("the first two are open", () => new[] { groups[0], groups[1] });
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionAtRest();

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the second group's first song is selected", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[1]).First()));
            waitForSelectionAtRest();

            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("the first group's last song is selected", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[0]).Last()));
            waitForSelectionAtRest();

            AddStep("select the second group's last song", () => carousel.CurrentBeatmap = songsOf(groups[1]).Last());
            waitForSelectionAtRest();
            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the closed sleeve is marked, at rest", () => sleeveOf(groups[2]).KeyboardSelected.Value
                                                                              && isAtRest(sleeveOf(groups[2])));
            AddAssert("the selection stayed", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[1]).Last()));

            AddStep("press left", () => InputManager.Key(Key.Left));
            waitForSelectionAtRest();
            AddAssert("back on the selected song", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[1]).Last()));
            AddAssert("which was not started", () => songSelect.IsCurrentScreen());
        }

        // The ring's only: in the row these cards all fit on screen. TestSceneSongSelectHandRest has a row that does not.
        protected void ScrollPastOpenSleeves()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);

            AddStep("open the second", () => toggle(groups[1]));
            openGroupsAre("the first two are open", () => new[] { groups[0], groups[1] });
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionAtRest();
            AddUntilStep("the label names the first group", () => label().ShownGroup, () => Is.EqualTo(groups[0]));

            AddStep("scroll on by one", () =>
            {
                InputManager.MoveMouseTo(carousel.ToScreenSpace(new osuTK.Vector2(carousel.DrawWidth / 2, carousel.DrawHeight - 60)));
                InputManager.ScrollVerticalBy(-1);
            });
            AddUntilStep("the second group's first song is in the middle", () => songCards()
                .Any(c => setOf(c) == setsInGroup(groups[1]).First() && Precision.AlmostEquals(c.X, carousel.DrawWidth / 2, 1)));
            AddUntilStep("the label names the second group", () => label().ShownGroup, () => Is.EqualTo(groups[1]));

            AddStep("scroll back by one", () => InputManager.ScrollVerticalBy(1));
            AddUntilStep("the first group's last song is in the middle", () => songCards()
                .Any(c => setOf(c) == setsInGroup(groups[0]).Last() && Precision.AlmostEquals(c.X, carousel.DrawWidth / 2, 1)));
        }

        private void startWithFirstGroupOpen(Action<GroupDefinition[]> setGroups)
        {
            AddStep("select a song of the first group", () =>
            {
                var groups = groupsInListOrder().ToArray();
                setGroups(groups);
                carousel.CurrentBeatmap = songsOf(groups[0]).First();
            });
            AddStep("close the others", () =>
            {
                foreach (var item in carousel.GetCarouselItems()!.Where(i => i.Model is GroupDefinition && i.IsExpanded).Skip(1).ToArray())
                    carousel.Activate(item);
            });
            openGroupsAre("only the first is open", () => new[] { groupsInListOrder().First() });
        }

        private void openGroupsAre(string description, Func<GroupDefinition[]> expected)
            => AddUntilStep(description, () => carousel.GetCarouselItems()!.Where(i => i.Model is GroupDefinition && i.IsExpanded).Select(i => (GroupDefinition)i.Model).ToArray(),
                () => Is.EqualTo(expected()));

        /// <summary>
        /// In the ring any card comes to rest in the middle. In the row these few cards fit on screen, where they all stay, in the middle
        /// together: there it is enough for them to be at rest.
        /// </summary>
        private bool isAtRest(params HandCard[] cards)
        {
            if (cards.Length == 0)
                return false;

            return Ring
                ? Precision.AlmostEquals(cards.Average(c => c.X), carousel.DrawWidth / 2, 1)
                : cards.All(c => Precision.AlmostEquals(c.DrawYPosition, c.Item!.CarouselYPosition, 1) && c.X > 0 && c.X < carousel.DrawWidth);
        }

        private void waitForSelectionAtRest()
            => AddUntilStep("the selected song is at rest", () => isAtRest(songCards().Where(c => setOf(c) == selectedSet()).ToArray()));

        private Guid? selectedSet() => carousel.CurrentBeatmap?.BeatmapSet?.ID;

        private void toggle(GroupDefinition group) => carousel.Activate(carousel.GetCarouselItems()!.Single(i => group.Equals(i.Model as GroupDefinition)));

        private GroupDefinition[] visibleSongGroups()
            => carousel.GetCarouselItems()!.Where(i => i.IsVisible).Select(i => (i.Model as GroupedBeatmapSet)?.Group ?? (i.Model as GroupedBeatmap)?.Group).OfType<GroupDefinition>().Distinct().ToArray();

        private IEnumerable<BeatmapInfo> songsOf(GroupDefinition group)
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmap>().Where(b => group.Equals(b.Group)).Select(b => b.Beatmap);

        [Test]
        public void TestClickingTheLabelClosesAndOpensItsGroup()
        {
            GroupDefinition selectedGroup = null!;
            BeatmapInfo? selected = null;

            AddStep("remember selection", () =>
            {
                selectedGroup = carousel.CurrentGroupedBeatmap!.Group!;
                selected = carousel.CurrentBeatmap;
            });
            AddUntilStep("the label names its group", () => label().ShownGroup, () => Is.EqualTo(selectedGroup));
            AddUntilStep("which is open", () => sleeveOf(selectedGroup).Expanded.Value);

            AddStep("click the label", clickLabel);
            AddUntilStep("every sleeve is closed", () => sleeves().Count() == 3 && sleeves().All(p => !p.Expanded.Value));
            AddUntilStep("no songs are out", () => songCards().Any(), () => Is.False);
            AddUntilStep("its sleeve is at rest", () => isAtRest(sleeveOf(selectedGroup)));
            AddUntilStep("the label still names it", () => label().ShownGroup, () => Is.EqualTo(selectedGroup));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));

            AddStep("click the label again", clickLabel);
            AddUntilStep("it opens again", () => sleeves().Where(p => p.Expanded.Value).Select(p => p.Group), () => Is.EqualTo(new[] { selectedGroup }));
            AddUntilStep("its songs come out", () => songCards().Any() && songCards().All(c => selectedGroup.Equals(groupOf(c))));

            AddStep("click beside the label", () =>
            {
                var quad = label().ChildrenOfType<OsuSpriteText>().First().ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(quad.TopLeft - new osuTK.Vector2(150, 0));
                InputManager.Click(MouseButton.Left);
            });
            AddWaitStep("wait", 5);
            AddAssert("it stays open", () => sleeveOf(selectedGroup).Expanded.Value);
        }

        [Test]
        public void TestTheLabelIsClearOfTheCardsAndThePanels()
        {
            AddUntilStep("the label names a group", () => label().ShownGroup, () => Is.Not.Null);
            AddUntilStep("it is above the selected card", () => labelText().BottomLeft.Y < songCards().Min(c => c.ScreenSpaceDrawQuad.TopLeft.Y));
            AddUntilStep("and below the leaderboard", () => labelText().TopLeft.Y > songSelect.ChildrenOfType<BeatmapRankingArea>().Single().ScreenSpaceDrawQuad.BottomLeft.Y);
        }

        private Quad labelText() => label().ChildrenOfType<OsuSpriteText>().First().ScreenSpaceDrawQuad;

        private void clickLabel()
        {
            InputManager.MoveMouseTo(label().ChildrenOfType<OsuSpriteText>().First());
            InputManager.Click(MouseButton.Left);
        }

        private IEnumerable<HandCardGroup> sleeves()
            => carousel.ChildrenOfType<HandCardGroup>().Where(c => c.Item != null && c.IsPresent).OrderBy(c => c.ScreenSpaceDrawQuad.Centre.X);

        private HandCardGroup sleeveOf(GroupDefinition group) => sleeves().Single(p => p.Group.Equals(group));

        private HandGroupLabel label() => carousel.ChildrenOfType<HandGroupLabel>().Single();

        /// <summary>
        /// Whether some of a sleeve's own cards stand out past its right edge, showing.
        /// </summary>
        private static bool peekingCardsOut(HandCardGroup sleeve)
        {
            float right = sleeve.ScreenSpaceDrawQuad.TopRight.X;
            var pictures = sleeve.Back!.ChildrenOfType<PanelSetBackground>().Where(p => p.IsPresent && p.Parent!.Parent!.Alpha > 0.9f).ToList();

            // Out of the pocket, but not past the back of the sleeve.
            return pictures.Any() && pictures.All(p => p.ScreenSpaceDrawQuad.TopRight.X > right + 2
                                                       && p.ScreenSpaceDrawQuad.TopRight.X < sleeve.Back!.ScreenSpaceDrawQuad.TopRight.X);
        }

        private void clickSleeve(GroupDefinition group)
        {
            var quad = sleeveOf(group).ScreenSpaceDrawQuad;
            InputManager.MoveMouseTo(quad.TopLeft + (quad.TopRight - quad.TopLeft) / 2 + new osuTK.Vector2(0, 30));
            InputManager.Click(MouseButton.Left);
        }

        [Test]
        public void TestNoSleevesWithoutGrouping()
        {
            AddUntilStep("sleeves shown", () => sleeves().Any());
            AddStep("stop grouping", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
            AddUntilStep("no sleeves", () => sleeves().Any(), () => Is.False);
            AddUntilStep("no group named", () => label().ShownGroup, () => Is.Null);
        }

        private IEnumerable<GroupDefinition> groupsInListOrder()
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupDefinition>();

        private IEnumerable<Guid> setsInGroup(GroupDefinition group)
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmapSet>().Where(s => group.Equals(s.Group)).Select(s => s.BeatmapSet.ID);

        /// <summary>
        /// Every card but the sleeves, those on their way out included.
        /// </summary>
        private IEnumerable<HandCard> allSongCards() => carousel.ChildrenOfType<HandCard>().Where(c => c is not HandCardGroup);

        private IEnumerable<HandCard> songCards() => allSongCards().Where(c => c.Item != null);

        /// <summary>
        /// How many cards the songs of an open group have: one each, but for the selected one in the row, spread out into its difficulties.
        /// </summary>
        private int cardsOf(GroupDefinition group) => setsInGroup(group).Sum(id => !Ring && id == selectedSet() ? 2 : 1);

        private IEnumerable<HandDifficultyTab> difficultyTops() => carousel.ChildrenOfType<HandDifficultyTab>();

        private static GroupDefinition? groupOf(HandCard card) => card.Item!.Model is GroupedBeatmapSet set ? set.Group : ((GroupedBeatmap)card.Item.Model).Group;

        private static Guid setOf(HandCard card) => card.Item!.Model is GroupedBeatmapSet set ? set.BeatmapSet.ID : ((GroupedBeatmap)card.Item.Model).Beatmap.BeatmapSet!.ID;
    }
}
