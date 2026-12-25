// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using osuTK;
using osuTK.Input;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Overlays.SkinEditor;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 389, the skin editor half: on a gameplay screen the editor must open on a target
    /// that actually holds the combo counter, or the combo counter can be added from the toolbox
    /// but never selected and edited.
    ///
    /// <para>The layout is the cause. A Player keeps the plain <c>HUD</c> layer
    /// (<c>GlobalSkinnableContainers.MainHUDComponents</c> with no ruleset: score, accuracy,
    /// health, pp, song progress, key counter) and adds a SECOND copy of that lookup carrying the
    /// ruleset, on which the fork hangs the ruleset-specific pieces: the gameplay leaderboard, the
    /// combo counter and the spectator list. The editor used to open on whichever target was laid
    /// out first (the fork's own "Typing counters" layer), which does not contain the combo counter,
    /// so there was no blueprint to click. <see cref="SkinEditor"/> now prefers the ruleset-bearing
    /// HUD layer as its opening target; this fixture pins that, and pins that the combo counter on
    /// that layer really is selectable through the editor.</para>
    /// </summary>
    public partial class TestSceneTypeBeatSkinEditorTarget : PlayerTestScene
    {
        [Cached]
        public readonly EditorClipboard Clipboard = new EditorClipboard();

        private TestSkinEditor skinEditor = null!;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Test";
            beatmap.BeatmapInfo.Metadata.Title = "Song";

            var line = new LyricLine
            {
                RawText = "ab",
                StartTime = 0,
                EndTime = 1200,
                SingEndTime = 1200,
                Units = new[] { new TimedUnit { Text = "ab", StartTime = 0, EndTime = 1200 } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 0,
                LineIndex = 0,
                Line = line,
                Granularity = TimingGranularity.Line,
            });

            return beatmap;
        }

        [Test]
        public void TestComboCounterIsEditableOnTheDefaultTarget()
        {
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);

            AddStep("create skin editor on the player", () => Add(skinEditor = new TestSkinEditor(Player)));

            AddUntilStep("editor ready", () => skinEditor.IsLoaded && skinEditor.ChildrenOfType<SkinBlueprintContainer>().Any());
            AddUntilStep("a default blueprint exists", () => skinEditor.ChildrenOfType<SkinBlueprint>().Any());

            AddAssert("default target contains the combo counter",
                () => skinEditor.ChildrenOfType<SkinBlueprint>().Any(b => b.Item is ArgonComboCounter));

            AddAssert("combo counter is selectable",
                () => skinEditor.ChildrenOfType<SkinBlueprint>().Single(b => b.Item is ArgonComboCounter).IsSelectable);

            AddStep("move mouse to the combo counter", () =>
            {
                var combo = Player.ChildrenOfType<ArgonComboCounter>().Single();
                InputManager.MoveMouseTo(combo);
            });

            // Hovered proves the blueprint receives positional input at the counter's on-screen
            // position, which is exactly what was missing before (there was no blueprint at all).
            AddUntilStep("combo blueprint is hovered under the cursor",
                () => skinEditor.ChildrenOfType<SkinBlueprint>().Single(b => b.Item is ArgonComboCounter).IsHovered);
        }

        /// <summary>The layer the editor opens on offers the pp counter, and is not inside the playfield, which hands it the map.</summary>
        [Test]
        public void TestThePpCounterWorksOnTheDefaultTarget()
        {
            TypeBeatPpCounter pp = null!;

            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddStep("put a counter on the HUD's layer", () =>
                Player.HUDOverlay.ChildrenOfType<SkinnableContainer>()
                      .Single(c => c.Lookup.Lookup == GlobalSkinnableContainers.MainHUDComponents && c.Lookup.Ruleset != null)
                      .Add(pp = new TypeBeatPpCounter()));

            AddUntilStep("it shows what the one in the playfield shows", () => pp.DisplayedText,
                () => Is.EqualTo(Player.DrawableRuleset.Playfield.ChildrenOfType<TypeBeatPpCounter>().Single().DisplayedText)
                        .And.Not.EqualTo(PerformancePointsDisplay.Format(null)));
        }

        /// <summary>
        /// A dropped picture goes on the layer being edited, and its position was worked out for the one the editor opens on.
        /// </summary>
        [Test]
        public void TestADroppedPictureLandsUnderTheCursor()
        {
            SkinnableContainer layer = null!;
            string picture = null!;

            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);

            AddStep("gameplay scaled down, the HUD not", () =>
            {
                LocalConfig.SetValue(OsuSetting.ScalingSizeX, 0.5f);
                LocalConfig.SetValue(OsuSetting.ScalingSizeY, 0.5f);
                LocalConfig.SetValue(OsuSetting.Scaling, ScalingMode.Gameplay);
            });
            AddStep("create skin editor on the player", () => Add(skinEditor = new TestSkinEditor(Player)));
            AddUntilStep("editor ready", () => skinEditor.IsLoaded && skinEditor.ChildrenOfType<SkinBlueprint>().Any());

            AddUntilStep("a layer starts elsewhere", () => (layer = Player.ChildrenOfType<SkinnableContainer>().FirstOrDefault(c => c.ComponentsLoaded && Vector2.Distance(origin(c), origin(opened())) > 20)!) != null);
            AddStep("edit it", () => layerChoice().Value = layer.Lookup);

            AddStep("point into it", () => InputManager.MoveMouseTo(layer.ScreenSpaceDrawQuad.Centre));
            AddStep("drop a picture", () =>
            {
                picture = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
                using (var image = new Image<Rgba32>(40, 40, new Rgba32(255, 0, 0)))
                    image.SaveAsPng(picture);

                skinEditor.Import(picture);
            });

            AddUntilStep("it is on that layer", () => layer.ChildrenOfType<SkinnableSprite>().Any(s => s.IsLoaded && s.DrawWidth > 0));
            AddAssert("under the cursor", () => Vector2.Distance(placed(layer.ChildrenOfType<SkinnableSprite>().Single()), InputManager.CurrentState.Mouse.Position), () => Is.LessThan(2));
            AddStep("clean up", () => File.Delete(picture));

            Bindable<GlobalSkinnableContainerLookup?> layerChoice() => skinEditor.ChildrenOfType<SettingsDropdown<GlobalSkinnableContainerLookup?>>().Single().Current;
            SkinnableContainer opened() => Player.ChildrenOfType<SkinnableContainer>().Single(c => c.Lookup.Equals(layerChoice().Value));
            Vector2 origin(Drawable drawable) => drawable.ToScreenSpace(Vector2.Zero);
            Vector2 placed(Drawable drawable) => drawable.ToScreenSpace(drawable.OriginPosition);
        }

        private partial class TestSkinEditor : SkinEditor
        {
            public TestSkinEditor(Drawable targetScreen)
                : base(targetScreen)
            {
            }
        }
    }
}
