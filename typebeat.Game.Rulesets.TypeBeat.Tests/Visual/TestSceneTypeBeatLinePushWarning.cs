// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatLinePushWarning : OsuTestScene
    {
        private DrawableTypeBeatRuleset drawableRuleset = null!;
        private ManualClock songClock = null!;
        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)drawableRuleset.Playfield;
        private TypingEngine engine => playfield.Engine;
        private LinePushWarning warning => drawableRuleset.Overlays.ChildrenOfType<LinePushWarning>().Single();
        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [TearDownSteps]
        public void RestoreSettings() => AddStep("restore warning defaults", () =>
        {
            config.SetValue(TypeBeatRulesetSetting.LinePushWarningEdges, false);
            config.SetValue(TypeBeatRulesetSetting.LyricOffsetMs, 0d);
            config.SetValue(TypeBeatRulesetSetting.ManualNewlines, true);
        });

        private void load(double grace = 0, bool pinned = false, bool manual = true, bool enabled = true)
        {
            AddStep("create gameplay with screen-edge warning", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.LinePushWarningEdges, enabled);
                config.SetValue(TypeBeatRulesetSetting.LyricOffsetMs, 0d);
                config.SetValue(TypeBeatRulesetSetting.ManualNewlines, manual);
                var ruleset = new TypeBeatRuleset();
                var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;
                addLine(beatmap, 0, "ab", 1000, 6000, 1000, 2000, grace);
                addLine(beatmap, 1, "cd", 6000, 30000, 6100, 9000, 0);
                Mod[] mods = pinned ? new Mod[] { new TypeBeatModFletcher() } : Array.Empty<Mod>();
                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, mods);
                songClock = new ManualClock { CurrentTime = 0 };
                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(songClock),
                    Child = drawableRuleset = new DrawableTypeBeatRuleset(ruleset, playable, mods),
                };
            });
            AddUntilStep("warning loaded", () => drawableRuleset.IsLoaded && warning.IsLoaded);
        }

        private static void addLine(Beatmap map, int index, string text, double start, double end, double unitStart, double unitEnd, double grace)
        {
            map.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = text, StartTime = start, EndTime = end, SingEndTime = unitEnd, SealGraceMs = grace,
                    Units = new[] { new TimedUnit { Text = text, StartTime = unitStart, EndTime = unitEnd } },
                },
            });
        }

        private void at(string caption, double time) => AddStep(caption, () => songClock.CurrentTime = time);
        private bool alphaIs(float value) => Math.Abs(warning.Alpha - value) < 0.0001f;

        [Test]
        public void PinnedCaretHasNoBorrowedTimeWarning()
        {
            load(pinned: true);
            at("before immediate handoff", 5750);
            AddUntilStep("pinned line cannot warn", () => engine.ActiveLineIndex == 0 && engine.DragCutoffAt == null && alphaIs(0));
            at("pinned handoff", 6000);
            AddUntilStep("no warning after immediate handoff", () => engine.ActiveLineIndex == 1 && alphaIs(0));
        }

        [Test]
        public void LyricOffsetAndSeekingUseTheTypingClock()
        {
            load();
            AddStep("delay lyrics by 200ms", () => config.SetValue(TypeBeatRulesetSetting.LyricOffsetMs, 200d));
            at("audio halfway through grace", 6750);
            AddUntilStep("warning uses offset lyric time", () => alphaIs(ScreenEdgeWarning.MAX_ALPHA * 550 / 1500));
            at("seek back before warning", 6100);
            AddUntilStep("seek reconstructs transparency", () => alphaIs(0));
            at("seek forward into warning", 6950);
            AddUntilStep("seek reconstructs current urgency", () => alphaIs(0.2f));
            AddWaitStep("frozen clock stays stable", 3);
            AddAssert("pause cannot advance the fade", () => alphaIs(0.2f));
            AddAssert("overlay covers the screen independently of lyric bounds", () => Vector2.Distance(warning.DrawSize, drawableRuleset.DrawSize) < 0.01f);
        }
    }
}
