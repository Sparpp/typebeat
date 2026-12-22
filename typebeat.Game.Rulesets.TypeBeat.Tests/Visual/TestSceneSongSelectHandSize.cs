// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Overlays.SkinEditor;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Compose.Components;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The size of song select's hand of cards comes from the skin, and is changed in the skin editor.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectHandSize : ScreenTestScene
    {
        /// <summary>
        /// Whether the cards stand in a ring rather than a row.
        /// </summary>
        protected virtual bool Ring => false;

        private const int set_count = 25;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        // As is the skin editor's clipboard.
        [Cached]
        private readonly EditorClipboard clipboard = new EditorClipboard();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private SongSelectHand hand => songSelect.ChildrenOfType<SongSelectHand>().Single();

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

                    for (int i = 0; i < set_count; i++)
                    {
                        var set = new BeatmapSetInfo();

                        set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"size {i:00}", Artist = "test" })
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
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("the skin has a hand", () => songSelect.ChildrenOfType<SongSelectHand>().Any());
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && cards().Any());
            AddStep("select a mapset far from either end", () =>
            {
                var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets[set_count / 2])!.Beatmaps.First().Detach());
                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
            });
            AddUntilStep("its card is in the middle", selectedIsInTheMiddle);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
        }

        [Test]
        public void TestHandFollowsTheSizeOfTheSkin()
        {
            AddAssert("usual size", () => carousel.HandScale, () => Is.EqualTo(HandGeometry.DEFAULT_SCALE));

            foreach (float size in new[] { 1, 1.5f, 0.5f })
            {
                AddStep($"set it to {size}", () => hand.HandSize.Value = size);
                // The selected one, at the front of the ring: the others are smaller further round it.
                AddUntilStep("the cards have it", () => cards().Single(c => c.Selected.Value).ScreenSpaceDrawQuad.Width, () => Is.EqualTo(songSelect.ToScreenSpace(new Vector2(HandGeometry.CARD_WIDTH * size, 0)).X - songSelect.ToScreenSpace(Vector2.Zero).X).Within(0.5f));
                AddAssert("the selected card did not leave the middle", selectedIsInTheMiddle);
                AddAssert("the hand still fills the screen", () => Vector2.Distance(carousel.ScreenSpaceDrawQuad.BottomRight, songSelect.ScreenSpaceDrawQuad.BottomRight), () => Is.LessThan(1));
            }
        }

        [Test]
        public void TestItOnlyChangesInSize()
        {
            AddStep("scale it to between two steps", () => hand.Scale = new Vector2(1.2345f));
            AddUntilStep("its size is the nearest step", () => hand.HandSize.Value == 1.23f && hand.Scale == new Vector2(1.23f));
            AddStep("scale it too far", () => hand.Scale = new Vector2(9));
            AddUntilStep("it is as large as it gets", () => hand.HandSize.Value == HandGeometry.MAX_SCALE && hand.Scale == new Vector2(HandGeometry.MAX_SCALE));

            AddStep("move and turn it", () =>
            {
                hand.Position = new Vector2(50);
                hand.Rotation = 20;
            });
            AddUntilStep("it is back", () => hand.Position == Vector2.Zero && hand.Rotation == 0);
        }

        [Test]
        public void TestDraggingACornerInTheSkinEditor()
        {
            SkinEditor skinEditor = null!;

            // The editor usually shrinks the screen to fit between its sidebars, which would cover the corners here.
            AddStep("make the hand small", () => hand.HandSize.Value = HandGeometry.MIN_SCALE);
            AddStep("open the skin editor", () => Add(skinEditor = new SkinEditor(songSelect)));
            AddUntilStep("the hand can be selected", () => skinEditor.IsLoaded && skinEditor.ChildrenOfType<SkinBlueprint>().Any(b => b.Item is SongSelectHand));

            AddStep("click the hand", () =>
            {
                InputManager.MoveMouseTo(hand);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is selected", () => skinEditor.SelectedComponents.Single(), () => Is.EqualTo(hand));
            AddUntilStep("only its corners can be dragged", () => scaleHandles().Length, () => Is.EqualTo(4));

            AddStep("take hold of a top corner", () =>
            {
                InputManager.MoveMouseTo(scaleHandles().Single(h => h.Anchor == Anchor.TopRight));
                InputManager.PressButton(MouseButton.Left);
            });
            AddRepeatStep("drag it up and out", () => InputManager.MoveMouseTo(InputManager.CurrentState.Mouse.Position + new Vector2(20, -15)), 3);
            AddUntilStep("the hand grew", () => hand.HandSize.Value > HandGeometry.MIN_SCALE + 0.02f && carousel.HandScale == hand.HandSize.Value);
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddStep("close the skin editor", () => skinEditor.Expire());

            SelectionBoxScaleHandle[] scaleHandles() => skinEditor.ChildrenOfType<SelectionBoxScaleHandle>().Where(h => h.IsPresent).ToArray();
        }

        private IEnumerable<HandCardMapset> cards() => carousel.ChildrenOfType<HandCardMapset>().Where(c => c.Item != null);

        private bool selectedIsInTheMiddle() => cards().SingleOrDefault(c => c.Selected.Value) is HandCardMapset card && Math.Abs(card.X - carousel.DrawWidth / 2) < 2;
    }
}
