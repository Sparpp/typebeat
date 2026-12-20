// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Screens.Select;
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
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"rest {(char)('a' + i)}", Artist = "test" })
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

            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && liveCards<HandCardMapset>().Any() && !carousel.IsShuffling);
        }

        /// <summary>
        /// Inside a mapset the list is only a few cards long. Coming back out, the hand must rest on the selected mapset
        /// wherever that is in the full list, not as far along as the short list reached.
        /// </summary>
        [Test]
        public void TestComingOutRestsOnSelectedMapset()
        {
            Guid target = Guid.Empty;

            AddStep("select a mapset far along the list", () =>
            {
                target = ourSets[set_count - 2];
                var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(target)!.Beatmaps.First().Detach());
                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
            });

            AddUntilStep("its card settles in the middle, selected", () => middleMapsetCard() is HandCardMapset card && card.Selected.Value && setOf(card) == target);

            AddStep("click it to go inside", () => click(middleMapsetCard()!));
            AddUntilStep("inside once the shuffle ends", () => carousel.EnteredBeatmapSet?.BeatmapSet.ID == target && !carousel.IsShuffling);

            AddStep("press back", () => InputManager.Key(Key.Escape));
            AddUntilStep("back at the mapset level", () => carousel.EnteredBeatmapSet == null && !carousel.IsShuffling);

            AddUntilStep("the selected mapset's card is in the middle", () => middleMapsetCard() is HandCardMapset card && card.Selected.Value && setOf(card) == target);
        }

        /// <summary>
        /// While the hand turns, every card stays on the arc: a card that lagged behind would cut across the chord,
        /// below the arc, and dip.
        /// </summary>
        [Test]
        public void TestCardsStayOnTheArcWhileTurning()
        {
            var offArc = new List<string>();
            float largestMove = 0;
            double turnStart = 0;
            Dictionary<HandCard, Vector2> lastPositions = new Dictionary<HandCard, Vector2>();

            AddStep("select a mapset in the middle of the list", () =>
            {
                var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets[set_count / 2])!.Beatmaps.First().Detach());
                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
            });

            AddUntilStep("its card settles in the middle", () => middleMapsetCard() is HandCardMapset card && card.Selected.Value && setOf(card) == ourSets[set_count / 2]);

            AddStep("move the mouse to the hand", () =>
                InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2, HandGeometry.MiddleTop(carousel.DrawSize, 0) - 40))));
            AddUntilStep("the hand is raised", () => carousel.Raise == 1);
            AddStep("move the mouse above the cards", () =>
                InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2, HandGeometry.MiddleTop(carousel.DrawSize, 1) - 40))));

            AddUntilStep("at rest every card is on the arc", () => restingCards().All(c => Math.Abs(distanceFromPivot(c) - HandGeometry.RADIUS) < 0.5f));

            AddStep("turn the hand several notches at once", () =>
            {
                offArc.Clear();
                lastPositions.Clear();
                largestMove = 0;
                turnStart = Time.Current;

                checkFrame = () =>
                {
                    foreach (var card in restingCards())
                    {
                        var top = topCentre(card);
                        float distance = distanceFromPivot(card);

                        if (Math.Abs(distance - HandGeometry.RADIUS) > 0.5f)
                            offArc.Add($"{Time.Current - turnStart:0}ms: card at {top} is {distance:0.0} from the pivot");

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
            AddAssert("every card stayed on the arc", () => offArc.Count == 0 ? "" : $"{offArc.Count} off: {offArc.First()}", () => Is.Empty);
        }

        private Action? checkFrame;

        private Vector2 topCentre(HandCard card) => carousel.ToLocalSpace(card.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH / 2, 0)));

        private float distanceFromPivot(HandCard card) => Vector2.Distance(topCentre(card), new Vector2(carousel.DrawWidth / 2, HandGeometry.MiddleTop(carousel.DrawSize, 1) + HandGeometry.RADIUS));

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // After the carousel has laid its cards out for this frame.
            checkFrame?.Invoke();
        }

        /// <summary>
        /// The live mapset cards that are neither hovered nor selected.
        /// </summary>
        private IEnumerable<HandCardMapset> restingCards()
            => liveCards<HandCardMapset>().Where(c => !c.IsHovered && !c.Selected.Value);

        private IEnumerable<T> liveCards<T>() where T : HandCard
            => carousel.ChildrenOfType<T>().Where(c => c.Item != null);

        private HandCardMapset? middleMapsetCard()
            => liveCards<HandCardMapset>().SingleOrDefault(c => Math.Abs(c.X - carousel.DrawWidth / 2) < 2);

        private static Guid setOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.ID;

        private void click(HandCard card)
        {
            InputManager.MoveMouseTo(card.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH / 2, 60)));
            InputManager.Click(MouseButton.Left);
        }
    }
}
