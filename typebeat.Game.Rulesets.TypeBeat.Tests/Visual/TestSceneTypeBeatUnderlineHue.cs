// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 228: the UNDERLINE PACE HUE on real drawables. The RULES are pinned by
    /// <c>UnderlinePaceTest</c> over the pure functions; what is pinned HERE is everything the pure
    /// functions cannot see, which is the whole of the wiring:
    ///
    /// <list type="bullet">
    /// <item>A change in speed from the previous word or subdivision reaches the rail. The first
    /// word of a faster line is red, while its next word is neutral at the same speed.</item>
    /// <item>A PREVIEW line carries the same hues as an active one and is dimmed by the line dim
    /// rather than by anything of its own, which is free only because the bands live inside the
    /// display's dimmed content container.</item>
    /// <item>The FLASHLIGHT fades EVERY band. Missing one leaks the shape of a line the mod is meant
    /// to be hiding, which is gameplay information and not a cosmetic bug.</item>
    /// <item>The bands TILE the line and keep it exactly as wide as the single flat track did, so
    /// cutting the rail up cannot move a character.</item>
    /// </list>
    ///
    /// <para>The fixture is five two-word lines with three tie groups of speed: one fast line (line
    /// 1, which is also line 0's preview at the start of the map), one breathy line (line 4), three
    /// typical ones. Cross-checked in <c>UnderlinePaceTest</c>, where the same shape is built from
    /// the same numbers.</para>
    /// </summary>
    public partial class TestSceneTypeBeatUnderlineHue : OsuTestScene
    {
        private const int fast_line = 1;
        private const int slow_line = 4;

        private DrawableTypeBeatRuleset drawableRuleset = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        private TypingEngine engine => ((TypeBeatPlayfield)drawableRuleset.Playfield).Engine;
        private LyricStage stage => drawableRuleset.ChildrenOfType<LyricStage>().Single();
        private LyricLineDisplay display(int line) => stage.DisplayAt(line)!;

        private static Color4 neutral => UnderlinePace.NeutralColour;

        private Color4 bandColour(int line, int band) => display(line).PaceTrackColour(band).TopLeft.SRGB;

        /// <summary>
        /// "aa bb" sung over two words of <paramref name="wordMs"/> each, with the line's BOUNDARY
        /// left far past its vocals (up to the next line's start). Only the sung times decide the
        /// pace; the generous boundary is so a line does not seal itself out from under the scene
        /// while the steps run on a real-time clock.
        /// </summary>
        private static LyricLine twoWords(double start, double wordMs, double endTime)
        {
            double singEnd = start + 2 * wordMs;

            return new LyricLine
            {
                RawText = "aa bb",
                StartTime = start,
                EndTime = endTime,
                SingEndTime = singEnd,
                Units = new[]
                {
                    new TimedUnit { Text = "aa", StartTime = start, EndTime = start + wordMs },
                    new TimedUnit { Text = "bb", StartTime = start + wordMs, EndTime = singEnd },
                },
            };
        }

        [TearDownSteps]
        public void RestorePaceSettings() => AddStep("restore pace defaults", () =>
        {
            config.SetValue(TypeBeatRulesetSetting.PaceColourMode, PaceColourMode.MapRelative);
            config.SetValue(TypeBeatRulesetSetting.PaceColourOpacityCurve, 0f);
            config.SetValue(TypeBeatRulesetSetting.PaceColourMaxChange, 100f);
            config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, true);
        });

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("create drawable ruleset", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.PaceColourMode, PaceColourMode.AccelerationBased);
                config.SetValue(TypeBeatRulesetSetting.PaceColourMaxChange, 100f);
                config.SetValue(TypeBeatRulesetSetting.PaceColourOpacityCurve, 0f);
                config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, true);
                var ruleset = new TypeBeatRuleset();

                // Line 1 is the fast one and line 4 the breathy one; the rest are typical.
                // The BOUNDARIES are pushed far out (line 0 owns the first ten minutes) because the
                // scene clock runs on real time and is shared by every test in the fixture: a line
                // that sealed itself out from under a later test would change which display is the
                // active one mid-assertion. The SUNG times, which are the only thing the pace reads,
                // are the same three tie groups UnderlinePaceTest builds.
                var lines = new[]
                {
                    twoWords(0, 2000, 600000),
                    twoWords(700000, 200, 800000),
                    twoWords(900000, 2000, 1000000),
                    twoWords(1100000, 2000, 1200000),
                    twoWords(1300000, 10000, 2000000),
                };

                var beatmap = new Beatmap
                {
                    HitObjects = lines.Select((line, i) => (Rulesets.Objects.HitObject)new TypeBeatHitObject
                    {
                        StartTime = line.StartTime,
                        LineIndex = i,
                        Line = line,
                        Granularity = TimingGranularity.Word,
                    }).ToList(),
                };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>());

                Child = drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(playable);
            });

            AddUntilStep("first line active", () => engine.ActiveLineIndex == 0);

            // The fixture's own shape, asserted rather than trusted: every line is "aa bb", so every
            // one is cut into exactly two bands (the word plus its gap, then the last word).
            AddAssert("every line is two bands over five cells", () =>
                Enumerable.Range(0, 5).All(k => display(k).CellCount == 5
                                                && display(k).PaceTrackCount == 2
                                                && display(k).PaceTrackRange(0) == (0, 3)
                                                && display(k).PaceTrackRange(1) == (3, 5)));
        }

        [Test]
        public void TestPaceModeAndSensitivityChangeDuringPlay()
        {
            float width = 0;
            AddStep("record lyric width", () => width = display(fast_line).FullOnScreenWidth);
            AddAssert("equal fast neighbours start neutral", () => bandColour(fast_line, 1) == neutral);
            AddStep("use map-relative pace", () => config.SetValue(TypeBeatRulesetSetting.PaceColourMode, PaceColourMode.MapRelative));
            AddUntilStep("both fast words are fully red", () =>
                Enumerable.Range(0, 2).All(b => bandColour(fast_line, b) == UnderlinePace.ColourForRank(1)));
            AddAssert("both slow words are fully green", () =>
                Enumerable.Range(0, 2).All(b => bandColour(slow_line, b) == UnderlinePace.ColourForRank(0)));
            AddAssert("lyric geometry unchanged", () => display(fast_line).FullOnScreenWidth == width);
            Color4 linear = default;
            AddStep("record linear opacity", () => linear = bandColour(0, 0));
            AddStep("use exponential opacity", () => config.SetValue(TypeBeatRulesetSetting.PaceColourOpacityCurve, 100f));
            AddUntilStep("opacity decreases without hue changes", () => bandColour(0, 0).A < linear.A
                && bandColour(0, 0).R == linear.R && bandColour(0, 0).G == linear.G && bandColour(0, 0).B == linear.B);
            AddStep("restore linear opacity", () => config.SetValue(TypeBeatRulesetSetting.PaceColourOpacityCurve, 0f));
            AddUntilStep("linear opacity restored", () => bandColour(0, 0) == linear);
            AddStep("lower maximum change to 25%", () => config.SetValue(TypeBeatRulesetSetting.PaceColourMaxChange, 25f));
            AddUntilStep("typical words now reach full red", () => bandColour(0, 0) == UnderlinePace.ColourForRank(1));
            AddStep("hide pace colours", () => config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, false));
            AddUntilStep("underlines neutral", () => bandColour(fast_line, 1) == neutral);
            AddStep("switch modes while hidden", () => config.SetValue(TypeBeatRulesetSetting.PaceColourMode, PaceColourMode.AccelerationBased));
            AddAssert("underlines remain neutral", () => bandColour(fast_line, 0) == neutral);
            AddStep("show pace colours again", () => config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, true));
            AddUntilStep("acceleration colours restored", () => bandColour(fast_line, 0) == UnderlinePace.ColourForRank(1)
                && bandColour(fast_line, 1) == neutral);
        }

        /// <summary>
        /// An evenly sung map has next to no colour against its own average, whichever cells a mod has the player type:
        /// the original script, or one letter of each syllable.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestMapAverageCountsTheCellsBeingTyped(bool polyglot)
        {
            AddStep("an even map with the mod", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.PaceColourMode, PaceColourMode.MapRelative);

                var ruleset = new TypeBeatRuleset();
                var mods = new Mod[] { polyglot ? new TypeBeatModPolyglot() : new TypeBeatModShorthand() };
                var beatmap = new Beatmap();
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
                beatmap.BeatmapInfo.Metadata.Language = BeatmapLanguage.Korean;

                for (int i = 0; i < 3; i++)
                {
                    double start = i * 700000;

                    beatmap.HitObjects.Add(new TypeBeatHitObject
                    {
                        StartTime = start, LineIndex = i, Granularity = TimingGranularity.Word,
                        Line = new LyricLine
                        {
                            RawText = "annyeong sesang", Original = "\uc548\ub155 \uc138\uc0c1", StartTime = start, EndTime = start + 690000, SingEndTime = start + 20000,
                            Units = new[]
                            {
                                new TimedUnit { Text = "annyeong", Original = "\uc548\ub155", StartTime = start, EndTime = start + 10000 },
                                new TimedUnit { Text = "sesang", Original = "\uc138\uc0c1", StartTime = start + 10000, EndTime = start + 20000 },
                            },
                        },
                    });
                }

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, mods);
                Child = drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(playable, mods);
            });

            AddUntilStep("first line active", () => engine.ActiveLineIndex == 0);
            AddAssert("the mod is on", () => polyglot ? engine.Polyglot : engine.Shorthand);
            AddAssert("every line has bands", () => Enumerable.Range(0, 3).All(k => display(k).PaceTrackCount > 0));

            // The same cells are typed over each word, so all that is left is the pause charged between the lines.
            AddAssert("no band is far from neutral", () => Enumerable.Range(0, 3)
                .SelectMany(k => Enumerable.Range(0, display(k).PaceTrackCount).Select(b => distance(bandColour(k, b), neutral))).Max(), () => Is.LessThan(0.15f));

            static float distance(Color4 a, Color4 b) => new[] { a.R - b.R, a.G - b.G, a.B - b.B, a.A - b.A }.Max(Math.Abs);
        }

        /// <summary>
        /// The Flashlight mod hides the rail by fading it, and the rail is now several drawables. Every
        /// one of them has to fade, in BOTH seams: a band left lit outlines a line the mod is meant to
        /// be hiding.
        /// </summary>
        [Test]
        public void TestFlashlightFadesEveryBandAndBringsThemAllBack()
        {
            AddStep("hide the fast line for flashlight", () => display(fast_line).HideForFlashlight());

            AddUntilStep("every band went dark", () =>
                Enumerable.Range(0, 2).All(b => display(fast_line).PaceTrackAlpha(b) == 0f));

            AddStep("light a window on it", () => display(fast_line).SetFlashlightWindow(new LineWindow(0, 3, false, false), showSweep: true));

            AddUntilStep("every band came back", () =>
                Enumerable.Range(0, 2).All(b => display(fast_line).PaceTrackAlpha(b) == 1f));

            // And the other seam's "no sweep" arm (a line lit only by the window's spill, which does
            // not get the playhead rail) takes every band down too.
            AddStep("light it without the sweep", () => display(fast_line).SetFlashlightWindow(new LineWindow(0, 3, false, false), showSweep: false));

            AddUntilStep("every band went dark again", () =>
                Enumerable.Range(0, 2).All(b => display(fast_line).PaceTrackAlpha(b) == 0f));
        }

        /// <summary>
        /// Cutting the rail into bands must not move a character or resize a line. The bands tile the
        /// line exactly (no hole at either end, none in the middle), and the display is still as wide
        /// as every cell's slot laid end to end, which is the same pin the space-error-dot, freestyle
        /// and flashlight-cue-in scenes carry for their own overlays.
        /// </summary>
        [Test]
        public void TestTheBandsTileTheLineAndLeaveItsWidthAlone()
        {
            AddAssert("the bands tile every line", () =>
            {
                for (int k = 0; k < 5; k++)
                {
                    var d = display(k);

                    if (Math.Abs(d.PaceTrackX(0)) > 0.01f)
                        return false;

                    float covered = 0;

                    for (int b = 0; b < d.PaceTrackCount; b++)
                    {
                        if (Math.Abs(d.PaceTrackX(b) - covered) > 0.01f)
                            return false;

                        covered += d.PaceTrackWidth(b);
                    }

                    if (Math.Abs(covered - d.FullSweepWidth) > 0.01f)
                        return false;
                }

                return true;
            });

            // Measured on the lines the song has not reached: the ACTIVE line's sung glow is 6px
            // wide, centred on the playhead and deliberately not AlwaysPresent, so it inflates that
            // one line's auto-size box by up to half its width while it is lit. That is pre-existing
            // and orthogonal; the lines below carry the pin exactly.
            AddAssert("every unsung line is still its full width", () =>
                Enumerable.Range(1, 4).All(k => Math.Abs(display(k).DrawWidth - display(k).FullOnScreenWidth) < 0.01f));

            // Even with the whole rail faded out: the bands are AlwaysPresent for exactly this, and
            // the auto-size box would otherwise collapse onto whatever is currently lit, snapping
            // the line sideways as the flashlight window slides.
            // On the preview line, which is the one off the active line that is actually on screen
            // (the stack only shows three at a time, so the rest sit at alpha 0 and their transforms
            // do not run).
            AddStep("fade the preview line's rail out", () => display(fast_line).HideForFlashlight());

            AddUntilStep("its rail is dark", () =>
                Enumerable.Range(0, display(fast_line).PaceTrackCount).All(b => display(fast_line).PaceTrackAlpha(b) == 0f));

            AddAssert("the line did not move", () =>
                Math.Abs(display(fast_line).DrawWidth - display(fast_line).FullOnScreenWidth) < 0.01f);
        }
    }
}
