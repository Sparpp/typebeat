// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Input.Bindings;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Shift with the wheel over the lyric strip pans its view sideways (a tenth of the window a notch)
    /// rather than zooming it, never seeking the editor clock; the plain wheel still zooms, a horizontal
    /// wheel pans too, and the pan follows the binding when it is moved to another modifier. A mouse
    /// wheel turned with Shift reaches the strip as a horizontal scroll (the framework converts it), and
    /// a touchpad's precise Shift scroll stays vertical and goes through the binding, so both are covered.
    /// </summary>
    public partial class TestSceneLyricStripScrollPan : EditorTestScene
    {
        private const double pan_step = 0.1;
        private const double zoom_step = 1.2;
        private const double paused_at = 2000;

        private readonly List<(int action, KeyCombination combination)> removedBindings = new List<(int, KeyCombination)>();
        private bool rebound;

        private double viewStartBefore;
        private double windowBefore;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>(),
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Strip pan";

            addLine(beatmap, 0, "hello world", 1000, 3000);
            addLine(beatmap, 1, "second line", 3000, 5000);

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, string text, double start, double end)
        {
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = end,
                    Units = new[] { new TimedUnit { Text = text, StartTime = start, EndTime = end } },
                },
                Granularity = TimingGranularity.Line,
            });
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddUntilStep("strip present and sized", () => Editor.ChildrenOfType<LyricTimeline>().SingleOrDefault() is LyricTimeline s && s.IsLoaded && s.DrawWidth > 0);
            AddStep("pause the clock", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(paused_at);
            });
            AddUntilStep("clock settled", () => EditorClock.CurrentTime == paused_at);
            AddStep("point at the strip", () => InputManager.MoveMouseTo(strip()));
        }

        public override void TearDownSteps()
        {
            AddStep("release modifiers", () =>
            {
                InputManager.ReleaseKey(Key.ShiftLeft);
                InputManager.ReleaseKey(Key.AltLeft);
            });
            AddStep("restore the pan bindings", () =>
            {
                if (!rebound)
                    return;

                Realm.Write(r =>
                {
                    foreach (var binding in panBindings(r).ToArray())
                        r.Remove(binding);

                    foreach (var (action, combination) in removedBindings)
                        r.Add(new RealmKeyBinding((GlobalAction)action, combination));
                });

                removedBindings.Clear();
                rebound = false;
            });

            base.TearDownSteps();
        }

        [Test]
        public void TestShiftWheelPansWithoutZoomingOrSeeking()
        {
            noteTheView();
            AddStep("shift + wheel down", () => withKey(Key.ShiftLeft, () => InputManager.ScrollVerticalBy(-1)));
            AddUntilStep("view moved later by a tenth of the window", () => isNear(viewStart(), viewStartBefore + pan_step * windowBefore));
            AddAssert("window length unchanged", () => isNear(windowLength(), windowBefore));
            AddAssert("clock unchanged", () => EditorClock.CurrentTime == paused_at && !EditorClock.IsRunning);

            noteTheView();
            AddStep("shift + wheel up two notches", () => withKey(Key.ShiftLeft, () => InputManager.ScrollVerticalBy(2)));
            AddUntilStep("view moved earlier by two tenths", () => isNear(viewStart(), viewStartBefore - 2 * pan_step * windowBefore));
            AddAssert("window length unchanged", () => isNear(windowLength(), windowBefore));
            AddAssert("clock unchanged", () => EditorClock.CurrentTime == paused_at);
        }

        [Test]
        public void TestPreciseShiftScrollPansThroughTheBinding()
        {
            noteTheView();
            AddStep("shift + half a notch down, precise", () => withKey(Key.ShiftLeft, () => InputManager.ScrollVerticalBy(-0.5f, true)));
            AddUntilStep("view moved later by a twentieth of the window", () => isNear(viewStart(), viewStartBefore + 0.5 * pan_step * windowBefore));
            AddAssert("window length unchanged", () => isNear(windowLength(), windowBefore));
            AddAssert("clock unchanged", () => EditorClock.CurrentTime == paused_at && !EditorClock.IsRunning);
        }

        [Test]
        public void TestPlainWheelStillZooms()
        {
            noteTheView();
            AddStep("wheel up", () => InputManager.ScrollVerticalBy(1));
            AddUntilStep("window zoomed in a step", () => isNear(windowLength(), windowBefore / zoom_step));
            AddAssert("clock unchanged", () => EditorClock.CurrentTime == paused_at);
        }

        [Test]
        public void TestHorizontalWheelPans()
        {
            noteTheView();
            AddStep("wheel right", () => InputManager.ScrollHorizontalBy(-1));
            AddUntilStep("view moved later by a tenth of the window", () => isNear(viewStart(), viewStartBefore + pan_step * windowBefore));
            AddAssert("window length unchanged", () => isNear(windowLength(), windowBefore));
            AddAssert("clock unchanged", () => EditorClock.CurrentTime == paused_at);
        }

        [Test]
        public void TestReboundToAltWheel()
        {
            AddStep("bind the pan to alt + wheel", () =>
            {
                Realm.Write(r =>
                {
                    foreach (var binding in panBindings(r).ToArray())
                    {
                        removedBindings.Add((binding.ActionInt, binding.KeyCombination));
                        r.Remove(binding);
                    }

                    r.Add(new RealmKeyBinding(GlobalAction.EditorScrollLeft, new KeyCombination(InputKey.Alt, InputKey.MouseWheelUp)));
                    r.Add(new RealmKeyBinding(GlobalAction.EditorScrollRight, new KeyCombination(InputKey.Alt, InputKey.MouseWheelDown)));
                });

                rebound = true;
            });
            AddUntilStep("bindings reloaded", () => loadedBindings().Any(b => Convert.ToInt32(b.Action) == (int)GlobalAction.EditorScrollRight
                                                                               && b.KeyCombination.Keys.Contains(InputKey.Alt)));

            noteTheView();
            AddStep("alt + wheel down", () => withKey(Key.AltLeft, () => InputManager.ScrollVerticalBy(-1)));
            AddUntilStep("view moved later by a tenth of the window", () => isNear(viewStart(), viewStartBefore + pan_step * windowBefore));
            AddAssert("window length unchanged", () => isNear(windowLength(), windowBefore));

            AddAssert("clock unchanged", () => EditorClock.CurrentTime == paused_at);

            noteTheView();
            AddStep("shift + precise scroll up", () => withKey(Key.ShiftLeft, () => InputManager.ScrollVerticalBy(1, true)));
            AddUntilStep("no longer bound, so it zooms", () => isNear(windowLength(), windowBefore / zoom_step));
        }

        // The container's mapping list is not public; read it to know the realm write has been picked up.
        private IEnumerable<IKeyBinding> loadedBindings()
        {
            var container = InputManager.ChildrenOfType<GlobalActionContainer>().First();
            var field = typeof(KeyBindingContainer).GetField("KeyBindings", BindingFlags.Instance | BindingFlags.NonPublic)!;
            return (IEnumerable<IKeyBinding>?)field.GetValue(container) ?? Enumerable.Empty<IKeyBinding>();
        }

        private IQueryable<RealmKeyBinding> panBindings(Realms.Realm r) =>
            r.All<RealmKeyBinding>().Where(b => b.RulesetName == null && b.Variant == null
                                                && (b.ActionInt == (int)GlobalAction.EditorScrollLeft || b.ActionInt == (int)GlobalAction.EditorScrollRight));

        private void noteTheView() => AddStep("note the view", () =>
        {
            viewStartBefore = viewStart();
            windowBefore = windowLength();
        });

        private void withKey(Key key, Action action)
        {
            InputManager.PressKey(key);
            action();
            InputManager.ReleaseKey(key);
        }

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private double viewStart() => strip().TimeAt(0);

        private double windowLength() => strip().TimeAt(strip().DrawWidth) - strip().TimeAt(0);

        private static bool isNear(double actual, double expected) => Math.Abs(actual - expected) < 0.5;
    }
}
