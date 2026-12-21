// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Overlays.Music;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK.Input;
using MouseButton = osuTK.Input.MouseButton;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's experimental ring of cards (<see cref="OsuSetting.SongSelectRing"/>): the selected card is always the one at the
    /// front, in the middle, and the rest go round behind it.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectRing : ScreenTestScene
    {
        private const int set_count = 10;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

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
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"ring {i}", Artist = "test" })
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

            AddStep("turn the ring on", () => config.SetValue(OsuSetting.SongSelectRing, true));
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddStep("no mods", () => SelectedMods.Value = System.Array.Empty<typebeat.Game.Rulesets.Mods.Mod>());
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards().Count() > 4);
            waitForHand();
        }

        [TearDownSteps]
        public void TearDownSteps() => AddStep("turn the ring off", () =>
        {
            config.SetValue(OsuSetting.SongSelectRing, false);
            config.SetValue(OsuSetting.SongSelectRingDifficultiesBehind, false);
        });

        [Test]
        public void TestWedgesComeInFromTheSides()
        {
            AddUntilStep("all four are in", () => wedges().Count(w => w.Shown), () => Is.EqualTo(4));

            AddAssert("back and mods above it on the left", () =>
                wedge<HandWedgeBack>().Entry == HandWedgeEntry.Left && wedge<HandWedgeMods>().Entry == HandWedgeEntry.Left
                                                                    && isAbove(wedge<HandWedgeMods>(), wedge<HandWedgeBack>()));
            AddAssert("random and options above it on the right", () =>
                wedge<HandWedgeRandom>().Entry == HandWedgeEntry.Right && wedge<HandWedgeOptions>().Entry == HandWedgeEntry.Right
                                                                       && isAbove(wedge<HandWedgeOptions>(), wedge<HandWedgeRandom>()));
            AddAssert("back and random stand on the bottom of the screen", () =>
            {
                var screen = songSelect.ScreenSpaceDrawQuad;
                return Precision.AlmostEquals(wedge<HandWedgeBack>().ScreenSpaceDrawQuad.BottomLeft.Y, screen.BottomLeft.Y, 1)
                       && Precision.AlmostEquals(wedge<HandWedgeRandom>().ScreenSpaceDrawQuad.BottomLeft.Y, screen.BottomLeft.Y, 1);
            });

            AddStep("click options", () =>
            {
                InputManager.MoveMouseTo(wedge<HandWedgeOptions>());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the options are open", () => this.ChildrenOfType<HandWedgeOptions.OptionsPopover>().Any(p => p.State.Value == Visibility.Visible));
        }

        [Test]
        public void TestF3OpensTheOptionsAndF6F3PlaysOrPauses()
        {
            bool optionsOpen() => this.ChildrenOfType<HandWedgeOptions.OptionsPopover>().Any(p => p.State.Value == Visibility.Visible);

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

        private T wedge<T>() where T : HandWedge => this.ChildrenOfType<T>().Single();

        private static bool isAbove(Drawable upper, Drawable lower) => upper.ScreenSpaceDrawQuad.BottomLeft.Y <= lower.ScreenSpaceDrawQuad.TopLeft.Y;

        [Test]
        public void TestTheSelectedCardIsAlwaysInTheMiddle()
        {
            selectedIsInTheMiddle();

            AddStep("select the next mapset", () => InputManager.Key(Key.Right));
            waitForHand();
            selectedIsInTheMiddle();

            AddStep("select its other difficulty", () => InputManager.Key(Key.Down));
            waitForHand();
            selectedIsInTheMiddle();

            AddStep("highlight the mapset after it", () => InputManager.Key(Key.Down));
            waitForHand();
            selectedIsInTheMiddle();

            AddStep("select two mapsets back", () =>
            {
                InputManager.Key(Key.Left);
                InputManager.Key(Key.Left);
            });
            waitForHand();
            selectedIsInTheMiddle();
        }

        /// <summary>
        /// Left and right turn the ring by one card: through the difficulties of the selected mapset, then into the next mapset at the
        /// end nearer to where the selection was, so the ring never jumps across a mapset.
        /// </summary>
        [Test]
        public void TestLeftAndRightTurnTheRingByOneCard()
        {
            AddStep("select the first difficulty of a mapset", () => carousel.CurrentBeatmap = difficultiesInOrder()[2]);
            waitForHand();

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the next difficulty of the same mapset is selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[3]));

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the next mapset is entered at its first difficulty", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[4]));
            waitForHand();
            selectedIsInTheMiddle();

            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("back to the mapset before, at its last difficulty", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[3]));

            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("its first difficulty", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[2]));

            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("the mapset before that, at its last difficulty", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[1]));
            waitForHand();
            selectedIsInTheMiddle();
        }

        [Test]
        public void TestTheWedgesStandBesideTheRing()
        {
            AddUntilStep("the wedges are in", () => wedges().All(w => w.Shown));
            AddUntilStep("the buttons above the hand are not", () => footerButtons().All(b => !b.IsPresent));

            AddAssert("mods is on the left of the ring and random on the right", () =>
            {
                var mods = this.ChildrenOfType<HandWedgeMods>().Single();
                var random = this.ChildrenOfType<HandWedgeRandom>().Single();
                var front = selectedCard();

                return mods.ScreenSpaceDrawQuad.Centre.X < front.ScreenSpaceDrawQuad.TopLeft.X
                       && random.ScreenSpaceDrawQuad.Centre.X > front.ScreenSpaceDrawQuad.TopRight.X;
            });

            AddUntilStep("they stand right at the sides of the screen", () => wedges().All(w =>
            {
                var screen = songSelect.ScreenSpaceDrawQuad;
                var quad = w.ScreenSpaceDrawQuad;
                float fromSide = w.Entry == HandWedgeEntry.Left ? quad.TopLeft.X - screen.TopLeft.X : screen.TopRight.X - quad.TopRight.X;

                return Math.Abs(fromSide) < 2;
            }));

            AddStep("turn the ring off", () => config.SetValue(OsuSetting.SongSelectRing, false));
            AddUntilStep("the wedges go", () => wedges().All(w => !w.Shown));
            AddUntilStep("the buttons are back", () => footerButtons().All(b => b.IsPresent));
        }

        [Test]
        public void TestTheModsWedgeOpensModSelect()
        {
            AddUntilStep("the wedges are in", () => wedges().All(w => w.Shown));
            AddStep("press the mods hotkey", () => InputManager.Key(Key.F1));
            AddUntilStep("mod select is open", () => this.ChildrenOfType<typebeat.Game.Overlays.Mods.ModSelectOverlay>().Single().State.Value == osu.Framework.Graphics.Containers.Visibility.Visible);
            AddUntilStep("the wedges make way", () => wedges().All(w => !w.Shown));
            AddUntilStep("its button is on the bar to close it", () => footerButtons().OfType<FooterButtonMods>().Single().IsPresent);
            AddStep("press the mods hotkey", () => InputManager.Key(Key.F1));
            AddUntilStep("mod select is closed", () => this.ChildrenOfType<typebeat.Game.Overlays.Mods.ModSelectOverlay>().Single().State.Value == osu.Framework.Graphics.Containers.Visibility.Hidden);
            AddUntilStep("the wedges are back", () => wedges().All(w => w.Shown));
        }

        private IEnumerable<HandWedge> wedges() => this.ChildrenOfType<HandWedge>();

        private IEnumerable<typebeat.Game.Screens.Footer.ScreenFooterButton> footerButtons()
            => this.ChildrenOfType<typebeat.Game.Screens.Footer.ScreenFooterButton>().Where(b => b is FooterButtonMods || b is FooterButtonRandom);

        private BeatmapInfo[] difficultiesInOrder()
            => carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupedBeatmap>().Select(g => g.Beatmap).ToArray();

        [Test]
        public void TestDifficultiesInASecondRingBehind()
        {
            AddStep("difficulties behind", () => config.SetValue(OsuSetting.SongSelectRingDifficultiesBehind, true));
            AddStep("select the first difficulty of a mapset", () => carousel.CurrentBeatmap = difficultiesInOrder()[4]);
            waitForHand();

            AddUntilStep("the mapset stays one card, in the middle", () => selectedCard() is HandCardMapset card
                                                                         && Precision.AlmostEquals(card.X, carousel.DrawWidth / 2, 1));
            AddAssert("its difficulties are not in the first ring", () => liveCards().OfType<HandCardDifficulty>().Count(), () => Is.Zero);
            AddUntilStep("they stand in the second, the selected one at the front", () =>
                tabs().Count() == 2 && tabs().Single(t => t.Selected).Beatmap.Equals(difficultiesInOrder()[4]) && frontTabIsSelected());
            AddUntilStep("the mapset's card shows the selected difficulty's stars", () => ((HandCardMapset)selectedCard()).ShownDifficulty,
                () => Is.EqualTo(difficultiesInOrder()[4]));
            AddAssert("they are drawn behind the front of the first ring, in front of its back", () =>
            {
                var cards = liveCards().ToArray();
                float front = cards.Where(c => c.Depth < HandGeometry.DIFFICULTY_RING_DEPTH - 1).Max(c => c.Depth);
                float back = cards.Where(c => c.Depth > HandGeometry.DIFFICULTY_RING_DEPTH + 1).Select(c => c.Depth).DefaultIfEmpty(float.MaxValue).Min();
                return tabs().All(t => t.Depth > front && t.Depth < back) && tabs().All(t => t.Parent == cards[0].Parent);
            });
            AddAssert("only their tops show over the mapset", () =>
            {
                var front = tabs().Single(t => t.Selected).ScreenSpaceDrawQuad;
                var card = selectedCard().ScreenSpaceDrawQuad;
                return front.TopLeft.Y < card.TopLeft.Y && front.BottomLeft.Y > card.TopLeft.Y;
            });

            AddStep("press up", () => InputManager.Key(Key.Up));
            AddUntilStep("the difficulty to the right is selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[5]));
            AddUntilStep("its stars are on the mapset's card", () => ((HandCardMapset)selectedCard()).ShownDifficulty, () => Is.EqualTo(difficultiesInOrder()[5]));
            AddUntilStep("the second ring turns to it", frontTabIsSelected);
            AddAssert("the mapset is still in the middle", () => Precision.AlmostEquals(selectedCard().X, carousel.DrawWidth / 2, 1));

            AddStep("press down", () => InputManager.Key(Key.Down));
            AddUntilStep("back to the one to the left", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[4]));

            AddStep("press down past the leftmost", () => InputManager.Key(Key.Down));
            AddUntilStep("the song to the left is marked, in the middle", () => selectedCard() is HandCardMapset card && card.KeyboardSelected.Value
                                                                                && ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.Equals(difficultiesInOrder()[2].BeatmapSet)
                                                                                && Precision.AlmostEquals(card.X, carousel.DrawWidth / 2, 1));
            AddAssert("but not selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[4]));
            AddUntilStep("the second ring makes way", () => tabs().All(t => t.Alpha < 0.05f));
            AddStep("press up", () => InputManager.Key(Key.Up));
            AddUntilStep("back on the selected difficulty", () => tabs().Any() && tabs().All(t => t.Alpha > 0.5f) && frontTabIsSelected()
                                                                 && carousel.CurrentBeatmap!.Equals(difficultiesInOrder()[4]));

            AddStep("press up", () => InputManager.Key(Key.Up));
            AddUntilStep("the rightmost is selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[5]));
            AddStep("press up past the rightmost", () => InputManager.Key(Key.Up));
            AddUntilStep("the song to the right is marked", () => selectedCard() is HandCardMapset card && card.KeyboardSelected.Value
                                                                   && ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.Equals(difficultiesInOrder()[6].BeatmapSet));
            AddAssert("the rightmost difficulty is still the selected one", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[5]));
            AddStep("press down", () => InputManager.Key(Key.Down));
            AddUntilStep("back on the selected difficulty", () => tabs().Any() && tabs().All(t => t.Alpha > 0.5f) && frontTabIsSelected());
            AddStep("select the first difficulty again", () => carousel.CurrentBeatmap = difficultiesInOrder()[4]);
            AddUntilStep("it is in front", frontTabIsSelected);

            AddStep("click the top of the other", () =>
            {
                var other = tabs().Single(t => !t.Selected).ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(new osuTK.Vector2(other.Centre.X, other.TopLeft.Y + 12));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is selected", () => carousel.CurrentBeatmap, () => Is.EqualTo(difficultiesInOrder()[5]));

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the next mapset is selected", () => carousel.CurrentBeatmap!.BeatmapSet, () => Is.EqualTo(difficultiesInOrder()[6].BeatmapSet));
            waitForHand();
            AddUntilStep("its card is in the middle", () => selectedCard() is HandCardMapset card && Precision.AlmostEquals(card.X, carousel.DrawWidth / 2, 1));

            AddStep("difficulties in the first ring again", () => config.SetValue(OsuSetting.SongSelectRingDifficultiesBehind, false));
            AddUntilStep("the selected mapset spreads out", () => liveCards().OfType<HandCardDifficulty>().Count(), () => Is.EqualTo(2));
            AddUntilStep("the second ring is gone", () => !tabs().Any());
        }

        [Test]
        public void TestOneDifficultyStandsBehindToo()
        {
            BeatmapInfo single = null!;

            AddStep("add a mapset of one difficulty", () =>
            {
                realm.Write(r =>
                {
                    var set = new BeatmapSetInfo();
                    set.Beatmaps.Add(single = new BeatmapInfo(r.Find<RulesetInfo>("typebeat")!, new BeatmapDifficulty(), new BeatmapMetadata { Title = "ring single", Artist = "test" })
                    {
                        DifficultyName = "Only",
                        BeatmapSet = set,
                    });
                    r.Add(set);
                    ourSets.Add(set.ID);
                });
                single = single.Detach();
            });
            AddStep("difficulties behind", () => config.SetValue(OsuSetting.SongSelectRingDifficultiesBehind, true));
            AddUntilStep("select it", () =>
            {
                if (carousel.GetCarouselItems()?.Select(i => i.Model).OfType<GroupedBeatmap>().Any(g => g.Beatmap.Equals(single)) != true)
                    return false;

                carousel.CurrentBeatmap = single;
                return true;
            });
            AddUntilStep("its one difficulty stands behind it, at the front", () => tabs().Count() == 1 && tabs().Single().Selected && frontTabIsSelected());
        }

        private IEnumerable<HandDifficultyTab> tabs() => carousel.ChildrenOfType<HandDifficultyTab>();

        private bool frontTabIsSelected() => Precision.AlmostEquals(tabs().Single(t => t.Selected).X, carousel.DrawWidth / 2, 1);

        [Test]
        public void TestTheLeaderboardEndsLevelWithTheDetails()
        {
            AddUntilStep("the leaderboard ends where the song's details do", () =>
            {
                var details = songSelect.ChildrenOfType<BeatmapDetailsArea>().Single().ScreenSpaceDrawQuad;
                var ranking = songSelect.ChildrenOfType<BeatmapRankingArea>().Single().ScreenSpaceDrawQuad;
                return Precision.AlmostEquals(ranking.BottomLeft.Y, details.BottomLeft.Y, 2);
            });
        }

        [Test]
        public void TestCardsFurtherRoundAreSmallerAndBehind()
        {
            AddAssert("only the selected card is full size", () => liveCards().Where(c => c.Scale.Y > 0.999f), () => Is.EqualTo(new[] { selectedCard() }));

            AddAssert("further from the middle is smaller", () =>
            {
                var cards = liveCards().OrderBy(c => Math.Abs(c.Item!.CarouselYPosition - selectedCard().Item!.CarouselYPosition)).ToArray();
                return cards.Zip(cards.Skip(1)).All(p => p.Second.Scale.Y <= p.First.Scale.Y + 0.001f);
            });

            AddAssert("and drawn behind", () =>
            {
                var cards = liveCards().ToArray();
                return cards.All(c => cards.All(o => Math.Abs(o.Scale.Y - c.Scale.Y) < 0.01f || (o.Scale.Y < c.Scale.Y) == (o.Depth > c.Depth)));
            });
        }

        [Test]
        public void TestTurningTheRingOffLaysTheCardsInARow()
        {
            AddStep("turn the ring off", () => config.SetValue(OsuSetting.SongSelectRing, false));
            waitForHand();

            AddAssert("every card is full size again", () => liveCards().All(c => c.Scale == osuTK.Vector2.One));
            AddAssert("and none is shaded", () => liveCards().All(c => c.Colour.AverageColour.Linear == osuTK.Graphics.Color4.White));
        }

        private void selectedIsInTheMiddle()
            => AddAssert("the selected card is in the middle", () => selectedCard().X, () => Is.EqualTo(carousel.DrawWidth / 2).Within(1));

        /// <summary>
        /// The card the keyboard is on: the selected one, or a mapset the arrow keys have moved on to.
        /// </summary>
        private HandCard selectedCard() => liveCards().SingleOrDefault(c => c.KeyboardSelected.Value) ?? liveCards().Single(c => c.Selected.Value);

        private IEnumerable<HandCard> liveCards() => carousel.ChildrenOfType<HandCard>().Where(c => c.Item != null && c.IsPresent);

        private void waitForHand()
        {
            Dictionary<HandCard, float> last = new Dictionary<HandCard, float>();

            AddUntilStep("the hand is still", () =>
            {
                var now = carousel.ChildrenOfType<HandCard>().Where(c => c.IsPresent && c.IsInUse).ToDictionary(c => c, c => c.X + c.Scale.X * 1000);
                bool still = now.Count == last.Count && now.All(n => last.TryGetValue(n.Key, out float x) && Math.Abs(x - n.Value) < 0.01f);

                last = now;
                return still;
            });
        }
    }
}
