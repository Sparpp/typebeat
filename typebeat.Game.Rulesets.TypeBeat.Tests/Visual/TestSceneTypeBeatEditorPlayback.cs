// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using osu.Framework.Timing;
using osu.Framework.Utils;
using osuTK;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Components;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The editor bottom bar's playback-speed section: a rounded slider plus a typeable whole-percent
    /// box, with no play/pause button (Space and the transport shortcuts toggle playback).
    /// </summary>
    public partial class TestSceneTypeBeatEditorPlayback : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>(),
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Playback";

            addLine(beatmap, 0, "hello world", 1000, 3000, 3000);
            addLine(beatmap, 1, "second line", 3000, 5000, 5000);

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, string text, double start, double end, double singEnd)
        {
            var line = new LyricLine
            {
                RawText = text,
                StartTime = start,
                EndTime = end,
                SingEndTime = singEnd,
                Units = new[] { new TimedUnit { Text = text, StartTime = start, EndTime = singEnd } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Line = line,
                Granularity = TimingGranularity.Line,
            });
        }

        [Test]
        public void TestSliderEndsAndDefault()
        {
            AddUntilStep("playback section present", () => playback().IsLoaded);

            clickSliderAtFraction(0.98f);
            AddUntilStep("slider right end is 200 percent", () =>
                playback().Tempo.Value == PlaybackControl.MAX_TEMPO && playback().SpeedField.Text == "200%");

            clickSliderAtFraction(0.02f);
            AddUntilStep("slider left end is the audio floor", () =>
                playback().Tempo.Value == PlaybackControl.MIN_TEMPO
                && playback().SpeedField.Text == $"{PlaybackControl.MIN_TEMPO * 100:0}%");

            AddAssert("the floor is 6 percent, not 1, because BASS tempo throws below it", () =>
                PlaybackControl.MIN_TEMPO == 0.06);

            AddStep("right-click the slider", () =>
            {
                InputManager.MoveMouseTo(slider());
                InputManager.PressButton(MouseButton.Right);
                InputManager.ReleaseButton(MouseButton.Right);
            });
            AddUntilStep("right-click resets to 100 percent", () =>
                playback().Tempo.Value == 1.0 && playback().SpeedField.Text == "100%");
        }

        /// <summary>
        /// Backlog 469: a small button right of the percent box puts a non-100 percent speed back to
        /// 100 percent. It is dimmed (disabled) while the speed is already 100 percent.
        /// </summary>
        [Test]
        public void TestResetButtonRestoresFullSpeed()
        {
            AddUntilStep("playback section present", () => playback().IsLoaded);

            AddAssert("disabled at 100 percent", () => !playback().ResetButton.Enabled.Value);

            enterSpeed("63");
            AddUntilStep("speed is 63 percent", () =>
                Precision.AlmostEquals(playback().Tempo.Value, 0.63, 1e-6) && playback().SpeedField.Text == "63%");
            AddAssert("enabled away from 100 percent", () => playback().ResetButton.Enabled.Value);

            AddStep("click the reset button", () =>
            {
                InputManager.MoveMouseTo(playback().ResetButton);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("reset to 100 percent", () =>
                playback().Tempo.Value == 1.0 && playback().SpeedField.Text == "100%");
            AddAssert("clock rate back to 1x", () => Precision.AlmostEquals(((IAdjustableClock)EditorClock).Rate, 1.0, 1e-3));
            AddAssert("disabled again", () => !playback().ResetButton.Enabled.Value);

            clickSliderAtFraction(0.98f);
            AddUntilStep("speed is 200 percent", () => playback().Tempo.Value == PlaybackControl.MAX_TEMPO);
            AddStep("click the reset button", () =>
            {
                InputManager.MoveMouseTo(playback().ResetButton);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("reset from the slider's end too", () =>
                playback().Tempo.Value == 1.0 && playback().SpeedField.Text == "100%");
        }

        [Test]
        public void TestTypedValuesClampRoundAndRevert()
        {
            AddUntilStep("playback section present", () => playback().IsLoaded);

            enterSpeed("150");
            AddUntilStep("150 means 150 percent", () =>
                playback().Tempo.Value == 1.5 && playback().SpeedField.Text == "150%");

            enterSpeed("150%");
            AddUntilStep("a percent sign is accepted", () =>
                playback().Tempo.Value == 1.5 && playback().SpeedField.Text == "150%");

            enterSpeed("0");
            AddUntilStep("0 clamps up to the floor", () =>
                playback().Tempo.Value == PlaybackControl.MIN_TEMPO);

            enterSpeed("999");
            AddUntilStep("999 clamps down to 200", () =>
                playback().Tempo.Value == PlaybackControl.MAX_TEMPO && playback().SpeedField.Text == "200%");

            enterSpeed("abc");
            AddUntilStep("garbage reverts to the current value", () =>
                playback().Tempo.Value == PlaybackControl.MAX_TEMPO && playback().SpeedField.Text == "200%");
        }

        [Test]
        public void TestEditorClockRateFollowsTheTempo()
        {
            AddUntilStep("playback section present", () => playback().IsLoaded);

            AddAssert("clock runs at 1x initially", () => Precision.AlmostEquals(((IAdjustableClock)EditorClock).Rate, 1.0, 1e-3));

            enterSpeed("200");
            AddUntilStep("clock rate follows to 2x", () => Precision.AlmostEquals(((IAdjustableClock)EditorClock).Rate, 2.0, 1e-3));

            enterSpeed("150");
            AddUntilStep("clock rate follows to 1.5x", () => Precision.AlmostEquals(((IAdjustableClock)EditorClock).Rate, 1.5, 1e-3));
        }

        [Test]
        public void TestSpaceStillTogglesPlayback()
        {
            AddUntilStep("playback section present", () => playback().IsLoaded);

            AddStep("pause", () => EditorClock.Stop());
            AddAssert("paused", () => !EditorClock.IsRunning);

            AddStep("press space", () => InputManager.Key(Key.Space));
            AddUntilStep("playing", () => EditorClock.IsRunning);

            AddStep("press space again", () => InputManager.Key(Key.Space));
            AddAssert("paused again", () => !EditorClock.IsRunning);
        }

        [Test]
        public void TestTheShortcutsChangeTheSpeedButNotWhileTyping()
        {
            AddUntilStep("playback section present", () => playback().IsLoaded);

            AddStep("Shift + >", () => withShift(() => InputManager.Key(Key.Period)));
            AddAssert("a step faster", () => Precision.AlmostEquals(playback().Tempo.Value, 1.0 + PlaybackControl.SPEED_STEP));
            AddStep("Shift + < twice", () => withShift(() =>
            {
                InputManager.Key(Key.Comma);
                InputManager.Key(Key.Comma);
            }));
            AddAssert("two steps slower", () => Precision.AlmostEquals(playback().Tempo.Value, 1.0 - PlaybackControl.SPEED_STEP));
            AddStep("the same keys without Shift", () =>
            {
                InputManager.Key(Key.Period);
                InputManager.Key(Key.Comma);
                InputManager.Key(Key.Comma);
            });
            AddAssert("do nothing", () => Precision.AlmostEquals(playback().Tempo.Value, 1.0 - PlaybackControl.SPEED_STEP));

            AddStep("hold Shift + <", () =>
            {
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.PressKey(Key.Comma);
            });
            AddUntilStep("goes all the way down", () => playback().Tempo.Value == PlaybackControl.MIN_TEMPO);
            AddStep("let go", () =>
            {
                InputManager.ReleaseKey(Key.Comma);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });

            AddStep("click into a text box", () =>
            {
                InputManager.MoveMouseTo(playback().SpeedField);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("typing", () => playback().SpeedField.HasFocus);
            AddStep("Shift + >", () => withShift(() => InputManager.Key(Key.Period)));
            // A key press can reach the shortcuts ahead of the character it types.
            AddStep("the shortcut past the text box", () =>
            {
                var bindings = InputManager.ChildrenOfType<GlobalActionContainer>().First();
                bindings.TriggerPressed(GlobalAction.EditorIncreasePlaybackSpeed);
                bindings.TriggerReleased(GlobalAction.EditorIncreasePlaybackSpeed);
            });
            AddAssert("speed left alone", () => playback().Tempo.Value == PlaybackControl.MIN_TEMPO);

            void withShift(System.Action action)
            {
                InputManager.PressKey(Key.ShiftLeft);
                action();
                InputManager.ReleaseKey(Key.ShiftLeft);
            }
        }

        [Test]
        public void TestScrollingOverTheSectionChangesTheSpeedInsteadOfSeeking()
        {
            double time = 0;

            AddUntilStep("playback section present", () => playback().IsLoaded);
            AddStep("seek to 2 s", () => EditorClock.Seek(2000));
            AddUntilStep("seeked", () => EditorClock.CurrentTime == 2000);
            AddStep("hover the slider", () => InputManager.MoveMouseTo(slider()));
            AddStep("scroll up two notches", () => InputManager.ScrollVerticalBy(2));
            AddAssert("speed went up a step a notch", () => Precision.AlmostEquals(playback().Tempo.Value, 1.0 + 2 * PlaybackControl.SPEED_STEP));
            AddStep("scroll down three notches", () => InputManager.ScrollVerticalBy(-3));
            AddAssert("and down again", () => Precision.AlmostEquals(playback().Tempo.Value, 1.0 - PlaybackControl.SPEED_STEP));
            AddStep("a trackpad's small scrolls", () =>
            {
                for (int i = 0; i < 10; i++)
                    InputManager.ScrollVerticalBy(0.1f);
            });
            AddAssert("add up instead of being lost", () => Precision.AlmostEquals(playback().Tempo.Value, 1.0));
            AddAssert("the playhead never moved", () => EditorClock.CurrentTime == 2000);

            AddStep("hover the time display at the other end of the bar instead", () =>
            {
                time = EditorClock.CurrentTime;
                InputManager.MoveMouseTo(Editor.ChildrenOfType<TimeInfoContainer>().Single());
            });
            AddStep("scroll there", () => InputManager.ScrollVerticalBy(-1));
            AddUntilStep("which still seeks", () => EditorClock.CurrentTime != time);
            AddAssert("and leaves the speed alone", () => Precision.AlmostEquals(playback().Tempo.Value, 1.0));
        }

        /// <summary>The framework gives a dragged slider the keys, and one under the pointer takes Left and Right as well.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestArrowKeysSeekAfterTheSpeedWasSet(bool byDragging)
        {
            double tempo = 0;

            AddUntilStep("playback section present", () => playback().IsLoaded);
            AddStep("seek to 2 s", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2000);
            });
            AddUntilStep("seeked", () => EditorClock.CurrentTime == 2000);
            AddStep("point at the slider", () => InputManager.MoveMouseTo(slider().DragNub));

            if (byDragging)
            {
                AddStep("press", () => InputManager.PressButton(MouseButton.Left));
                AddStep("drag it to a slower speed", () => InputManager.MoveMouseTo(slider().ScreenSpaceDrawQuad.TopLeft + new Vector2(20, slider().ScreenSpaceDrawQuad.Height / 2)));
                AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
                AddAssert("slower", () => playback().Tempo.Value < 0.9);
                AddStep("point elsewhere", () => InputManager.MoveMouseTo(Editor.ScreenSpaceDrawQuad.Centre));
            }

            AddStep("press Left", () =>
            {
                tempo = playback().Tempo.Value;
                InputManager.Key(Key.Left);
            });
            AddUntilStep("the song went back", () => EditorClock.CurrentTime < 2000);
            AddAssert("at the same speed", () => playback().Tempo.Value == tempo);
        }

        private PlaybackControl playback() => Editor.ChildrenOfType<PlaybackControl>().Single();

        private PlaybackControl.SpeedSlider slider() => playback().Slider;

        /// <summary>Click on the slider's track at a fraction of its width (0 = left edge, 1 = right edge).</summary>
        private void clickSliderAtFraction(float fraction)
        {
            AddStep($"click slider at {fraction:0.00}", () =>
            {
                var q = slider().ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(q.TopLeft + new Vector2(q.Width * fraction, q.Height * 0.5f));
                InputManager.Click(MouseButton.Left);
            });
        }

        /// <summary>Focus the speed box, type a value and commit it with Enter.</summary>
        private void enterSpeed(string text)
        {
            AddStep($"enter '{text}'", () =>
            {
                InputManager.MoveMouseTo(playback().SpeedField);
                InputManager.Click(MouseButton.Left);
                playback().SpeedField.Text = text;
                InputManager.Key(Key.Enter);
            });
        }
    }
}
