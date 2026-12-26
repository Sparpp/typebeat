// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The solid background gives way to a map's storyboard or video as the setting is switched, which the checkbox on
    /// the loading screen does after the playfield has loaded.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneTypeBeatStageBackdrop : OsuTestScene
    {
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private TypeBeatPlayfield playfield = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [TearDownSteps]
        public void RestoreSettings() => AddStep("restore the settings", () =>
        {
            config.GetBindable<bool>(OsuSetting.ShowStoryboard).SetDefault();
            config.GetBindable<double>(OsuSetting.DimLevel).SetDefault();
        });

        [TestCase(true)]
        [TestCase(false)]
        public void TestSwitchingTheStoryboardAfterLoading(bool shownAtLoad)
        {
            load(shownAtLoad, 0.5, storyboard: true, image: false);
            covered(!shownAtLoad);

            set(!shownAtLoad);
            covered(shownAtLoad);

            set(shownAtLoad);
            covered(!shownAtLoad);
        }

        [Test]
        public void TestFullDimCoversAStoryboard()
        {
            load(true, 1, storyboard: true, image: false);
            covered(true);
            AddStep("less dim", () => config.SetValue(OsuSetting.DimLevel, 0.5));
            covered(false);
        }

        [Test]
        public void TestAnImageIsShownWhateverTheSettingSays()
        {
            load(false, 0.5, storyboard: true, image: true);
            covered(false);
            set(true);
            covered(false);
        }

        [Test]
        public void TestAMapWithNothingToShowStaysCovered()
        {
            load(false, 0.5, storyboard: false, image: false);
            covered(true);
            set(true);
            covered(true);
        }

        private void set(bool show) => AddStep($"storyboard {(show ? "on" : "off")}", () => config.SetValue(OsuSetting.ShowStoryboard, show));

        private void covered(bool covered)
            => AddUntilStep(covered ? "solid background" : "the map's own background", () => playfield.SolidBackgroundAlpha, () => Is.EqualTo(covered ? 1f : 0f));

        private void load(bool show, double dim, bool storyboard, bool image) => AddStep("load a map", () =>
        {
            config.SetValue(OsuSetting.ShowStoryboard, show);
            config.SetValue(OsuSetting.DimLevel, dim);

            var ruleset = new TypeBeatRuleset();
            var line = new LyricLine
            {
                RawText = "abc", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[] { new TimedUnit { Text = "abc", StartTime = 0, EndTime = 300000 } },
            };
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject> { new TypeBeatHitObject { Line = line, Granularity = TimingGranularity.Word } } };
            beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
            beatmap.BeatmapInfo.Metadata.BackgroundFile = image ? "image.png" : string.Empty;

            var board = new Storyboard();

            if (storyboard)
            {
                var sprite = new StoryboardSprite(StoryboardElementSource.Beatmap, "sprite.png", Anchor.Centre, Vector2.Zero);
                sprite.Commands.AddAlpha(Easing.None, 0, 1000, 0, 1);
                board.GetLayer("Background").Add(sprite);
            }

            Beatmap.Value = CreateWorkingBeatmap(beatmap, board);

            var drawable = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(Beatmap.Value.GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>()));
            Child = drawable;
            playfield = (TypeBeatPlayfield)drawable.Playfield;
        });
    }
}
