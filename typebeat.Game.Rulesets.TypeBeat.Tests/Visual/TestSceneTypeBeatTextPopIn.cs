// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Colour;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatTextPopIn : OsuTestScene
    {
        private DrawableTypeBeatRuleset drawableRuleset = null!;
        private ManualClock songClock = null!;
        private TypingEngine engine => ((TypeBeatPlayfield)drawableRuleset.Playfield).Engine;
        private LyricStage stage => drawableRuleset.ChildrenOfType<LyricStage>().Single();
        private LyricLineDisplay display => stage.DisplayAt(0)!;
        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;
        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [TearDownSteps]
        public void RestoreSettings() => AddStep("restore pop-in defaults", () =>
        {
            config.SetValue(TypeBeatRulesetSetting.PaceBarReveal, PaceBarRevealMode.Build);
            config.SetValue(TypeBeatRulesetSetting.JudgementColouredBars, false);
            config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, true);
            config.SetValue(TypeBeatRulesetSetting.ApproachBars, false);
            config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.FadeIn);
            config.SetValue(TypeBeatRulesetSetting.PaceColourGradient, 0f);
            config.SetValue(TypeBeatRulesetSetting.SyllableFadeInDuration, TypeBeatRulesetConfigManager.DEFAULT_SYLLABLE_FADE_IN_DURATION_MS);
            config.SetValue(TypeBeatRulesetSetting.SyllableBrightness, 60f);
            config.SetValue(TypeBeatRulesetSetting.TextPopIn, true);
            config.SetValue(TypeBeatRulesetSetting.CaretSmoothing, TypeBeatRulesetConfigManager.DEFAULT_CARET_SMOOTHING_MS);
            config.SetValue(TypeBeatRulesetSetting.TextPopInAmount, TypeBeatRulesetConfigManager.DEFAULT_TEXT_POP_IN_AMOUNT);
            config.SetValue(TypeBeatRulesetSetting.ApproachBars, true);
            // Both gates are open here (pop-in on, bars on), so the alignments accept their defaults.
            config.SetValue(TypeBeatRulesetSetting.IndicatorAlignment, TypeBeatRulesetConfigManager.DEFAULT_ALIGNMENT_PERCENT);
            config.SetValue(TypeBeatRulesetSetting.ApproachBarAlignment, TypeBeatRulesetConfigManager.DEFAULT_ALIGNMENT_PERCENT);
        });

        /// <summary>
        /// Put both alignments back on the Great window's centre. A gated alignment refuses a value
        /// (backlog 475), so open both gates first; <see cref="load"/> sets the gates it wants afterwards.
        /// </summary>
        private void centreAlignments()
        {
            config.SetValue(TypeBeatRulesetSetting.ApproachBars, true);
            config.SetValue(TypeBeatRulesetSetting.TextPopIn, true);
            config.SetValue(TypeBeatRulesetSetting.IndicatorAlignment, TypeBeatRulesetConfigManager.DEFAULT_ALIGNMENT_PERCENT);
            config.SetValue(TypeBeatRulesetSetting.ApproachBarAlignment, TypeBeatRulesetConfigManager.DEFAULT_ALIGNMENT_PERCENT);
        }

        private void load(string text, bool hardRock = false, bool splitStretch = false, LyricLine? source = null, bool easy = false)
        {
            AddStep("create lyrics with pop-in", () =>
            {
                centreAlignments();
                config.SetValue(TypeBeatRulesetSetting.PaceBarReveal, PaceBarRevealMode.Build);
                config.SetValue(TypeBeatRulesetSetting.JudgementColouredBars, false);
                config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, true);
                config.SetValue(TypeBeatRulesetSetting.ApproachBars, false);
                config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.None);
                config.SetValue(TypeBeatRulesetSetting.PaceColourGradient, 100f);
                config.SetValue(TypeBeatRulesetSetting.SyllableFadeInDuration, 100f);
                config.SetValue(TypeBeatRulesetSetting.TextPopInAmount, TypeBeatRulesetConfigManager.DEFAULT_TEXT_POP_IN_AMOUNT);
                config.SetValue(TypeBeatRulesetSetting.TextPopIn, true);
                config.SetValue(TypeBeatRulesetSetting.SyllableBrightness, 50f);
                // The caret checks watch the playhead; a new install's None draws none (backlog 465).
                config.SetValue(TypeBeatRulesetSetting.SungCaretStyle, CaretStyle.Line);
                var ruleset = new TypeBeatRuleset();
                Mod[] mods = hardRock ? new Mod[] { new TypeBeatModHardRock() } : easy ? new Mod[] { new TypeBeatModEasy() } : Array.Empty<Mod>();
                var line = source ?? new LyricLine
                {
                    RawText = text, StartTime = 0, EndTime = 6000, SingEndTime = 5000,
                    Units = new[]
                    {
                        new TimedUnit
                        {
                            Text = text, StartTime = 1000, EndTime = 5000,
                            SyllableBoundaries = splitStretch ? new[] { 2000.0 } : Array.Empty<double>(),
                            SyllableSplits = splitStretch ? new[] { 3 } : Array.Empty<int>(),
                        },
                    },
                };
                var beatmap = new Beatmap
                {
                    HitObjects = new List<Rulesets.Objects.HitObject>
                    {
                        new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word },
                    },
                };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, mods);
                songClock = new ManualClock { CurrentTime = 0 };
                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(songClock),
                    Child = drawableRuleset = new DrawableTypeBeatRuleset(ruleset, playable, mods),
                };
            });
            AddUntilStep("lyrics loaded", () => drawableRuleset.IsLoaded && stage.IsLoaded && display.IsLoaded);
        }

        private bool colourIs(int index, Color4 colour) => display.CellColour(index).Equals((ColourInfo)colour);
        private void at(string text, Func<double> time) => AddStep(text, () => songClock.CurrentTime = time());

        [Test]
        public void PopInPreservesJudgementFeedback()
        {
            load("cat");
            at("first target", () => 1000);
            AddUntilStep("first character available", () => display.CellVisualScale(0) == 1 && engine.ActiveLineIndex == 0);
            AddStep("type a Great", () => engine.ProcessKey('c', songClock.CurrentTime));
            AddUntilStep("judgement pulse preserved", () => display.CellVisualScale(0) > 1);
            AddStep("disable pop-in during pulse", () => config.SetValue(TypeBeatRulesetSetting.TextPopIn, false));
            AddAssert("pulse still present", () => display.CellVisualScale(0) > 1);
            at("feedback settles", () => 1140);
            AddUntilStep("normal typed size restored", () => display.CellVisualScale(0) == 1);
            AddAssert("judgement stays Great", () => display.Line.Cells[0].JudgedTier, () => Is.EqualTo(JudgementType.Great));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OverdoneCaretAndHighlightsFollowTheEditorSubdivisions(bool hardRock)
        {
            load("", hardRock, source: NonVisual.SubdivisionAlignmentTest.OverdoneLine());
            AddStep("disable caret smoothing for exact boundary checks", () => config.SetValue(TypeBeatRulesetSetting.CaretSmoothing, 0f));
            AddAssert("live timing uses editor cuts", () => engine.AlignSubdivisionTargets);
            at("ver subdivision onset", () => 185008.333333);
            AddUntilStep("caret reaches v at the editor boundary", () => caretAtCell(5));
            at("done subdivision onset", () => 186008.333333);
            AddUntilStep("caret reaches d at the editor boundary", () => caretAtCell(8));
            at("done Great window opens", () => 186008.333333 - engine.Windows.GreatEarly);
            AddUntilStep("d lights at its subdivision window", () => colourIs(8, TypeBeatStyle.SungCharForBrightness(50)));
            AddAssert("held letters have not opened their own windows", () => colourIs(9, TypeBeatStyle.UntypedChar) && display.CellVisualScale(9) == LyricLineDisplay.TEXT_POP_IN_MIN_SCALE);
            // The suffix is judged on the open syllable span, not on the held vowel before it, so it
            // lights with the syllable under the span rule and keeps its own targets under HR.
            if (!hardRock)
            {
                AddAssert("ne lights with the syllable it is judged on", () => colourIs(19, TypeBeatStyle.SungCharForBrightness(50)) && colourIs(20, TypeBeatStyle.SungCharForBrightness(50)));
                at("done syllable centre", () => 186008.333333);
                AddUntilStep("ne finishes popping in at the syllable's centre", () => display.CellVisualScale(19) == 1 && display.CellVisualScale(20) == 1);
            }
            else
                AddAssert("ne waits for its own targets under HR", () => colourIs(19, TypeBeatStyle.UntypedChar) && colourIs(20, TypeBeatStyle.UntypedChar)
                    && display.CellVisualScale(19) == LyricLineDisplay.TEXT_POP_IN_MIN_SCALE && display.CellVisualScale(20) == LyricLineDisplay.TEXT_POP_IN_MIN_SCALE);
            at("first held o target", () => 186008.333333 + 4625.0 / 13);
            AddUntilStep("held o lights and finishes pop-in at its corrected window", () => colourIs(9, TypeBeatStyle.SungCharForBrightness(50)) && display.CellVisualScale(9) == 1);
            AddAssert("next held o remains grey", () => colourIs(10, TypeBeatStyle.UntypedChar));
            at("last held o window opens", () => display.Line.Cells[18].TargetTime - engine.Windows.GreatEarly);
            AddUntilStep("final o lights", () => colourIs(18, TypeBeatStyle.SungCharForBrightness(50)));
            if (!hardRock)
            {
                AddAssert("ne is still lit with the final o", () => colourIs(19, TypeBeatStyle.SungCharForBrightness(50)) && colourIs(20, TypeBeatStyle.SungCharForBrightness(50)));
                at("seek back before the syllable approach", () => 186008.333333 - engine.Windows.GreatEarly - LyricLineDisplay.TEXT_POP_IN_DURATION_MS - 1);
                AddUntilStep("suffix returns to small grey text", () => colourIs(19, TypeBeatStyle.UntypedChar) && colourIs(20, TypeBeatStyle.UntypedChar)
                    && display.CellVisualScale(19) == LyricLineDisplay.TEXT_POP_IN_MIN_SCALE && display.CellVisualScale(20) == LyricLineDisplay.TEXT_POP_IN_MIN_SCALE);
                at("suffix syllable tail", () => 190633.333333 + engine.Windows.GreatLate);
                AddUntilStep("suffix stays lit through the syllable window", () => colourIs(19, TypeBeatStyle.SungCharForBrightness(50)) && colourIs(20, TypeBeatStyle.SungCharForBrightness(50)));
                at("suffix window closes", () => 190633.333333 + engine.Windows.GreatLate + LyricLineDisplay.INDICATOR_RELEASE_DURATION_MS);
                AddUntilStep("suffix highlight closes", () => colourIs(19, TypeBeatStyle.UntypedChar) && colourIs(20, TypeBeatStyle.UntypedChar));
            }
            else
            {
                AddAssert("HR leaves ne on their own character windows", () => colourIs(19, TypeBeatStyle.UntypedChar) && colourIs(20, TypeBeatStyle.UntypedChar));
                at("n character window opens", () => display.Line.Cells[19].TargetTime - engine.Windows.GreatEarly);
                AddUntilStep("n lights on its own under HR", () => colourIs(19, TypeBeatStyle.SungCharForBrightness(50)) && colourIs(20, TypeBeatStyle.UntypedChar));
                at("e character window opens", () => display.Line.Cells[20].TargetTime - engine.Windows.GreatEarly);
                AddUntilStep("e lights on its own under HR", () => colourIs(20, TypeBeatStyle.SungCharForBrightness(50)));
            }
        }

        private bool caretAtCell(int index) => Vector2.Distance(stage.SungCaretPosition,
            display.ToSpaceOfOtherDrawable(display.SungPositionPoint(index), stage)) < 0.01;

        [TestCase(false, "meeeeeee", false)]
        [TestCase(false, "heyyyyy", true)]
        [TestCase(true, "hello", false)]
        public void CharacterTimingUsesEachCharactersGreatWindow(bool hardRock, string text, bool splitStretch)
        {
            load(text, hardRock, splitStretch);
            int index = splitStretch ? 3 : 0;
            AddAssert("live timing mode selected", () => engine.HardRockFromMod == hardRock && (!splitStretch || display.Line.IsCharTimedStretch(index)));
            at("character target", () => display.Line.Cells[index].TargetTime);
            AddUntilStep("current character full size and lit", () => display.CellVisualScale(index) == 1 && colourIs(index, TypeBeatStyle.SungCharForBrightness(50)));
            AddAssert("next character still approaching", () => display.CellVisualScale(index + 1) == LyricLineDisplay.TEXT_POP_IN_MIN_SCALE && colourIs(index + 1, TypeBeatStyle.UntypedChar));
            at("next character target", () => display.Line.Cells[index + 1].TargetTime);
            AddUntilStep("next character lights separately", () => display.CellVisualScale(index + 1) == 1 && colourIs(index + 1, TypeBeatStyle.SungCharForBrightness(50)));
            at("past previous character's Great window", () => Math.Max(display.Line.Cells[index + 1].TargetTime,
                display.Line.Cells[index].TargetTime + engine.Windows.GreatLate + LyricLineDisplay.INDICATOR_RELEASE_DURATION_MS));
            AddUntilStep("previous point window has closed", () => colourIs(index, TypeBeatStyle.UntypedChar));
            AddStep("disable visual effect", () => config.SetValue(TypeBeatRulesetSetting.TextPopIn, false));
            AddAssert("per-character light persists independently", () => colourIs(index + 1, TypeBeatStyle.SungCharForBrightness(50)) && colourIs(index + 2, TypeBeatStyle.UntypedChar));
        }
    }
}
