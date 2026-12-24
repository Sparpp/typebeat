// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The panels on the left of the classic song select where there is little room for them.
    /// </summary>
    [TestFixture]
    public partial class TestSceneClassicSongSelectWedges : OsuManualInputManagerTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Cached(typeof(IBindable<Classic.SongSelect.BeatmapSetLookupResult>))]
        private readonly Bindable<Classic.SongSelect.BeatmapSetLookupResult> onlineLookupResult = new Bindable<Classic.SongSelect.BeatmapSetLookupResult>();

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        /// <summary>
        /// The statistics in a row when there is room for them, and one under the other, all of them to be seen, when there is not.
        /// </summary>
        [Test]
        public void TestEveryStatisticIsInItsPanel()
        {
            Classic.BeatmapTitleWedge.DifficultyDisplay display = null!;
            float height = 0;

            AddStep("with room", () => show(display = new Classic.BeatmapTitleWedge.DifficultyDisplay(), 700));
            AddUntilStep("the statistics are there", () => rhythm() != null);
            AddUntilStep("the panel shows them all", () => lastLine() <= bottomOf(display));
            AddStep("remember its height", () => height = display.DrawHeight);

            AddStep("without", () => display.Parent!.Width = 400);
            AddUntilStep("they are one under the other", () => display.ChildrenOfType<GridContainer>().Any(g => g.Alpha == 1 && g.ChildrenOfType<OsuSpriteText>().Contains(rhythm()) && g.Content.Count == 5));
            AddUntilStep("the panel shows them all", () => lastLine() <= bottomOf(display));

            AddStep("with room again", () => display.Parent!.Width = 700);
            AddUntilStep("the panel is as high as before", () => display.DrawHeight, () => Is.EqualTo(height).Within(0.01f));

            OsuSpriteText? rhythm() => display.ChildrenOfType<OsuSpriteText>().LastOrDefault(t => t.IsPresent && t.Text.ToString() == "Rhythm");
            float lastLine() => bottomOf(rhythm()!);
        }

        private void show(Drawable panel, float width)
        {
            SelectedMods.Value = Array.Empty<Mod>();
            string text = string.Concat(Enumerable.Repeat("test ", 12)).Trim() + "s";
            var map = new TypeBeatBeatmap();
            map.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            map.HitObjects.Add(new TypeBeatHitObject
            {
                Line = new LyricLine
                {
                    RawText = text, StartTime = 0, EndTime = 6000, SingEndTime = 6000,
                    Units = new[] { new TimedUnit { Text = text, StartTime = 0, EndTime = 6000 } },
                },
            });
            Beatmap.Value = CreateWorkingBeatmap(map);
            Child = new Container { Width = width, AutoSizeAxes = Axes.Y, Child = panel };
        }

        private static float bottomOf(Drawable drawable) => drawable.ScreenSpaceDrawQuad.AABBFloat.Bottom;
    }
}
