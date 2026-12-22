// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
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
    /// Song select's groups as dividers in the ring: one per group, standing before its songs. A click opens one or closes it again,
    /// leaving the others as they are, and the name of the group in the middle is above the cards.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectGroupPacks : ScreenTestScene
    {
        /// <summary>
        /// Two mapsets under "A", one under "B" and two under "C" when grouped by artist.
        /// </summary>
        private static readonly string[] artists = { "Apple", "Avocado", "Banana", "Cherry", "Coconut" };

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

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
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a grouped selection", () => carousel.CurrentGroupedBeatmap?.Group != null && difficultyTops().Any());
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("stop grouping", () =>
                config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
        }

        [Test]
        public void TestGroupsArePacksInTheRing()
        {
            GroupDefinition selectedGroup = null!;
            BeatmapInfo? selected = null;

            AddStep("remember selection", () =>
            {
                selectedGroup = carousel.CurrentGroupedBeatmap!.Group!;
                selected = carousel.CurrentBeatmap;
            });
            AddUntilStep("a pack per group, in the list's order", () => packs().Select(p => p.Group), () => Is.EqualTo(groupsInListOrder()));
            AddUntilStep("the selection's pack is open, and only it", () => packs().Where(p => p.Expanded.Value).Select(p => p.Group),
                () => Is.EqualTo(new[] { selectedGroup }));
            AddUntilStep("only its mapsets are out", () => liveMapsetCards().All(c => selectedGroup.Equals(groupOf(c))));
            AddUntilStep("the label names it", () => label().ShownGroup, () => Is.EqualTo(selectedGroup));

            AddStep("click the open pack", () => clickPack(selectedGroup));
            AddUntilStep("every pack is closed", () => packs().Count() == 3 && packs().All(p => !p.Expanded.Value));
            AddUntilStep("no songs are out", () => liveMapsetCards().Any(), () => Is.False);
            AddUntilStep("nor the selection's difficulties behind", () => difficultyTops().All(t => t.Alpha < 0.05f));
            AddUntilStep("the pack is in the middle", () => Precision.AlmostEquals(pack(selectedGroup).X, carousel.DrawWidth / 2, 1));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));

            AddStep("open it again", () => clickPack(selectedGroup));
            AddUntilStep("its mapsets come out", () => liveMapsetCards().Any() && liveMapsetCards().All(c => selectedGroup.Equals(groupOf(c))));
            AddUntilStep("the divider stayed in the middle", () => Precision.AlmostEquals(pack(selectedGroup).X, carousel.DrawWidth / 2, 1));

            AddStep("close it", () => clickPack(selectedGroup));
            AddUntilStep("the edges of its first cards show in its opening", () => peekingCardsOut(pack(selectedGroup)));
            AddUntilStep("its cards are gone", () => !carousel.ChildrenOfType<HandCardMapset>().Any(c => c.IsPresent));
        }

        [Test]
        public void TestCardsSlideOutBetweenThePocketAndTheBack()
        {
            GroupDefinition[] groups = null!;
            bool cardsInside = false;
            bool inOrder = true;

            startWithFirstGroupOpen(g => groups = g);

            AddUntilStep("a back for every sleeve", () => carousel.ChildrenOfType<HandSleeveBack>().Count(b => b.IsPresent), () => Is.EqualTo(3));
            AddAssert("a sleeve is larger than a card", () => pack(groups[1]).Back!.DrawWidth > HandGeometry.CARD_WIDTH && pack(groups[1]).DrawHeight > HandGeometry.CARD_HEIGHT);
            AddUntilStep("closed sleeves overlap a little", () => pack(groups[1]).Back!.ScreenSpaceDrawQuad.TopRight.X > pack(groups[2]).ScreenSpaceDrawQuad.TopLeft.X
                                                               && pack(groups[1]).ScreenSpaceDrawQuad.TopRight.X < pack(groups[2]).ScreenSpaceDrawQuad.Centre.X);

            AddStep("open the second, watching its cards", () =>
            {
                toggle(groups[1]);

                // Before the carousel moves on, so as it was last drawn.
                songSelect.OnUpdate += _ =>
                {
                    if (packs().SingleOrDefault(p => p.Group.Equals(groups[1])) is not HandCardGroup { Back: HandSleeveBack back } sleeve)
                        return;

                    foreach (var card in liveMapsetCards().Where(c => groups[1].Equals(groupOf(c))))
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
            AddUntilStep("its cards come out of the pocket", () => liveMapsetCards().Where(c => groups[1].Equals(groupOf(c))).ToList() is { Count: > 0 } cards
                                                                   && cards.All(c => c.ScreenSpaceDrawQuad.TopLeft.X > pack(groups[1]).ScreenSpaceDrawQuad.TopRight.X));
            AddAssert("they started in it, between it and the back", () => cardsInside && inOrder);
        }

        [Test]
        public void TestCardsSlideBackInWhileTheRingTurns()
        {
            GroupDefinition[] groups = null!;
            bool cardsInside = false;
            bool inOrder = true;
            bool gap = false;

            startWithFirstGroupOpen(g => groups = g);

            // So that the sleeve starts off to the side, and turns to the middle as its cards go in.
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionInTheMiddle();

            AddStep("close it, watching its cards", () =>
            {
                toggle(groups[0]);

                // Before the carousel moves on, so as it was last drawn.
                songSelect.OnUpdate += _ =>
                {
                    if (packs().SingleOrDefault(p => p.Group.Equals(groups[0])) is not HandCardGroup { Back: HandSleeveBack back } sleeve)
                        return;

                    var returning = carousel.ChildrenOfType<HandCardMapset>().Where(c => c.LeavingTo != null && c.IsPresent).ToList();

                    foreach (var card in returning.Where(c => c.ScreenSpaceDrawQuad.TopLeft.X < back.ScreenSpaceDrawQuad.TopRight.X - 5))
                    {
                        cardsInside = true;
                        inOrder &= sleeve.Depth < card.Depth && card.Depth < back.Depth;
                    }

                    // Either the cards themselves are there, or their edges.
                    gap |= !sleeve.Expanded.Value && returning.Count == 0 && sleeve.PeekAmount < 1;
                };
            });
            AddUntilStep("the edges of its cards show", () => peekingCardsOut(pack(groups[0])));
            AddUntilStep("its cards are gone", () => !carousel.ChildrenOfType<HandCardMapset>().Any(c => c.IsPresent));
            AddAssert("they went in between the pocket and the back", () => cardsInside && inOrder);
            AddAssert("their edges stayed out", () => !gap);
        }

        [Test]
        public void TestOpenedAgainWhileClosing()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionInTheMiddle();

            AddStep("close it", () => toggle(groups[0]));
            AddUntilStep("its cards are on their way in", () => carousel.ChildrenOfType<HandCardMapset>().Any(c => c.LeavingTo != null && c.IsPresent));
            AddStep("open it again", () => toggle(groups[0]));
            openGroupsAre("it is open", () => new[] { groups[0] });
            AddUntilStep("each of its songs is there once", () => carousel.ChildrenOfType<HandCardMapset>().Count(c => c.IsPresent), () => Is.EqualTo(setsInGroup(groups[0]).Count()));
            AddUntilStep("they are out of the pocket", () => liveMapsetCards().All(c => c.ScreenSpaceDrawQuad.TopLeft.X > pack(groups[0]).ScreenSpaceDrawQuad.TopRight.X));
        }

        [Test]
        public void TestSeveralGroupsOpenAtOnce()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);

            AddStep("open the second", () => clickPack(groups[1]));
            openGroupsAre("the first two are open", () => new[] { groups[0], groups[1] });
            AddUntilStep("the songs of both are in the ring", () => visibleSongGroups(), () => Is.EqualTo(new[] { groups[0], groups[1] }));

            AddStep("open the third", () => toggle(groups[2]));
            openGroupsAre("all are open", () => groups);
            AddUntilStep("the songs of all are in the ring", () => visibleSongGroups(), () => Is.EqualTo(groups));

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
        public void TestArrowsGoPastOpenDividersAndStopAtClosedOnes()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);

            AddStep("open the second", () => toggle(groups[1]));
            openGroupsAre("the first two are open", () => new[] { groups[0], groups[1] });
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionInTheMiddle();

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the second group's first song is selected", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[1]).First()));
            waitForSelectionInTheMiddle();

            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("the first group's last song is selected", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[0]).Last()));
            waitForSelectionInTheMiddle();

            AddStep("select the second group's last song", () => carousel.CurrentBeatmap = songsOf(groups[1]).Last());
            waitForSelectionInTheMiddle();
            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the closed divider is marked, in the middle", () => pack(groups[2]).KeyboardSelected.Value
                                                                              && Precision.AlmostEquals(pack(groups[2]).X, carousel.DrawWidth / 2, 1));
            AddAssert("the selection stayed", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[1]).Last()));

            AddStep("press left", () => InputManager.Key(Key.Left));
            waitForSelectionInTheMiddle();
            AddAssert("back on the selected song", () => selectedSet(), () => Is.EqualTo(setsInGroup(groups[1]).Last()));
            AddAssert("which was not started", () => songSelect.IsCurrentScreen());
        }

        [Test]
        public void TestScrollingGoesPastOpenDividers()
        {
            GroupDefinition[] groups = null!;

            startWithFirstGroupOpen(g => groups = g);

            AddStep("open the second", () => toggle(groups[1]));
            openGroupsAre("the first two are open", () => new[] { groups[0], groups[1] });
            AddStep("select the first group's last song", () => carousel.CurrentBeatmap = songsOf(groups[0]).Last());
            waitForSelectionInTheMiddle();
            AddUntilStep("the label names the first group", () => label().ShownGroup, () => Is.EqualTo(groups[0]));

            AddStep("scroll on by one", () =>
            {
                InputManager.MoveMouseTo(carousel.ToScreenSpace(new osuTK.Vector2(carousel.DrawWidth / 2, carousel.DrawHeight - 60)));
                InputManager.ScrollVerticalBy(-1);
            });
            AddUntilStep("the second group's first song is in the middle", () => liveMapsetCards()
                .Any(c => ((GroupedBeatmapSet)c.Item!.Model).BeatmapSet.ID == setsInGroup(groups[1]).First() && Precision.AlmostEquals(c.X, carousel.DrawWidth / 2, 1)));
            AddUntilStep("the label names the second group", () => label().ShownGroup, () => Is.EqualTo(groups[1]));

            AddStep("scroll back by one", () => InputManager.ScrollVerticalBy(1));
            AddUntilStep("the first group's last song is in the middle", () => liveMapsetCards()
                .Any(c => ((GroupedBeatmapSet)c.Item!.Model).BeatmapSet.ID == setsInGroup(groups[0]).Last() && Precision.AlmostEquals(c.X, carousel.DrawWidth / 2, 1)));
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

        private void waitForSelectionInTheMiddle()
            => AddUntilStep("the selected song is in the middle", () => liveMapsetCards()
                .Any(c => ((GroupedBeatmapSet)c.Item!.Model).BeatmapSet.ID == selectedSet() && Precision.AlmostEquals(c.X, carousel.DrawWidth / 2, 1)));

        private Guid? selectedSet() => carousel.CurrentBeatmap?.BeatmapSet?.ID;

        private void toggle(GroupDefinition group) => carousel.Activate(carousel.GetCarouselItems()!.Single(i => group.Equals(i.Model as GroupDefinition)));

        private GroupDefinition[] visibleSongGroups()
            => carousel.GetCarouselItems()!.Where(i => i.IsVisible).Select(i => i.Model).OfType<GroupedBeatmapSet>().Select(s => s.Group!).Distinct().ToArray();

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
            AddUntilStep("which is open", () => pack(selectedGroup).Expanded.Value);

            AddStep("click the label", clickLabel);
            AddUntilStep("every pack is closed", () => packs().Count() == 3 && packs().All(p => !p.Expanded.Value));
            AddUntilStep("no songs are out", () => liveMapsetCards().Any(), () => Is.False);
            AddUntilStep("its pack is in the middle", () => Precision.AlmostEquals(pack(selectedGroup).X, carousel.DrawWidth / 2, 1));
            AddUntilStep("the label still names it", () => label().ShownGroup, () => Is.EqualTo(selectedGroup));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));

            AddStep("click the label again", clickLabel);
            AddUntilStep("it opens again", () => packs().Where(p => p.Expanded.Value).Select(p => p.Group), () => Is.EqualTo(new[] { selectedGroup }));
            AddUntilStep("its songs come out", () => liveMapsetCards().Any() && liveMapsetCards().All(c => selectedGroup.Equals(groupOf(c))));

            AddStep("click beside the label", () =>
            {
                var quad = label().ChildrenOfType<OsuSpriteText>().First().ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(quad.TopLeft - new osuTK.Vector2(150, 0));
                InputManager.Click(MouseButton.Left);
            });
            AddWaitStep("wait", 5);
            AddAssert("it stays open", () => pack(selectedGroup).Expanded.Value);
        }

        private void clickLabel()
        {
            InputManager.MoveMouseTo(label().ChildrenOfType<OsuSpriteText>().First());
            InputManager.Click(MouseButton.Left);
        }

        private IEnumerable<HandCardGroup> packs()
            => carousel.ChildrenOfType<HandCardGroup>().Where(c => c.Item != null && c.IsPresent).OrderBy(c => c.ScreenSpaceDrawQuad.Centre.X);

        private HandCardGroup pack(GroupDefinition group) => packs().Single(p => p.Group.Equals(group));

        private HandGroupLabel label() => carousel.ChildrenOfType<HandGroupLabel>().Single();

        /// <summary>
        /// Whether some of a pack's own cards stand out past its right edge, showing.
        /// </summary>
        private static bool peekingCardsOut(HandCardGroup pack)
        {
            float right = pack.ScreenSpaceDrawQuad.TopRight.X;
            var pictures = pack.Back!.ChildrenOfType<PanelSetBackground>().Where(p => p.IsPresent && p.Parent!.Parent!.Alpha > 0.9f).ToList();

            // Out of the pocket, but not past the back of the sleeve.
            return pictures.Any() && pictures.All(p => p.ScreenSpaceDrawQuad.TopRight.X > right + 2
                                                       && p.ScreenSpaceDrawQuad.TopRight.X < pack.Back!.ScreenSpaceDrawQuad.TopRight.X);
        }

        private void clickPack(GroupDefinition group)
        {
            var quad = pack(group).ScreenSpaceDrawQuad;
            InputManager.MoveMouseTo(quad.TopLeft + (quad.TopRight - quad.TopLeft) / 2 + new osuTK.Vector2(0, 30));
            InputManager.Click(MouseButton.Left);
        }

        [Test]
        public void TestNoPacksWithoutGrouping()
        {
            AddUntilStep("packs shown", () => packs().Any());
            AddStep("stop grouping", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
            AddUntilStep("no packs", () => packs().Any(), () => Is.False);
            AddUntilStep("no group named", () => label().ShownGroup, () => Is.Null);
        }

        private IEnumerable<GroupDefinition> groupsInListOrder()
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupDefinition>();

        private IEnumerable<Guid> setsInGroup(GroupDefinition group)
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmapSet>().Where(s => group.Equals(s.Group)).Select(s => s.BeatmapSet.ID);

        private IEnumerable<HandCardMapset> liveMapsetCards() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null);

        private IEnumerable<HandDifficultyTab> difficultyTops() => carousel.ChildrenOfType<HandDifficultyTab>();

        private static GroupDefinition? groupOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).Group;
    }
}
