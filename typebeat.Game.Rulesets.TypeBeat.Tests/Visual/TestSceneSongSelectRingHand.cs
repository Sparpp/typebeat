// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Models;
using typebeat.Game.Scoring;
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
    public partial class TestSceneSongSelectRingHand : ScreenTestScene
    {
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

            AddStep("cards in a ring or a row", () => config.SetValue(OsuSetting.SongSelectRing, true));
            AddStep("load song select", () => LoadScreen(songSelect = new StartRecordingSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards<HandCardMapset>().Count() == set_count);
            AddUntilStep("its difficulties stand behind it", () => tops().Length, () => Is.EqualTo(2));
            waitForHand();
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
        }

        [Test]
        public void TestSelectingAMapsetKeepsItOneCardWithItsDifficultiesBehind()
        {
            Guid before = Guid.Empty;
            Guid target = Guid.Empty;

            AddAssert("the selected mapset's difficulties stand behind it", () => tops().Select(t => t.Beatmap.BeatmapSet!.ID).Distinct(), () => Is.EqualTo(new[] { selectedSet }));
            AddAssert("every mapset is one card, the selected one too", () => liveCards<HandCardMapset>().Select(setOf), () => Is.EquivalentTo(ourSets));
            AddAssert("no difficulty has a card of its own", () => liveCards<HandCardDifficulty>(), () => Is.Empty);

            AddStep("click another mapset", () =>
            {
                before = selectedSet;

                var card = nearestMapset();
                target = setOf(card);
                click(card);
            });

            AddAssert("it is selected", () => selectedSet, () => Is.EqualTo(target));
            AddUntilStep("only its difficulties stand behind", () => tops().Length == 2 && tops().All(t => t.Beatmap.BeatmapSet!.ID == target));
            AddUntilStep("every mapset is still one card", () => liveCards<HandCardMapset>().Select(setOf), () => Is.EquivalentTo(ourSets));
            AddUntilStep("it is in the middle", () => liveCards<HandCardMapset>().Single(c => setOf(c) == target).X, () => Is.EqualTo(handMiddle).Within(1));
            AddAssert("that was not the one selected now", () => before, () => Is.Not.EqualTo(target));
            AddAssert("nothing was started", () => songSelect.Started, () => Is.Null);

            waitForHand();
            AddAssert("no card is left over", () => carousel.ChildrenOfType<HandCard>().Where(c => c.IsPresent && c.Item == null && c.Parent != null && c.IsInUse), () => Is.Empty);
        }

        /// <summary>
        /// A click on the top of another of the difficulties selects it, turning the second ring to bring it to the front; a click on
        /// the mapset's card then starts it.
        /// </summary>
        [TestCase(0, 1)]
        [TestCase(1, 0)]
        public void TestClickingADifficultySelectsItAndTheMapsetStartsIt(int from, int to)
        {
            BeatmapInfo target = null!;

            AddStep($"select difficulty {from}", () => carousel.CurrentBeatmap = tops()[from].Beatmap);
            waitForHand();

            AddStep($"click the top of difficulty {to}", () =>
            {
                target = tops()[to].Beatmap;
                var quad = tops()[to].ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(new osuTK.Vector2(quad.Centre.X, quad.TopLeft.Y + 12));
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("it is selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(target));
            AddAssert("it is not started", () => songSelect.Started, () => Is.Null);

            AddUntilStep("it is at the front", () => tops().Single(t => t.Beatmap.Equals(target)).X, () => Is.EqualTo(handMiddle).Within(1));
            waitForHand();

            AddStep("click the mapset's card", () => clickAt(liveCards<HandCardMapset>().Single(c => setOf(c) == selectedSet), HandGeometry.CARD_WIDTH / 2));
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
                var top = tops()[0];
                return songSelect.GetForwardActions(top.Beatmap).Select(i => i.Text.Value.ToString()).Except(top.ContextMenuItems.Select(i => i.Text.Value.ToString()));
            }, () => Is.Empty);
            AddAssert("and deleting the mapset", () => tops()[0].ContextMenuItems.Last().Text.Value.ToString(), () => Is.EqualTo(CommonStrings.DeleteWithConfirmation.ToString()));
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

            AddStep("search the one between away", () => search($"title!=\"{second.Metadata.Title}\""));
            AddUntilStep("it is not in the list", () => liveCards<HandCardMapset>().Count(), () => Is.EqualTo(set_count - 1));

            AddAssert("rewind once", () => carousel.PreviousRandom());
            AddUntilStep("back at the start", () => carousel.CurrentBeatmap, () => Is.EqualTo(start));
        }

        [Test]
        public void TestRewindingWithEverySongHiddenForgetsNothing()
        {
            BeatmapInfo start = null!;

            AddStep("remember selection", () => start = carousel.CurrentBeatmap!);
            AddAssert("random picks a mapset", () => carousel.NextRandom());
            AddUntilStep("the selection moved", () => carousel.CurrentBeatmap?.Equals(start), () => Is.False);

            AddStep("search the start away", () => search($"title!=\"{start.Metadata.Title}\""));
            AddUntilStep("it is not in the list", () => liveCards<HandCardMapset>().Count(), () => Is.EqualTo(set_count - 1));
            AddAssert("nothing to rewind to", () => carousel.PreviousRandom(), () => Is.False);

            AddStep("clear the search", () => search(string.Empty));
            AddUntilStep("every song is back", () => liveCards<HandCardMapset>().Count(), () => Is.EqualTo(set_count));
            AddAssert("rewind", () => carousel.PreviousRandom());
            AddUntilStep("back at the start", () => carousel.CurrentBeatmap, () => Is.EqualTo(start));
        }

        /// <summary>
        /// The card stays the same one when its map is edited, but not the rank: that was got on the map before the edit.
        /// </summary>
        [Test]
        public void TestTheRankIsThatOfTheEditedMap()
        {
            AddStep("a score on the selected difficulty", () =>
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

            bool rankShown() => liveCards<HandCardMapset>().Single(c => c.Selected.Value).ChildrenOfType<PanelLocalRankDisplay>().Single().HasRank;
        }

        private void search(string text) => songSelect.ChildrenOfType<FilterControl>().Single().Search(text);

        /// <summary>
        /// The card stays the same one when its mapset changes, its difficulties' dots with it.
        /// </summary>
        [Test]
        public void TestTheDotsFollowAChangeOfTheMapset()
        {
            Guid added = Guid.Empty;
            Guid changed = Guid.Empty;
            HandCardMapset? card = null;

            AddStep("remember a card", () =>
            {
                card = nearestMapset();
                changed = setOf(card);
            });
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
            AddAssert("it was one card all along", () => card!.Item != null && setOf(card) == changed);

            int dots() => liveCards<HandCardMapset>().Single(c => setOf(c) == changed).ChildrenOfType<HandCardMapset.SpreadDisplay>().Single().ChildrenOfType<Circle>().Count();
        }

        private IEnumerable<T> liveCards<T>() where T : HandCard
            => carousel.ChildrenOfType<T>().Where(c => c.Item != null);

        private HandCard[] handInOrder() => liveCards<HandCard>().OrderBy(c => c.Item!.CarouselYPosition).ToArray();

        /// <summary>
        /// The tops of the selected mapset's difficulties in the second ring, in the carousel's order.
        /// </summary>
        private HandDifficultyTab[] tops()
            => carousel.ChildrenOfType<HandDifficultyTab>().OrderBy(t => carousel.GetCarouselItems()!.ToList().IndexOf(t.DifficultyItem)).ToArray();

        private float handMiddle => carousel.DrawWidth / 2;

        private Guid selectedSet => carousel.CurrentBeatmap!.BeatmapSet!.ID;

        private HandCardMapset nearestMapset() => liveCards<HandCardMapset>().Where(c => !c.Selected.Value).OrderBy(c => Math.Abs(c.X - handMiddle)).First();

        private static Guid setOf(HandCard card) => card.Item!.Model is GroupedBeatmapSet set ? set.BeatmapSet.ID : beatmapOf(card).BeatmapSet!.ID;

        private static BeatmapInfo beatmapOf(HandCard card) => ((GroupedBeatmap)card.Item!.Model).Beatmap;

        /// <summary>
        /// How far along the row the next card to the right is, from the middle of one to the middle of the other.
        /// </summary>
        private float distanceToNext(HandCard card)
        {
            var cards = handInOrder();
            return cards[Array.IndexOf(cards, card) + 1].X - card.X;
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
