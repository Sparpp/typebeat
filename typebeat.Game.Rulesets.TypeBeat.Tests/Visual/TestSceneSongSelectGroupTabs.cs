// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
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
            AddStep("stop grouping", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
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
        public void TestClickingTheLitTabShowsEveryGroup()
        {
            BeatmapInfo? selected = null;

            AddStep("remember selection", () => selected = carousel.CurrentBeatmap);
            AddStep("click the lit tab", () => click(tabs().Single(t => t.Highlighted)));

            AddAssert("no tab is lit", () => tabs().Any(t => t.Highlighted), () => Is.False);
            AddUntilStep("every group's mapsets are in the hand", () => !carousel.IsShuffling && everyMapsetShown());
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));
            AddAssert("its difficulties are still spread out", () => spreadDifficulties().Count(), () => Is.EqualTo(2));

            AddStep("select the next mapset", () => InputManager.Key(Key.Right));
            AddUntilStep("the selection moved", () => carousel.CurrentBeatmap, () => Is.Not.EqualTo(selected));
            AddWaitStep("wait", 10);
            AddAssert("still no tab lit", () => tabs().Any(t => t.Highlighted), () => Is.False);
            AddAssert("still every group", () => !carousel.IsShuffling && everyMapsetShown());

            GroupDefinition target = null!;

            AddStep("click a tab", () =>
            {
                var tab = tabs().Last();
                target = tab.Group;
                click(tab);
            });
            AddAssert("it is lit", () => tabs().Where(t => t.Highlighted).Select(t => t.Group), () => Is.EqualTo(new[] { target }));
            AddUntilStep("only its group is dealt", () => !carousel.IsShuffling && liveMapsetCards().Any() && liveMapsetCards().All(c => target.Equals(groupOf(c))));
        }

        /// <summary>
        /// Every mapset of every group has a card in the hand, but for the selected one, whose difficulties lie spread out instead.
        /// </summary>
        private bool everyMapsetShown() => carousel.GetCarouselItems()!.Where(i => i.Model is GroupedBeatmapSet)
                                                   .All(i => i.IsVisible || i.Model as GroupedBeatmapSet == carousel.SpreadBeatmapSet);

        private void click(HandGroupTab tab)
        {
            InputManager.MoveMouseTo(tab.ScreenSpaceDrawQuad.Centre);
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
