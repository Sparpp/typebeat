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
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Where song select's hand of cards comes to rest. It needs a list much longer than the hand is wide, so it has its
    /// own mapsets rather than sharing <see cref="TestSceneSongSelectHand"/>'s few.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHandRest : ScreenTestScene
    {
        private const int set_count = 14;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private readonly List<Guid> ourSets = new List<Guid>();

        [BackgroundDependencyLoader]
        private void load() => Add(beatmapStore);

        public override void SetUpSteps()
        {
            AddStep("stop checking", () => checkFrame = null);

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
                            // Titles sort in the order the sets are added.
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"rest {(char)('a' + i)}", Artist = i < set_count / 2 ? "Apple" : "Banana" })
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

            AddStep("cards in a ring or a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards<HandCardMapset>().Any());
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
            AddStep("stop grouping", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.None));
        }

        /// <summary>
        /// With two groups open, one notch of the wheel goes from the last song of the first straight to the first song of the second, past
        /// the sleeve between them.
        /// </summary>
        [Test]
        public void TestScrollingGoesPastTheSleeveOfAnOpenGroup()
        {
            GroupDefinition[] groups = null!;
            HandCardMapset? card(int index) => liveCards<HandCardMapset>().SingleOrDefault(c => ((GroupedBeatmapSet)c.Item!.Model).BeatmapSet.ID == ourSets[index]);
            bool inTheMiddle(int index) => card(index) is HandCardMapset c && Math.Abs(c.X - carousel.DrawWidth / 2) < 1;
            HandGroupLabel label() => carousel.ChildrenOfType<HandGroupLabel>().Single();

            AddStep("group by artist", () => config.SetValue(OsuSetting.SongSelectGroupMode, GroupMode.Artist));
            AddUntilStep("there are two groups", () => (groups = carousel.GetCarouselItems()!.Select(i => i.Model).OfType<GroupDefinition>().ToArray()).Length, () => Is.EqualTo(2));
            AddStep("open both", () =>
            {
                foreach (var item in carousel.GetCarouselItems()!.Where(i => i.Model is GroupDefinition && !i.IsExpanded).ToArray())
                    carousel.Activate(item);
            });
            // Song select starts on a random song. When that is this one, selecting the same difficulty again does nothing, and the hand stays on the sleeve opened last.
            AddStep("select a song two before the last of the first", () => carousel.CurrentBeatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets[set_count / 2 - 3])!.Beatmaps.First(b => !b.Equals(carousel.CurrentBeatmap)).Detach()));
            AddStep("move the mouse over the hand", () => InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2, carousel.DrawHeight - 60))));
            AddUntilStep("turn to the last song of the first", () =>
            {
                if (inTheMiddle(set_count / 2 - 1))
                    return true;

                // Another notch each time it has come to rest.
                if (spreadIsInTheMiddle() || liveCards<HandCard>().Any(c => Math.Abs(c.X - carousel.DrawWidth / 2) < 0.1f))
                    InputManager.ScrollVerticalBy(-1);

                return false;
            });
            AddUntilStep("the label names the first group", () => label().ShownGroup, () => Is.EqualTo(groups[0]));

            AddStep("one notch on", () => InputManager.ScrollVerticalBy(-1));
            AddUntilStep("the first song of the second is in the middle", () => inTheMiddle(set_count / 2));
            AddUntilStep("the label names the second group", () => label().ShownGroup, () => Is.EqualTo(groups[1]));

            AddStep("one notch back", () => InputManager.ScrollVerticalBy(1));
            AddUntilStep("the last song of the first is again", () => inTheMiddle(set_count / 2 - 1));

            // Past the middle of the sleeve, where only where the hand rested says which way to go on.
            AddStep("a little over a notch on", () => InputManager.ScrollVerticalBy(-1.2f));
            AddUntilStep("past the sleeve again", () => inTheMiddle(set_count / 2));

            bool spreadIsInTheMiddle()
            {
                var spread = liveCards<HandCardDifficulty>().ToArray();
                return spread.Length == 2 && Math.Abs(spread.Average(c => c.X) - carousel.DrawWidth / 2) < 1;
            }
        }

        /// <summary>
        /// The list is a little longer where a mapset is spread out, and which one that is changes with the selection. The hand must come to
        /// rest on the new one wherever it is.
        /// </summary>
        [Test]
        public void TestRestsOnTheSelectedMapsetAnywhereInTheList()
        {
            foreach (int index in new[] { set_count - 2, 1, set_count - 1, 0, set_count / 2 })
            {
                AddStep($"select mapset {index}", () => select(index));
                AddUntilStep("its difficulties rest about the middle", () => restsOn(index));
            }
        }

        /// <summary>
        /// Every resting card stands upright in one straight row, a little above or below the others, one slot from the next, and keeps
        /// its height while the hand turns.
        /// </summary>
        [Test]
        public void TestCardsStayInTheRowWhileTurning()
        {
            var offRow = new List<string>();
            float largestMove = 0;
            double turnStart = 0;
            Dictionary<HandCard, Vector2> lastPositions = new Dictionary<HandCard, Vector2>();

            AddStep("select a mapset in the middle of the list", () => select(set_count / 2));
            AddUntilStep("its difficulties rest about the middle", () => restsOn(set_count / 2));

            AddStep("move the mouse above the cards", () =>
                InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2, HandGeometry.MiddleTop(carousel.DrawSize) - 40))));

            AddUntilStep("at rest every card is in the row", () => restingCards().All(inRow));
            AddAssert("at rest neighbouring cards are one slot apart", () =>
            {
                var xs = liveCards<HandCard>().Select(c => topCentre(c).X).OrderBy(x => x).ToArray();
                return xs.Zip(xs.Skip(1), (a, b) => b - a);
            }, () => Is.All.EqualTo(HandGeometry.SLOT_LENGTH).Within(0.5f));

            BeatmapInfo? selected = null;

            AddStep("turn the hand several notches at once", () =>
            {
                selected = carousel.CurrentBeatmap;
                offRow.Clear();
                lastPositions.Clear();
                largestMove = 0;
                turnStart = Time.Current;

                checkFrame = () =>
                {
                    foreach (var card in restingCards())
                    {
                        var top = topCentre(card);

                        if (!inRow(card))
                            offRow.Add($"{Time.Current - turnStart:0}ms: card at {top} turned {card.Rotation:0.00}");

                        if (lastPositions.TryGetValue(card, out var last))
                            largestMove = Math.Max(largestMove, Vector2.Distance(last, top));

                        lastPositions[card] = top;
                    }
                };

                InputManager.ScrollVerticalBy(-4);
            });

            AddUntilStep("the hand has come to rest", () => Time.Current - turnStart > 1500);
            AddStep("stop checking", () => checkFrame = null);

            AddAssert("the hand turned", () => largestMove, () => Is.GreaterThan(1));
            AddAssert("the selection did not change", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));
            AddAssert("every card stayed in the row", () => offRow.Count == 0 ? "" : $"{offRow.Count} off: {offRow.First()}", () => Is.Empty);
        }

        /// <summary>
        /// The hand can be pulled a little past either end of it, and goes back to the edge of the screen by itself.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestHandGoesBackToTheEdgesOfTheScreen(bool right)
        {
            float furthest = 0;

            AddStep("select a mapset in the middle of the list", () => select(set_count / 2));
            AddUntilStep("its difficulties rest about the middle", () => restsOn(set_count / 2));
            AddStep("measure the empty space every frame", () => checkFrame = () => furthest = Math.Max(furthest, emptySpace()));

            AddStep("move the mouse over the hand", () => InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2, HandGeometry.MiddleTop(carousel.DrawSize) + 60))));
            AddRepeatStep("turn it far to one side", () => InputManager.ScrollVerticalBy(right ? -5 : 5), 5);
            goesBack("after the wheel", true);

            AddStep("take hold of it", () => InputManager.PressButton(MouseButton.Left));
            AddRepeatStep("drag it further", () => InputManager.MoveMouseTo(InputManager.CurrentState.Mouse.Position + new Vector2(right ? -60 : 60, 0)), 5);
            AddWaitStep("hold it there", 5);
            AddAssert("it is still pulled", emptySpace, () => Is.GreaterThan(20));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            goesBack("after dragging", true);

            AddStep("select the mapset at that end", () => select(right ? set_count - 1 : 0));
            goesBack("selecting", false);
            AddStep("stop measuring", () => checkFrame = null);

            void goesBack(string what, bool pulled)
            {
                AddUntilStep($"{what} it is right at the edge", () => Math.Abs(emptySpace()) < 0.5f && isStill());
                AddAssert(pulled ? "it went a little past" : "it did not go past", () => furthest, () => pulled ? Is.InRange(20, HandGeometry.MAX_PULL + 1) : Is.LessThan(5));
                AddStep("measure again", () => furthest = 0);
            }

            float emptySpace() => right ? carousel.DrawWidth - endOfHand() : startOfHand();
        }

        private float lastStart;

        private bool isStill()
        {
            bool still = Math.Abs(startOfHand() - lastStart) < 0.01f;
            lastStart = startOfHand();
            return still;
        }

        private Action? checkFrame;

        private Vector2 topCentre(HandCard card) => carousel.ToLocalSpace(card.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH / 2, 0)));

        /// <summary>
        /// Whether the card stands upright with its top edge where it belongs: its own small distance from the height of the row.
        /// </summary>
        private bool inRow(HandCard card)
            => Math.Abs(topCentre(card).Y - HandGeometry.MiddleTop(carousel.DrawSize) + HandGeometry.HeightOffset(idOf(card))) < 0.5f && Math.Abs(card.Rotation) < 0.01f;

        private static Guid idOf(HandCard card) => card.Item!.Model is GroupedBeatmapSet set ? set.BeatmapSet.ID : ((GroupedBeatmap)card.Item.Model).Beatmap.ID;

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // After the carousel has laid its cards out for this frame.
            checkFrame?.Invoke();
        }

        private void select(int index)
        {
            var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets[index])!.Beatmaps.First().Detach());
            Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
        }

        /// <summary>
        /// Whether the difficulties of a mapset are spread out, and have come to rest with the middle of the screen amongst them, or as near to
        /// it as the end of the hand allows.
        /// </summary>
        private bool restsOn(int index)
        {
            var cards = liveCards<HandCardDifficulty>().OrderBy(c => c.X).ToArray();

            if (cards.Length != 2 || cards.Any(c => ((GroupedBeatmap)c.Item!.Model).Beatmap.BeatmapSet!.ID != ourSets[index]))
                return false;

            float left = cards[0].X - carousel.DrawWidth / 2;
            float right = cards[1].X - carousel.DrawWidth / 2;

            bool still = Math.Abs(left - lastLeft) < 0.01f;
            lastLeft = left;

            return still && ((left < 0 && right > 0 && Math.Abs(left + right) < HandGeometry.CARD_WIDTH / 2) || Math.Abs(startOfHand()) < 0.5f || Math.Abs(endOfHand() - carousel.DrawWidth) < 0.5f);
        }

        private float lastLeft;

        /// <summary>
        /// Where the hand starts and ends, as far as there are cards for it.
        /// </summary>
        private float startOfHand() => liveCards<HandCard>().Min(c => c.X) - HandGeometry.CARD_WIDTH / 2;

        private float endOfHand() => liveCards<HandCard>().Max(c => c.X + HandGeometry.CARD_WIDTH / 2 + (c is HandCardMapset mapset ? HandGeometry.StackWidth(mapset.StackSize) : 0));

        /// <summary>
        /// The live cards that are neither hovered nor selected.
        /// </summary>
        private IEnumerable<HandCard> restingCards()
            => liveCards<HandCard>().Where(c => !c.IsHovered && !c.Selected.Value);

        private IEnumerable<T> liveCards<T>() where T : HandCard
            => carousel.ChildrenOfType<T>().Where(c => c.Item != null);
    }
}
