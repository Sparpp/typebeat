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
using typebeat.Game.Models;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Mapsets of several difficulties in song select's hand: each is a stack of as many cards.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHandStacks : ScreenTestScene
    {
        private static readonly int[] difficulties = { 1, 2, 3, 1, 12, 2, 1 };

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private readonly Dictionary<Guid, int> ourSets = new Dictionary<Guid, int>();

        [BackgroundDependencyLoader]
        private void load() => Add(beatmapStore);

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("add mapsets", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;

                    foreach (int count in difficulties)
                    {
                        var set = new BeatmapSetInfo();

                        // Only named: there is no such file in storage, so no picture comes of it, but the cards are told which to show.
                        set.Files.Add(new RealmNamedFileUsage(new RealmFile { Hash = $"{ourSets.Count:x64}" }, "background.jpg"));

                        for (int i = 0; i < count; i++)
                        {
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"stack {ourSets.Count}", Artist = "test", BackgroundFile = "background.jpg" })
                            {
                                DifficultyName = $"{i}",
                                BeatmapSet = set,
                            });
                        }

                        r.Add(set);
                        ourSets.Add(set.ID, count);
                    }
                });
            });

            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && cards().Length > 2 && !carousel.IsShuffling);
            AddStep("select the mapset of twelve", () => select(12));
            AddUntilStep("its card settles in the middle", () => middleCard() is HandCardMapset card && card.Selected.Value && countOf(card) == 12);
        }

        [Test]
        public void TestAsManyCardsInAStackAsDifficulties()
        {
            AddAssert("stack sizes", () => cards().Select(c => c.StackSize), () => Is.EqualTo(cards().Select(countOf)));
            AddUntilStep("every card of the stack has the front card's picture", () =>
            {
                var pictures = middleCard()!.ChildrenOfType<PanelSetBackground>().ToArray();
                return pictures.Length == 12 && pictures.All(p => p.Beatmap != null && p.Beatmap == pictures[0].Beatmap);
            });
        }

        [Test]
        public void TestEdgesArePartOfTheCard()
        {
            AddStep("move the mouse to the last edge", () => InputManager.MoveMouseTo(middleCard()!.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH + HandGeometry.StackWidth(12) - 3, 60))));
            AddUntilStep("the card is hovered", () => middleCard()?.IsHovered == true);
        }

        private void select(int count)
        {
            var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets.First(s => s.Value == count).Key)!.Beatmaps.First().Detach());
            Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
        }

        /// <summary>
        /// The cards in the hand, from left to right.
        /// </summary>
        private HandCardMapset[] cards() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null).OrderBy(c => c.X).ToArray();

        private HandCardMapset? middleCard() => cards().SingleOrDefault(c => Math.Abs(c.X - carousel.DrawWidth / 2) < 2);

        private static Guid setOf(HandCardMapset card) => ((GroupedBeatmapSet)card.Item!.Model).BeatmapSet.ID;

        private int countOf(HandCardMapset card) => ourSets[setOf(card)];
    }
}
