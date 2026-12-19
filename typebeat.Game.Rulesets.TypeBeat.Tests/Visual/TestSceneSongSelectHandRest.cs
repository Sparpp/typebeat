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
