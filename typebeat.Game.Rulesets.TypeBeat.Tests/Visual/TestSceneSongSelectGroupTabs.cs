// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Select.Filter;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The group tabs above song select's hand: one per group, the wanted group's highlighted, and a click changes the
    /// group the hand shows.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectGroupTabs : ScreenTestScene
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
            AddUntilStep("hand dealt with a grouped selection", () => carousel.CurrentGroupedBeatmap?.Group != null && spreadDifficulties().Any() && !carousel.IsShuffling);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("stop grouping", () =>
            {
                config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None);
                config.SetValue(OsuSetting.SongSelectRing, false);
            });
        }

        [Test]
        public void TestOneTabPerGroupInOrder()
        {
            AddUntilStep("one tab per group, in the list's order", () => tabs().Select(t => t.Group),
                () => Is.EqualTo(groupsInListOrder()));
            AddAssert("each tab counts its group's mapsets", () => tabs().Select(t => t.Count), () => Is.EqualTo(new[] { 2, 1, 2 }));
        }

        [Test]
        public void TestSelectedGroupHighlighted()
        {
            AddUntilStep("only the selection's group is highlighted", () => tabs().Where(t => t.Highlighted).Select(t => t.Group),
                () => Is.EqualTo(new[] { carousel.CurrentGroupedBeatmap!.Group }));
        }

        [Test]
        public void TestClickingTabShowsItsGroup()
        {
            BeatmapInfo? selected = null;
            GroupDefinition target = null!;

            AddStep("remember selection", () => selected = carousel.CurrentBeatmap);

            AddStep("click another group's tab", () =>
            {
                var tab = tabs().First(t => !t.Group.Equals(carousel.CurrentGroupedBeatmap!.Group));
                target = tab.Group;

                InputManager.MoveMouseTo(tab.ScreenSpaceDrawQuad.Centre);
                InputManager.Click(MouseButton.Left);
            });

            AddAssert("its tab is highlighted", () => tabs().Where(t => t.Highlighted).Select(t => t.Group), () => Is.EqualTo(new[] { target }));

            AddUntilStep("its mapsets are dealt", () => !carousel.IsShuffling && liveMapsetCards().Any() && liveMapsetCards().All(c => target.Equals(groupOf(c))));
            AddAssert("the hand holds exactly that group's mapsets", () => liveMapsetCards().Select(c => ((GroupedBeatmapSet)c.Item!.Model).BeatmapSet.ID),
                () => Is.EquivalentTo(setsInGroup(target)));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));
            AddAssert("its difficulties are not in this group", () => spreadDifficulties(), () => Is.Empty);

            AddStep("click its group's tab", () =>
            {
                InputManager.MoveMouseTo(tabs().Single(t => t.Group.Equals(carousel.CurrentGroupedBeatmap!.Group)).ScreenSpaceDrawQuad.Centre);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("they are spread out again", () => !carousel.IsShuffling && spreadDifficulties().Count() == 2
                                                                                  && spreadDifficulties().Any(c => ((GroupedBeatmap)c.Item!.Model).Beatmap.Equals(selected) && c.Selected.Value));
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
            AddStep("turn the ring on", () => config.SetValue(OsuSetting.SongSelectRing, true));

            AddUntilStep("a pack per group, in the list's order", () => packs().Select(p => p.Group), () => Is.EqualTo(groupsInListOrder()));
            AddAssert("no tabs above the cards", () => carousel.GroupTabsShown, () => Is.False);
            AddUntilStep("the selection's pack is open, and only it", () => packs().Where(p => p.Expanded.Value).Select(p => p.Group),
                () => Is.EqualTo(new[] { selectedGroup }));
            AddUntilStep("only its mapsets are out", () => liveMapsetCards().All(c => selectedGroup.Equals(groupOf(c))));
            AddUntilStep("the label names it", () => label().ShownGroup, () => Is.EqualTo(selectedGroup));

            AddStep("click the open pack", () => clickPack(selectedGroup));
            AddUntilStep("every pack is closed", () => packs().Count() == 3 && packs().All(p => !p.Expanded.Value));
            AddUntilStep("no songs are out", () => liveMapsetCards().Any() || spreadDifficulties().Any(), () => Is.False);
            AddUntilStep("the pack is in the middle", () => Precision.AlmostEquals(pack(selectedGroup).X, carousel.DrawWidth / 2, 1));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));

            GroupDefinition other = null!;

            AddStep("click another pack", () =>
            {
                other = packs().First(p => !p.Group.Equals(selectedGroup)).Group;
                clickPack(other);
            });
            AddAssert("without a shuffle", () => carousel.IsShuffling, () => Is.False);
            AddUntilStep("its mapsets come out", () => liveMapsetCards().Any() && liveMapsetCards().All(c => other.Equals(groupOf(c))));
            AddAssert("only it is open", () => packs().Where(p => p.Expanded.Value).Select(p => p.Group), () => Is.EqualTo(new[] { other }));
            AddUntilStep("the label names it", () => label().ShownGroup, () => Is.EqualTo(other));

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("its first mapset is selected", () => carousel.CurrentGroupedBeatmap?.Group, () => Is.EqualTo(other));
            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("its pack is marked, in the middle", () => pack(other).KeyboardSelected.Value
                                                                   && Precision.AlmostEquals(pack(other).X, carousel.DrawWidth / 2, 1));
            AddAssert("the selection stayed", () => carousel.CurrentGroupedBeatmap?.Group, () => Is.EqualTo(other));

            AddStep("close it", () => clickPack(other));
            AddUntilStep("the edges of its first cards poke out from under it", () => pack(other).ChildrenOfType<PanelSetBackground>().Any()
                                                                                       && peekingCardsOut(pack(other)));
            AddUntilStep("its songs went back into it", () => liveMapsetCards().Any(), () => Is.False);

            AddStep("turn the ring off", () => config.SetValue(OsuSetting.SongSelectRing, false));
            AddUntilStep("no packs", () => packs().Any(), () => Is.False);
            AddUntilStep("tabs again", () => carousel.GroupTabsShown);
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
            return pack.ChildrenOfType<PanelSetBackground>().Any(p => p.Parent!.Parent!.Alpha > 0.9f && p.ScreenSpaceDrawQuad.TopRight.X > right + 5);
        }

        private void clickPack(GroupDefinition group)
        {
            var quad = pack(group).ScreenSpaceDrawQuad;
            InputManager.MoveMouseTo(quad.TopLeft + (quad.TopRight - quad.TopLeft) / 2 + new osuTK.Vector2(0, 30));
            InputManager.Click(MouseButton.Left);
        }

        [Test]
        public void TestNoTabsWithoutGrouping()
        {
            AddUntilStep("tabs shown", () => tabs().Any());
            AddStep("stop grouping", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
            AddUntilStep("no tabs", () => tabs().Any(), () => Is.False);
        }

        private IReadOnlyList<HandGroupTab> tabs() => carousel.ChildrenOfType<HandGroupTabs>().Single().Tabs;

        private IEnumerable<GroupDefinition> groupsInListOrder()
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupDefinition>();

        private IEnumerable<Guid> setsInGroup(GroupDefinition group)
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmapSet>().Where(s => group.Equals(s.Group)).Select(s => s.BeatmapSet.ID);

        private IEnumerable<HandCardMapset> liveMapsetCards() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null);

        private IEnumerable<HandCardDifficulty> spreadDifficulties() => carousel.ChildrenOfType<HandCardDifficulty>().Where(c => c.Item != null);

        private static GroupDefinition? groupOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).Group;
    }
}
