// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Models;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Mapsets of several difficulties in song select's hand: each is a stack of as many cards,
    /// which opens up into its difficulties when it is selected.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHandStacks : ScreenTestScene
    {
        private static readonly int[] difficulties = { 1, 2, 3, 1, 12, 2, 1 };

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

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

            AddStep("add mapsets", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;

                    using var pictureData = new MemoryStream();
                    using (var image = new Image<Rgba32>(8, 8))
                        image.SaveAsPng(pictureData);
                    pictureData.Position = 0;

                    var picture = new RealmFileStore(realm, storage).Add(pictureData, r);

                    foreach (int count in difficulties)
                    {
                        var set = new BeatmapSetInfo();

                        set.Files.Add(new RealmNamedFileUsage(picture, "background.png"));

                        for (int i = 0; i < count; i++)
                        {
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"stack {(char)('a' + ourSets.Count)}", Artist = "test", BackgroundFile = "background.png" })
                            {
                                DifficultyName = $"{i}",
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
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && stacks().Length > 2);

            // A mapset of one map, so it stays one card; the others are all right of it.
            AddStep("select the first mapset", () => select(0));
            AddUntilStep("its card has risen", () => stacks()[0].Selected.Value && Math.Abs(stacks()[0].Lift - HandGeometry.SELECTED_LIFT) < 0.5f);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
        }

        [Test]
        public void TestAsManyCardsInAStackAsDifficulties()
        {
            AddAssert("stack sizes", () => stacks().Select(c => c.StackSize), () => Is.EqualTo(difficulties));
            AddUntilStep("every card of a stack has the front card's picture", () =>
            {
                var pictures = stacks()[small].ChildrenOfType<PanelSetBackground>().ToArray();
                return pictures.Length == difficulties[small] && pictures.All(hasPicture) && pictures.Select(p => p.Beatmap).Distinct().Count() == 1;
            });
        }

        [Test]
        public void TestEdgesArePartOfTheCard()
        {
            // Left of the middle the next card lies over them.
            const int right_of_middle = 5;

            AddStep("move the mouse to the last edge", () => InputManager.MoveMouseTo(stacks()[right_of_middle].ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH + HandGeometry.StackWidth(difficulties[right_of_middle]) - 3, 60))));
            AddUntilStep("the card is hovered", () => stacks()[right_of_middle].IsHovered);
        }

        /// <summary>
        /// More difficulties than fit on screen: the hand turns to show the selected one.
        /// </summary>
        [Test]
        public void TestEveryDifficultyCanBeReached()
        {
            AddStep("select the mapset of many difficulties", () => select(large));
            AddUntilStep("they are spread out, and come to rest", () => spread().Length == difficulties[large] && isStill());

            for (int i = 0; i < difficulties[large]; i++)
            {
                int index = i;

                AddStep($"select difficulty {index}", () => carousel.CurrentBeatmap = ((GroupedBeatmap)spread()[index].Item!.Model).Beatmap);
                AddUntilStep("it is selected", () => spread()[index].Selected.Value);
                AddUntilStep("all of it is on screen", () => spread()[index].X, () => Is.InRange(HandGeometry.CARD_WIDTH / 2, carousel.DrawWidth - HandGeometry.CARD_WIDTH / 2));
            }
        }

        /// <summary>
        /// The stack opens where it is, rather than being replaced by cards somewhere else, and with its picture on every card from the start.
        /// </summary>
        [Test]
        public void TestStackOpensWhereItIs()
        {
            float stackBefore = 0;
            float stackWidth = 0;
            float[]? firstSeenAt = null;
            bool pictureOnAll = false;

            AddUntilStep("the stack has its picture", () => stacks()[small].ChildrenOfType<PanelSetBackground>().All(hasPicture));

            AddStep("select it", () =>
            {
                stackBefore = stacks()[small].X;
                stackWidth = HandGeometry.StackWidth(difficulties[small]);

                afterFrame = () =>
                {
                    if (spread().Length == 0)
                        return;

                    firstSeenAt = spread().Select(c => c.X).ToArray();
                    pictureOnAll = spread().All(c => c.Alpha == 1 && hasPicture(c.Picture));
                    afterFrame = null;
                };

                select(small);
            });

            AddUntilStep("it opened", () => firstSeenAt != null);
            AddAssert("with its picture on every card", () => pictureOnAll);
            AddAssert("the first card where the stack was", () => firstSeenAt![0], () => Is.EqualTo(stackBefore).Within(HandGeometry.CARD_WIDTH / 4));

            AddUntilStep("the difficulties come to rest", isStill);
            AddAssert("the others were still on their way out of it", () => Enumerable.Range(1, difficulties[small] - 1).All(i =>
            {
                float first = firstSeenAt![i] - firstSeenAt![0];
                float rest = spread()[i].X - spread()[0].X;
                return first > 0 && first - stackWidth < (rest - stackWidth) * 0.9f;
            }));
        }

        private Action? afterFrame;

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // After the carousel has laid its cards out for this frame.
            afterFrame?.Invoke();
        }

        /// <summary>
        /// Where in <see cref="difficulties"/> a mapset of a few and one of many are.
        /// </summary>
        private const int small = 2;

        private const int large = 4;

        private void select(int index)
        {
            var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets[index])!.Beatmaps.First().Detach());
            Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
        }

        private float lastX;

        private bool isStill()
        {
            bool still = Math.Abs(spread()[0].X - lastX) < 0.01f;
            lastX = spread()[0].X;
            return still;
        }

        private static bool hasPicture(PanelSetBackground background) => background.ChildrenOfType<PanelSetBackground.PanelBeatmapBackground>().Any(s => s.Texture != null && s.Alpha > 0);

        /// <summary>
        /// The mapset cards in the hand, from left to right.
        /// </summary>
        private HandCardMapset[] stacks() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null).OrderBy(c => c.Item!.CarouselYPosition).ToArray();

        /// <summary>
        /// The difficulties spread out in the hand, from left to right.
        /// </summary>
        private HandCardDifficulty[] spread() => carousel.ChildrenOfType<HandCardDifficulty>().Where(c => c.Item != null).OrderBy(c => c.Item!.CarouselYPosition).ToArray();
    }
}
