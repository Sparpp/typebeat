// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Select.Filter;
using typebeat.Game.Tests.Visual;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The classic song select's list of panels.
    /// </summary>
    [TestFixture]
    public partial class TestSceneClassicSongSelectList : ScreenTestScene
    {
        private const int set_count = 4;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private Classic.SoloSongSelect songSelect = null!;

        private bool added;

        private Classic.BeatmapCarousel carousel => songSelect.ChildrenOfType<Classic.BeatmapCarousel>().Single();

        [BackgroundDependencyLoader]
        private void load() => Add(beatmapStore);

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("add mapsets of two difficulties", () => realm.Write(r =>
            {
                if (added)
                    return;

                added = true;

                var ruleset = r.Find<RulesetInfo>("typebeat")!;

                for (int i = 0; i < set_count; i++)
                {
                    var set = new BeatmapSetInfo();

                    foreach (string name in new[] { "Normal", "Hard" })
                    {
                        set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"list {i}", Artist = "test" })
                        {
                            DifficultyName = name,
                            MD5Hash = $"{i} {name}",
                            BeatmapSet = set,
                        });
                    }

                    r.Add(set);
                }
            }));

            openSongSelect(GroupMode.None);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("stop grouping", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
        }

        [Test]
        public void TestLeavingRightAfterASelectionStillSwitchesToIt()
        {
            BeatmapInfo target = null!;

            AddUntilStep("the selected map is the game's", () => Beatmap.Value.BeatmapInfo, () => Is.EqualTo(carousel.CurrentBeatmap));
            AddStep("select another mapset and leave at once", () =>
            {
                carousel.NextRandom();
                target = carousel.CurrentBeatmap!;
                songSelect.Exit();
            });
            AddAssert("that one is the game's", () => Beatmap.Value.BeatmapInfo, () => Is.EqualTo(target));
        }

        [Test]
        public void TestRewindingPassesOverHiddenSongs()
        {
            BeatmapInfo start = null!;
            BeatmapInfo second = null!;

            AddStep("remember selection", () => start = carousel.CurrentBeatmap!);
            AddAssert("random picks a mapset", () => carousel.NextRandom());
            AddUntilStep("the selection moved", () => carousel.CurrentBeatmap?.Equals(start), () => Is.False);
            AddStep("remember it", () => second = carousel.CurrentBeatmap!);
            AddAssert("random picks another", () => carousel.NextRandom());
            AddUntilStep("the selection moved again", () => carousel.CurrentBeatmap?.Equals(second), () => Is.False);

            AddStep("search the one between away", () => songSelect.ChildrenOfType<Classic.FilterControl>().Single().Search($"title!=\"{second.Metadata.Title}\""));
            AddUntilStep("it is not in the list", () => panels().Length, () => Is.EqualTo(set_count - 1));

            AddAssert("rewind once", () => carousel.PreviousRandom());
            AddUntilStep("back at the start", () => carousel.CurrentBeatmap, () => Is.EqualTo(start));
        }

        /// <summary>
        /// The panel stays the same one when its mapset changes, its difficulties' dots with it.
        /// </summary>
        [Test]
        public void TestTheDotsFollowAChangeOfTheMapset()
        {
            Guid added = Guid.Empty;
            Guid changed = Guid.Empty;

            AddStep("remember a panel", () => changed = setOf(panels().First()));
            AddUntilStep("a dot for each of its two difficulties", dots, () => Is.EqualTo(2));

            AddStep("add a third", () => realm.Write(r =>
            {
                var set = r.Find<BeatmapSetInfo>(changed)!;
                var beatmap = new BeatmapInfo(r.Find<RulesetInfo>("typebeat")!, new BeatmapDifficulty(), new BeatmapMetadata { Title = set.Metadata.Title, Artist = "test" })
                {
                    DifficultyName = "Third",
                    BeatmapSet = set,
                };
                set.Beatmaps.Add(beatmap);
                added = beatmap.ID;
            }));
            AddUntilStep("three dots", dots, () => Is.EqualTo(3));

            AddStep("delete it", () => realm.Write(r =>
            {
                var set = r.Find<BeatmapSetInfo>(changed)!;
                var beatmap = set.Beatmaps.Single(b => b.ID == added);
                set.Beatmaps.Remove(beatmap);
                r.Remove(beatmap);
            }));
            AddUntilStep("two again", dots, () => Is.EqualTo(2));

            int dots() => panels().Single(p => setOf(p) == changed).ChildrenOfType<Classic.PanelBeatmapSet.SpreadDisplay>().Single().ChildrenOfType<Circle>().Count();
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
        public void TestALongGroupNameEndsAtItsCount()
        {
            AddStep("a collection with a long name", () => realm.Write(r => r.Add(new BeatmapCollection(string.Concat(Enumerable.Repeat("long name ", 12)), new List<string> { "0 Normal" }))));
            openSongSelect(GroupMode.Collections);

            AddUntilStep("its name is cut short", () => title()?.IsTruncated == true);
            AddAssert("before the count", () => title()!.ScreenSpaceDrawQuad.TopRight.X, () => Is.LessThanOrEqualTo(count().ScreenSpaceDrawQuad.TopLeft.X));
            AddAssert("a short name is all there", () => carousel.ChildrenOfType<Classic.PanelGroup>().SelectMany(p => p.ChildrenOfType<OsuSpriteText>()).All(t => t == title() || !t.IsTruncated));

            AddStep("delete the collection", () => realm.Write(r => r.RemoveAll<BeatmapCollection>()));

            Classic.PanelGroup? panel() => carousel.ChildrenOfType<Classic.PanelGroup>().SingleOrDefault(p => p.Item?.Model is GroupDefinition g && g.Title.ToString().StartsWith("long name", StringComparison.Ordinal));
            OsuSpriteText? title() => panel()?.ChildrenOfType<OsuSpriteText>().First();
            Drawable count() => panel()!.ChildrenOfType<OsuSpriteText>().Last().Parent!;
        }

        private void openSongSelect(GroupMode grouping)
        {
            AddStep("load song select", () =>
            {
                config.SetValue(OsuSetting.SongSelectGroupMode, grouping);
                LoadScreen(songSelect = new Classic.SoloSongSelect());
            });
            AddUntilStep("the list is there with a selection", () => songSelect.IsLoaded && carousel.CurrentBeatmap != null && panels().Any());
        }

        private Classic.PanelBeatmapSet[] panels() => carousel.ChildrenOfType<Classic.PanelBeatmapSet>().Where(p => p.Item != null).ToArray();

        private static Guid setOf(Classic.PanelBeatmapSet panel) => ((GroupedBeatmapSet)panel.Item!.Model).BeatmapSet.ID;
    }
}
