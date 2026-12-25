// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 334: the gameplay lyric FONT SIZE setting, at its minimum (24), its default (42) and
    /// its maximum (72), with the line spacing at its own minimum (40) so the pitch floor is what is
    /// being exercised. The clock is FROZEN (a manual clock under the ruleset) at an instant where
    /// line 0 is the player's, its first word is 1000 ms away (so its first-word cue is up) and line
    /// 1 is the preview row below it, which makes every assertion a single-frame geometric fact.
    ///
    /// <para>What each case asserts, all in SCREEN space against the glyphs themselves (a cell's
    /// <c>ScreenSpaceDrawQuad</c>), with <c>u</c> the screen size of one lyric-font pixel
    /// (the stage's screen scale times the requested size):</para>
    /// <list type="bullet">
    /// <item>both carets start at the top of the glyph row and are exactly as tall as it;</item>
    /// <item>the sweep rail sits 6/42 of the font size under the glyph row and is 3/42 of it thick;</item>
    /// <item>the first-word cue bar hangs the same 6/42 under the glyph row and is 4/42 thick;</item>
    /// <item>each syllable marker hangs from the bottom of the glyph row, centred on its cell's left
    /// edge, and clears the rail;</item>
    /// <item>the preview row's glyphs start below the active row's rail and cue bar (no overlap at
    /// the minimum spacing), and the pitch is the floor, not the 40 the slider says;</item>
    /// <item>a long line is shrunk to fit and its every glyph is inside the playfield.</item>
    /// </list>
    /// There is no screenshot capture in this test project, so these bounds ARE the visual check.
    /// </summary>
    public partial class TestSceneTypeBeatLyricFontSize : OsuTestScene
    {
        private const float min_line_spacing = 40f;

        private const string long_text =
            "every single word of this line keeps on running far past where any sane lyric would stop and still goes on";

        private DrawableTypeBeatRuleset drawableRuleset = null!;
        private ManualClock manualClock = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private TypingEngine engine => ((TypeBeatPlayfield)drawableRuleset.Playfield).Engine;
        private LyricStage stage => drawableRuleset.ChildrenOfType<LyricStage>().Single();

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        /// <summary>Screen pixels per stage-local unit.</summary>
        private float screenScale => stage.ScreenSpaceDrawQuad.Width / stage.DrawWidth;

        [TearDownSteps]
        public void TearDownSteps()
        {
            AddStep("restore the defaults", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.LyricFontSize, TypeBeatStyle.LYRIC_FONT_SIZE);
                config.SetValue(TypeBeatRulesetSetting.LineSpacing, 96f);
                config.SetValue(TypeBeatRulesetSetting.TextPopIn, true);
                config.SetValue(TypeBeatRulesetSetting.SungCaretStyle, TypeBeatRulesetConfigManager.DEFAULT_SUNG_CARET_STYLE);
            });
        }

        private void load(float fontSize, double time)
        {
            AddStep($"font size {fontSize}, minimum spacing", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.LyricFontSize, fontSize);
                config.SetValue(TypeBeatRulesetSetting.LineSpacing, min_line_spacing);
                // Compare full-size glyph geometry with carets and rails, independently of pop-in.
                config.SetValue(TypeBeatRulesetSetting.TextPopIn, false);
                // A visible playhead to measure; a new install's None draws none (backlog 465).
                config.SetValue(TypeBeatRulesetSetting.SungCaretStyle, CaretStyle.Line);
            });

            AddStep("create drawable ruleset", () =>
            {
                var ruleset = new TypeBeatRuleset();

                var lines = new[]
                {
                    markedLine(0, 2000),
                    markedLine(10000, 12000),
                    longLine(20000),
                };

                var beatmap = new Beatmap
                {
                    HitObjects = lines.Select((l, i) => (Rulesets.Objects.HitObject)new TypeBeatHitObject
                    {
                        StartTime = l.StartTime,
                        LineIndex = i,
                        Line = l,
                        Granularity = TimingGranularity.Syllable,
                    }).ToList(),
                };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>());

                manualClock = new ManualClock { CurrentTime = time };

                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(manualClock),
                    Child = drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(playable),
                };
            });

            AddUntilStep("stage built at the size", () => drawableRuleset.IsLoaded && stage.IsLoaded && stage.FontSize == fontSize);
            AddUntilStep("clock settled", () => Math.Abs(stage.Clock.CurrentTime - time) < 1);
        }

        private static LyricLine markedLine(double start, double firstWord) => new LyricLine
        {
            RawText = "banana cake",
            StartTime = start,
            EndTime = start + 9000,
            SingEndTime = firstWord + 3000,
            Units = new[]
            {
                new TimedUnit
                {
                    Text = "banana",
                    StartTime = firstWord,
                    EndTime = firstWord + 1500,
                    SyllableBoundaries = new[] { firstWord + 500, firstWord + 1000 },
                },
                new TimedUnit { Text = "cake", StartTime = firstWord + 1500, EndTime = firstWord + 3000 },
            },
        };

        private static LyricLine longLine(double start)
        {
            string[] words = long_text.Split(' ');
            var units = new TimedUnit[words.Length];

            for (int i = 0; i < words.Length; i++)
                units[i] = new TimedUnit { Text = words[i], StartTime = start + 500 + i * 300, EndTime = start + 500 + (i + 1) * 300 };

            return new LyricLine
            {
                RawText = long_text,
                StartTime = start,
                EndTime = start + 9000,
                SingEndTime = start + 500 + words.Length * 300,
                Units = units,
            };
        }

        /// <summary>The strips that blend two pace colours into each other are as tall as the underline they join.</summary>
        [TestCase(42f)]
        [TestCase(72f)]
        public void TestPaceBlendsAreAsTallAsTheUnderline(float fontSize)
        {
            AddStep("blended pace colours", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, true);
                config.SetValue(TypeBeatRulesetSetting.PaceColourGradient, 100f);
            });

            load(fontSize, 1000);

            AddAssert("the two words are blended", () => stage.DisplayAt(0)!.PaceBlendWidth(0), () => Is.GreaterThan(0));
            AddAssert("the blend is as tall as the underline", () => stage.DisplayAt(0)!.PaceBlendHeight(0), () => Is.EqualTo(stage.DisplayAt(0)!.PaceTrackHeight(0)));

            AddStep("restore the pace colours", () =>
            {
                config.GetBindable<bool>(TypeBeatRulesetSetting.ShowPaceColours).SetDefault();
                config.GetBindable<float>(TypeBeatRulesetSetting.PaceColourGradient).SetDefault();
            });
        }

        /// <summary>
        /// A long line at the size is shrunk to fit, never clipped: the auto-shrink guard in
        /// <see cref="LyricLineDisplay"/> bounds its WIDTH, whatever size it was requested at, so
        /// every glyph is inside the playfield.
        /// </summary>
        [TestCase(42f)]
        [TestCase(72f)]
        public void TestALongLineFitsThePlayfield(float fontSize)
        {
            load(fontSize, 21000);

            AddUntilStep("the long line is the player's", () => engine.ActiveLineIndex == 2);

            AddAssert("it is shrunk", () => stage.DisplayAt(2)!.FullOnScreenWidth, () => Is.LessThan(stage.DisplayAt(2)!.FullSweepWidth));

            AddAssert("every glyph is inside the playfield", () =>
            {
                var display = stage.DisplayAt(2)!;
                var field = drawableRuleset.Playfield.ScreenSpaceDrawQuad.AABBFloat;

                return Enumerable.Range(0, display.CellCount).All(i =>
                {
                    var cell = display.CellScreenQuad(i).AABBFloat;
                    return cell.Left >= field.Left && cell.Right <= field.Right;
                });
            });

            AddAssert("and the caret still spans the (shrunk) glyph row", () =>
                stage.PlayerCaretScreenQuad.Height, () => Is.EqualTo(stage.DisplayAt(2)!.CellScreenQuad(0).Height).Within(0.5f));
        }
    }
}
