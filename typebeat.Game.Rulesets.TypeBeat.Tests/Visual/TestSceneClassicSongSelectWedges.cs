// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Events;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Select;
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
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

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

            OsuSpriteText? rhythm() => display.ChildrenOfType<OsuSpriteText>().SingleOrDefault(t => t.Text.ToString() == "Rhythm" && isShown(t));

            bool isShown(Drawable drawable)
            {
                for (Drawable? d = drawable; d != null && d != display; d = d.Parent)
                {
                    if (d.Alpha == 0)
                        return false;
                }

                return true;
            }
            float lastLine() => bottomOf(rhythm()!);
        }

        [Test]
        public void TestDetailsScrollWhereTheScreenIsShort()
        {
            Classic.BeatmapDetailsArea area = null!;

            AddStep("show the details", () => config.SetValue(OsuSetting.BeatmapDetailTab, BeatmapDetailTab.Details));
            AddStep("with room", () => show(area = new Classic.BeatmapDetailsArea { Height = 450 }, 700));
            AddStep("let them in", () => area.Show());
            AddUntilStep("the typing pace is in full view", () => pace() is { IsPresent: true } p && bottomOf(p) <= bottomOf(area));
            AddStep("turn the wheel over them", () =>
            {
                InputManager.MoveMouseTo(area);
                InputManager.ScrollVerticalBy(-20);
            });
            AddUntilStep("it goes to what is behind, as they fit", () => behind.Turned, () => Is.GreaterThan(0));

            AddStep("without", () => area.Height = 180);
            AddUntilStep("the typing pace is not", () => bottomOf(pace()!) > bottomOf(area));
            AddStep("turn the wheel over them", () =>
            {
                behind.Turned = 0;
                InputManager.MoveMouseTo(area);
                InputManager.ScrollVerticalBy(-20);
            });
            AddUntilStep("it comes into view", () => bottomOf(pace()!) <= bottomOf(area) + 1);
            AddAssert("nothing behind them scrolled", () => behind.Turned, () => Is.Zero);

            AddStep("change to the ranking", () => config.SetValue(OsuSetting.BeatmapDetailTab, BeatmapDetailTab.Local));

            Classic.BeatmapMetadataWedge.TypingPaceDisplay? pace() => area.ChildrenOfType<Classic.BeatmapMetadataWedge.TypingPaceDisplay>().SingleOrDefault();
        }

        private Behind behind = null!;

        /// <summary>
        /// Counts the turns of the wheel that the panel on it does not take.
        /// </summary>
        private partial class Behind : Container
        {
            public int Turned;

            protected override bool OnScroll(ScrollEvent e)
            {
                Turned++;
                return true;
            }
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
            Child = behind = new Behind { Width = width, AutoSizeAxes = Axes.Y, Child = panel };
        }

        private static float bottomOf(Drawable drawable) => drawable.ScreenSpaceDrawQuad.AABBFloat.Bottom;
    }
}
