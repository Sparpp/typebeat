// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The editor's left and right keys seek, and with Shift held they seek four times as far. Since the two
    /// seeks became rebindable actions, Shift with the key no longer matched the action's binding (a binding
    /// matches its modifiers exactly), so the fast seek did nothing at all.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneEditorShiftSeek : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>
                {
                    new TypeBeatHitObject
                    {
                        StartTime = 1000,
                        LineIndex = 0,
                        Granularity = Beatmaps.TimingGranularity.Word,
                        Line = new Beatmaps.LyricLine
                        {
                            RawText = "hello world",
                            StartTime = 1000,
                            EndTime = 60000,
                            SingEndTime = 2800,
                            Units = new[]
                            {
                                new Beatmaps.TimedUnit { Text = "hello", StartTime = 1000, EndTime = 1900, Source = Beatmaps.TimingSource.Explicit },
                                new Beatmaps.TimedUnit { Text = "world", StartTime = 1900, EndTime = 2800, Source = Beatmaps.TimingSource.Explicit },
                            },
                        },
                    },
                },
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;

            return beatmap;
        }

        [Test]
        public void TestShiftSeeksFourTimesAsFar()
        {
            double plain = 0;

            AddStep("to the start", () => EditorClock.Seek(0));
            AddUntilStep("at the start", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(0));

            AddStep("right", () => InputManager.Key(Key.Right));
            AddAssert("seeked forwards", () => EditorClock.CurrentTimeAccurate, () => Is.GreaterThan(0));
            AddStep("note how far", () => plain = EditorClock.CurrentTimeAccurate);

            AddStep("to the start", () => EditorClock.Seek(0));
            AddUntilStep("at the start", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(0));

            AddStep("shift and right", () =>
            {
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.Key(Key.Right);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });
            AddAssert("seeked four times as far", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(plain * 4).Within(1));

            AddStep("shift and left", () =>
            {
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.Key(Key.Left);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });
            AddAssert("back at the start", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(0).Within(1));
        }

        [Test]
        public void TestAPlainSeekHappensOnce()
        {
            double once = 0;

            AddStep("to the start", () => EditorClock.Seek(0));
            AddUntilStep("at the start", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(0));

            // Measured on the clock itself: a press which seeked twice would still double itself on the next one.
            AddStep("step once on the clock", () => EditorClock.SeekForward(true));
            AddStep("note how far", () => once = EditorClock.CurrentTimeAccurate);
            AddAssert("one step goes somewhere", () => once, () => Is.GreaterThan(0));
            AddStep("to the start", () => EditorClock.Seek(0));
            AddUntilStep("at the start", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(0));

            AddStep("right", () => InputManager.Key(Key.Right));
            AddAssert("one step", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(once).Within(1));
            AddStep("right again", () => InputManager.Key(Key.Right));

            // The key and the action it is bound to both reach the editor; only one of them may seek.
            AddAssert("each press is one step", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(once * 2).Within(1));
        }
    }
}
