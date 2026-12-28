// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Music;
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
    public partial class TestSceneSongSelectHand : ScreenTestScene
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
                        // Online ones, whose menus have the most items.
                        var set = new BeatmapSetInfo { OnlineID = 100 + i };

                        foreach (string name in new[] { "Normal", "Hard" })
                        {
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"hand {i}", Artist = "test" })
                            {
                                DifficultyName = name,
                                OnlineID = 1000 + i * 10 + set.Beatmaps.Count,
                                BeatmapSet = set,
                            });
                        }

                        r.Add(set);
                        ourSets.Add(set.ID);
                    }
                });
            });

            AddStep("cards in a ring or a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
            AddStep("load song select", () => LoadScreen(songSelect = new StartRecordingSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards<HandCardMapset>().Count() == set_count - 1);
            AddUntilStep("its difficulties are spread out", () => spreadDifficulties().Length, () => Is.EqualTo(2));
            waitForHand();
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
        }

        [Test]
        public void TestF3OpensTheOptionsAndF6F3PlaysOrPauses()
        {
            bool optionsOpen() => this.ChildrenOfType<FooterButtonOptions.Popover>().Any(p => p.State.Value == Visibility.Visible);

            // As the game has, to play or pause on its keys.
            AddStep("handle the music keys", () => Add(new MusicKeyBindingHandler()));
            AddUntilStep("the music is playing", () => MusicController.IsPlaying);

            AddStep("press F3", () => InputManager.Key(Key.F3));
            AddUntilStep("the options are open", optionsOpen);
            AddAssert("the music still plays", () => MusicController.IsPlaying);

            AddStep("press F3 again", () => InputManager.Key(Key.F3));
            AddUntilStep("the options are closed", () => !optionsOpen());

            AddStep("press F3 with F6 held", () =>
            {
                InputManager.PressKey(Key.F6);
                InputManager.Key(Key.F3);
                InputManager.ReleaseKey(Key.F6);
            });
            AddUntilStep("the music is paused", () => !MusicController.IsPlaying);
            AddAssert("the options stayed shut", () => !optionsOpen());

            AddStep("close now playing", () => InputManager.Key(Key.F6));
            AddStep("press F3 with F6 held again", () =>
            {
                InputManager.PressKey(Key.F6);
                InputManager.Key(Key.F3);
                InputManager.ReleaseKey(Key.F6);
            });
            AddUntilStep("the music plays again", () => MusicController.IsPlaying);
        }

        [Test]
        public void TestSelectingAMapsetSpreadsItOutAndGathersTheOneBefore()
        {
            Guid before = Guid.Empty;
            Guid target = Guid.Empty;

            AddAssert("the selected mapset's difficulties are in the hand", () => spreadDifficulties().Select(setOf).Distinct(), () => Is.EqualTo(new[] { selectedSet }));
            AddAssert("so is every other mapset", () => liveCards<HandCardMapset>().Select(setOf), () => Is.EquivalentTo(ourSets.Except(new[] { selectedSet })));

            AddStep("click another mapset", () =>
            {
                before = selectedSet;

                var card = nearestMapset();
                target = setOf(card);
                click(card);
            });

            AddAssert("it is selected", () => selectedSet, () => Is.EqualTo(target));
            AddUntilStep("only its difficulties are in the hand", () => spreadDifficulties().Length == 2 && spreadDifficulties().All(c => setOf(c) == target));
            AddUntilStep("every other mapset is, the one before with them", () => liveCards<HandCardMapset>().Select(setOf), () => Is.EquivalentTo(ourSets.Except(new[] { target })));
            AddAssert("that was not the one selected now", () => before, () => Is.Not.EqualTo(target));
            AddAssert("nothing was started", () => songSelect.Started, () => Is.Null);

            waitForHand();
            AddAssert("no card is left over", () => carousel.ChildrenOfType<HandCard>().Where(c => c.IsPresent && c.Item == null && c.Parent != null && c.IsInUse), () => Is.Empty);
        }

        [Test]
        public void TestDifficultiesLieAsFarApartAsMapsets()
        {
            foreach (int selected in new[] { 0, 1 })
            {
                AddStep($"select difficulty {selected}", () => carousel.CurrentBeatmap = beatmapOf(spreadDifficulties()[selected]));
                waitForHand();

                AddAssert("every card is one slot from the next", () => handInOrder().SkipLast(1).Select(distanceToNext), () => Is.All.EqualTo(HandGeometry.SLOT_LENGTH).Within(1));
            }
        }

        /// <summary>
        /// The hand stays where it is when another of the difficulties is selected, so that one is still under the mouse.
        /// </summary>
        [TestCase(0, 1)]
        [TestCase(1, 0)]
        public void TestClickingADifficultySelectsItAndAgainStartsIt(int from, int to)
        {
            BeatmapInfo target = null!;
            float xBefore = 0;

            AddStep($"select difficulty {from}", () => carousel.CurrentBeatmap = beatmapOf(spreadDifficulties()[from]));
            waitForHand();

            AddStep($"click difficulty {to}", () =>
            {
                xBefore = spreadDifficulties()[0].X;
                target = beatmapOf(spreadDifficulties()[to]);
                clickAt(spreadDifficulties()[to], HandGeometry.CARD_WIDTH / 2);
            });
            AddAssert("it is selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(target));
            AddAssert("it is not started", () => songSelect.Started, () => Is.Null);

            waitForHand();
            AddAssert("the hand did not turn", () => spreadDifficulties()[0].X, () => Is.EqualTo(xBefore).Within(0.01f));
            AddAssert("the mouse is still on it", () => spreadDifficulties()[to].IsHovered);

            AddStep("click again", () => InputManager.Click(MouseButton.Left));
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

        /// <summary>
        /// The game switches to a clicked map a moment after the click, and leaving sooner does not lose it.
        /// </summary>
        [Test]
        public void TestBackRightAfterAClickStillSwitchesToTheMapset()
        {
            Guid target = Guid.Empty;

            AddUntilStep("the selected mapset is the game's", () => Beatmap.Value.BeatmapSetInfo.ID, () => Is.EqualTo(selectedSet));
            AddStep("click another mapset and press back at once", () =>
            {
                var card = nearestMapset();
                target = setOf(card);
                click(card);
                InputManager.Key(Key.Escape);
            });
            AddUntilStep("song select is left", () => songSelect.IsCurrentScreen(), () => Is.False);
            AddAssert("the clicked mapset is the game's", () => Beatmap.Value.BeatmapSetInfo.ID, () => Is.EqualTo(target));
        }

        [Test]
        public void TestRightClickMenuOfADifficultyHasItsMapsetToo()
        {
            AddAssert("everything that can be done with the difficulty", () =>
            {
                var card = spreadDifficulties()[0];
                return songSelect.GetForwardActions(beatmapOf(card)).Select(i => i.Text.Value.ToString()).Except(card.ContextMenuItems.Select(i => i.Text.Value.ToString()));
            }, () => Is.Empty);
            AddAssert("and deleting the mapset", () => spreadDifficulties()[0].ContextMenuItems.Last().Text.Value.ToString(), () => Is.EqualTo(CommonStrings.DeleteWithConfirmation.ToString()));
        }

        [Test]
        public void TestRightClickMenuOfADifficultyDoesNotScroll()
        {
            OsuContextMenu menu() => songSelect.ChildrenOfType<OsuContextMenu>().Single(m => m.State == MenuState.Open);

            AddStep("right click a difficulty", () =>
            {
                InputManager.MoveMouseTo(spreadDifficulties()[0].ToScreenSpace(new Vector2(30, 60)));
                InputManager.Click(MouseButton.Right);
            });
            AddUntilStep("the menu is open, and a long one", () => menu().ChildrenOfType<OsuScrollContainer>().First().ScrollContent.DrawHeight, () => Is.GreaterThan(250));
            AddUntilStep("all of it shows", () => menu().DrawHeight, () => Is.EqualTo(menu().ChildrenOfType<OsuScrollContainer>().First().ScrollContent.DrawHeight).Within(0.5f));
            AddAssert("on the screen", () => songSelect.ScreenSpaceDrawQuad.AABBFloat.Contains(menu().ScreenSpaceDrawQuad.TopLeft)
                                             && songSelect.ScreenSpaceDrawQuad.AABBFloat.Contains(menu().ScreenSpaceDrawQuad.BottomRight));
        }

        /// <summary>
        /// A hand that does not reach across the screen has nothing to turn to: it lies in the middle of it.
        /// </summary>
        [Test]
        public void TestAHandThatFitsStaysInTheMiddle()
        {
            float[] before = [];

            waitForHand();
            AddAssert("as far from the one side as from the other", () => handInOrder()[0].X, () => Is.EqualTo(carousel.DrawWidth - handInOrder()[^1].X - lastStackWidth() / 2).Within(lastStackWidth() / 2 + 1));
            AddStep("turn the wheel over it", () =>
            {
                before = handInOrder().Select(c => c.X).ToArray();
                InputManager.MoveMouseTo(spreadDifficulties()[0].ToScreenSpace(new Vector2(30, 60)));
                InputManager.ScrollVerticalBy(-2);
            });
            AddWaitStep("give it time to turn", 5);
            AddUntilStep("it goes back if it did", () => handInOrder().Select(c => c.X), () => Is.EqualTo(before).Within(0.5f));

            float lastStackWidth() => handInOrder()[^1] is HandCardMapset mapset ? HandGeometry.StackWidth(mapset.StackSize) : 0;
        }

        [Test]
        public void TestUpAndDownGoThroughTheDifficultiesAndOnToTheMapsets()
        {
            AddStep("select the first difficulty of a mapset that has another right of it", () =>
            {
                var order = carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmap>().ToArray();
                carousel.CurrentBeatmap = order[0].Beatmap;
            });
            AddUntilStep("it is spread out", () => spreadDifficulties().Length == 2 && beatmapOf(spreadDifficulties()[0]).Equals(carousel.CurrentBeatmap));

            AddStep("press down", () => InputManager.Key(Key.Down));
            AddUntilStep("the next difficulty is selected", () => spreadDifficulties()[1].Selected.Value && beatmapOf(spreadDifficulties()[1]).Equals(carousel.CurrentBeatmap));

            AddStep("press down", () => InputManager.Key(Key.Down));
            AddUntilStep("the mapset after it is highlighted", () => handInOrder()[2] is HandCardMapset { KeyboardSelected.Value: true });
            AddAssert("the selection did not change", () => spreadDifficulties()[1].Selected.Value);

            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("that one is spread out", () => spreadDifficulties().Length == 2 && handInOrder()[0] is HandCardMapset && handInOrder()[1] is HandCardDifficulty);
            AddAssert("nothing was started", () => songSelect.Started, () => Is.Null);
        }

        [Test]
        public void TestLeftAndRightSelectTheNeighbouringMapset()
        {
            Guid[] order = Array.Empty<Guid>();
            Guid before = Guid.Empty;

            AddStep("remember the order", () =>
            {
                order = carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmapSet>().Select(s => s.BeatmapSet.ID).ToArray();
                before = selectedSet;
            });
            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the mapset after it is selected", () => selectedSet, () => Is.EqualTo(order[(Array.IndexOf(order, before) + 1) % order.Length]));
            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("the one from before is again", () => selectedSet, () => Is.EqualTo(before));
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

        private IEnumerable<T> liveCards<T>() where T : HandCard
            => carousel.ChildrenOfType<T>().Where(c => c.Item != null);

        private HandCard[] handInOrder() => liveCards<HandCard>().OrderBy(c => c.Item!.CarouselYPosition).ToArray();

        private HandCardDifficulty[] spreadDifficulties() => handInOrder().OfType<HandCardDifficulty>().ToArray();

        private float handMiddle => carousel.DrawWidth / 2;

        private Guid selectedSet => carousel.CurrentBeatmap!.BeatmapSet!.ID;

        private HandCardMapset nearestMapset() => liveCards<HandCardMapset>().OrderBy(c => Math.Abs(c.X - handMiddle)).First();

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
