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
using typebeat.Game.Models;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A mapset of a single map has no difficulties to spread out: it stays one card when selected, and the next click on it starts the map.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHandSingleMap : ScreenTestScene
    {
        /// <summary>
        /// Whether the cards stand in a ring rather than a row.
        /// </summary>
        protected virtual bool Ring => false;

        private const int set_count = 4;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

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

            AddStep("add mapsets of a single map", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;

                    for (int i = 0; i < set_count; i++)
                    {
                        var set = new BeatmapSetInfo();

                        set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"single {i}", Artist = "test" })
                        {
                            DifficultyName = "Only",
                            BeatmapSet = set,
                        });

                        r.Add(set);
                        ourSets.Add(set.ID);
                    }
                });
            });

            AddStep("cards in a ring or a row", () => config.SetValue(OsuSetting.SongSelectRing, Ring));
            AddStep("load song select", () => LoadScreen(songSelect = new StartRecordingSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards().Count() == set_count);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
        }

        [Test]
        public void TestSecondClickStartsTheMap()
        {
            Guid target = Guid.Empty;

            AddStep("click an unselected mapset", () =>
            {
                var card = liveCards().Where(c => !c.Selected.Value).OrderBy(c => Math.Abs(c.X - carousel.DrawWidth / 2)).First();
                target = setOf(card);
                click(card);
            });

            AddAssert("it is selected", () => carousel.CurrentBeatmap?.BeatmapSet?.ID, () => Is.EqualTo(target));
            AddWaitStep("give the hand time to react", 10);
            AddAssert("nothing started yet", () => songSelect.Started, () => Is.Null);

            AddUntilStep("its card has risen", () => risenCard() is HandCardMapset card && setOf(card) == target);
            AddStep("click it again", () => click(risenCard()!));

            AddUntilStep("its map is started", () => songSelect.Started?.BeatmapSet?.ID == target);
            AddAssert("no difficulties were spread out", () => carousel.ChildrenOfType<HandCardDifficulty>().Count(c => c.Item != null), () => Is.Zero);
        }

        [Test]
        public void TestEnterOnSelectedStartsTheMap()
        {
            AddUntilStep("the selected card has risen", () => risenCard() != null);
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("the selected map is started", () => songSelect.Started != null && songSelect.Started.Equals(carousel.CurrentBeatmap));
            AddAssert("no difficulties were spread out", () => carousel.SpreadBeatmapSet, () => Is.Null);
        }

        /// <summary>
        /// Nor is there one to show the map's star rating, so the mapset card shows it, but only while the mapset is selected.
        /// </summary>
        [Test]
        public void TestSelectedCardShowsTheStarRating()
        {
            foreach (string which in new[] { "first", "another" })
            {
                AddUntilStep($"only the {which} selected card shows its star rating", () => liveCards().All(c => starRatingShown(c) == c.Selected.Value)
                                                                                     && liveCards().Count(c => c.Selected.Value) == 1);
                AddStep("select another", () => carousel.CurrentBeatmap = ((GroupedBeatmapSet)liveCards().First(c => !c.Selected.Value).Item!.Model).BeatmapSet.Beatmaps.Single());
            }

            AddUntilStep("the one selected last shows it", () => liveCards().All(c => starRatingShown(c) == c.Selected.Value));

            static bool starRatingShown(HandCardMapset card) => card.ChildrenOfType<HandCardStarRating>().Single().Parent!.Alpha > 0.5f;
        }

        /// <summary>
        /// There is no difficulty card to right click for such a map, so its mapset card has what can be done with the map itself.
        /// </summary>
        [Test]
        public void TestRightClickMenuHasTheMapsOwnActions()
        {
            AddUntilStep("the selected card has risen", () => risenCard() != null);
            AddAssert("everything a difficulty's card has", () =>
            {
                var menu = risenCard()!.ContextMenuItems.Select(i => i.Text.Value.ToString()).ToArray();
                return songSelect.GetForwardActions(carousel.CurrentBeatmap!).Select(i => i.Text.Value.ToString()).Except(menu).ToArray();
            }, () => Is.Empty);
            AddAssert("editing is there", () => risenCard()!.ContextMenuItems.Any(i => i.Text.Value.ToString() == "Edit"));
        }

        /// <summary>
        /// The card stays the same one when its map is edited, but not the rank: that was got on the map before the edit.
        /// </summary>
        [Test]
        public void TestTheRankIsThatOfTheEditedMap()
        {
            AddStep("a score on the selected map", () =>
            {
                edit("before the edit");
                addScore("before the edit");
            });
            AddUntilStep("its rank is on the card", rankShown);

            AddStep("edit it", () => edit("after the edit"));
            AddUntilStep("no rank", rankShown, () => Is.False);

            AddStep("a score on the edited one", () => addScore("after the edit"));
            AddUntilStep("its rank is on the card", rankShown);

            void edit(string hash) => realm.Write(r => r.Find<BeatmapInfo>(carousel.CurrentBeatmap!.ID)!.Hash = hash);

            void addScore(string hash) => realm.Write(r =>
            {
                var beatmap = r.Find<BeatmapInfo>(carousel.CurrentBeatmap!.ID)!;
                r.Add(new ScoreInfo(beatmap, beatmap.Ruleset, new RealmUser { Username = "player" }) { TotalScore = 1000, BeatmapHash = hash });
            });

            bool rankShown() => liveCards().Single(c => c.Selected.Value).ChildrenOfType<PanelLocalRankDisplay>().Single().HasRank;
        }

        private IEnumerable<HandCardMapset> liveCards() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null);

        private HandCardMapset? risenCard() => liveCards().SingleOrDefault(c => c.Selected.Value && Math.Abs(c.Lift - HandGeometry.SELECTED_LIFT) < 0.5f);

        private static Guid setOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.ID;

        private void click(HandCard card)
        {
            InputManager.MoveMouseTo(card.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH / 2, 60)));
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
