// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using NUnit.Framework;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Tests.Visual;
using osuTK.Input;
using osuTK;
using typebeat.Game.Screens.Edit.Components.Menus;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneEditorBpm : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.ControlPointInfo.Add(123.456, new TimingControlPoint { BeatLength = 500 });
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "hello world",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 3000,
                    Units = new[]
                    {
                        new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 1900 },
                        new TimedUnit { Text = "world", StartTime = 2000, EndTime = 3000 },
                    },
                },
            });
            return beatmap;
        }

        [Test]
        public void TimingControlsCommitAndUndo()
        {
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("timing loaded", () => Editor.ChildrenOfType<TimingScreen>().Any(s => s.IsLoaded));
            AddUntilStep("BPM field loaded", () => Editor.ChildrenOfType<FormTextBox>().Any(b => b.Caption.ToString() == "BPM" && b.IsLoaded));
            AddStep("enter decimal BPM", () => field("BPM").Current.Value = "137.123456");
            AddStep("apply", () => click("Apply"));
            AddUntilStep("decimal BPM applied", () => Math.Abs(EditorBeatmap.ControlPointInfo.TimingPoints.Single().BPM - 137.123456) < 1e-8);
            AddAssert("lyric timings stay put", () => ((TypeBeatHitObject)EditorBeatmap.HitObjects[0]).Line.StartTime == 1000);
            AddStep("undo", () => Editor.Undo());
            AddUntilStep("BPM restored", () => EditorBeatmap.ControlPointInfo.TimingPoints.Single().BPM == 120);
            AddUntilStep("field follows undo", () => field("BPM").Current.Value == "120");
        }

        [Test]
        public void AWholeBpmReadsAsItWasTyped()
        {
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("BPM field loaded", () => Editor.ChildrenOfType<FormTextBox>().Any(b => b.Caption.ToString() == "BPM" && b.IsLoaded));
            AddStep("enter 98", () => field("BPM").Current.Value = "98");
            AddStep("apply", () => click("Apply"));
            AddUntilStep("applied", () => EditorBeatmap.ControlPointInfo.TimingPoints.Single().BeatLength, () => Is.EqualTo(60000 / 98d));
            AddAssert("the field says 98", () => field("BPM").Current.Value, () => Is.EqualTo("98"));
        }

        [Test]
        public void TheTappedBpmIsAppliedWhenTheTappingEnds()
        {
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("BPM field loaded", () => Editor.ChildrenOfType<FormTextBox>().Any(b => b.Caption.ToString() == "BPM" && b.IsLoaded));
            AddStep("start tapping", () => click("Tap BPM"));
            AddUntilStep("the song plays", () => EditorClock.IsRunning);

            for (int i = 0; i < 3; i++)
            {
                AddStep("tap", () => InputManager.Key(Key.Space));
                AddWaitStep("wait", 3);
            }

            AddAssert("nothing is applied yet", () => EditorBeatmap.ControlPointInfo.TimingPoints.Single().BPM, () => Is.EqualTo(120));

            string tapped = string.Empty;
            AddStep("stop tapping", () =>
            {
                tapped = field("BPM").Current.Value;
                InputManager.Key(Key.Escape);
            });
            AddUntilStep("the section has the tapped BPM", () => tapped != "120" && field("BPM").Current.Value == tapped
                                                                 && Math.Abs(EditorBeatmap.ControlPointInfo.TimingPoints.Single().BPM - double.Parse(tapped, CultureInfo.InvariantCulture)) < 1e-6);

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("one step back to the old one", () => EditorBeatmap.ControlPointInfo.TimingPoints.Single().BPM == 120);
        }

        [Test]
        public void ASectionAddedAtThePlayheadTakesTheBpmJustTyped()
        {
            AddStep("a second section", () =>
            {
                EditorBeatmap.BeginChange();
                EditorBeatmap.ControlPointInfo.Add(4000, new TimingControlPoint { BeatLength = 400 });
                EditorBeatmap.EndChange();
            });
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("BPM field loaded", () => Editor.ChildrenOfType<FormTextBox>().Any(b => b.Caption.ToString() == "BPM" && b.IsLoaded));

            AddStep("add one with nothing typed", () =>
            {
                EditorClock.Seek(5000);
                click("Add at playhead");
            });
            AddUntilStep("it has the BPM that was there", () => EditorBeatmap.ControlPointInfo.TimingPoints.Count == 3 && EditorBeatmap.ControlPointInfo.TimingPointAt(5000).BPM == 150);

            AddStep("choose the first section", () => sections().Current.Value = EditorBeatmap.ControlPointInfo.TimingPoints[0]);
            AddStep("type a BPM and add one at 6000", () =>
            {
                field("BPM").Current.Value = "98";
                click("Apply");
                EditorClock.Seek(6000);
            });
            AddStep("add", () => click("Add at playhead"));
            AddUntilStep("it has the typed BPM", () => EditorBeatmap.ControlPointInfo.TimingPoints.Count == 4 && Math.Abs(EditorBeatmap.ControlPointInfo.TimingPointAt(6001).BPM - 98) < 1e-6);

            AddStep("choose the first section again", () => sections().Current.Value = EditorBeatmap.ControlPointInfo.TimingPoints[0]);
            AddStep("go to 4500", () => EditorClock.Seek(4500));
            AddStep("add", () => click("Add at playhead"));
            AddUntilStep("another choice of section forgets it", () => EditorBeatmap.ControlPointInfo.TimingPoints.Count == 5 && EditorBeatmap.ControlPointInfo.TimingPointAt(4500).BPM == 150);
        }

        [Test]
        public void UndoingAMoveKeepsTheSectionChosen()
        {
            AddStep("three sections", () =>
            {
                EditorBeatmap.BeginChange();
                EditorBeatmap.ControlPointInfo.Add(4000, new TimingControlPoint { BeatLength = 400 });
                EditorBeatmap.ControlPointInfo.Add(8000, new TimingControlPoint { BeatLength = 300 });
                EditorBeatmap.EndChange();
            });
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("timing loaded", () => Editor.ChildrenOfType<FormDropdown<TimingControlPoint?>>().SingleOrDefault()?.IsLoaded == true);
            AddStep("choose the third", () => sections().Current.Value = EditorBeatmap.ControlPointInfo.TimingPoints[2]);

            AddStep("move it", () => click("Offset +1 ms"));
            AddAssert("moved", () => EditorBeatmap.ControlPointInfo.TimingPoints[2].Time, () => Is.EqualTo(8001));
            AddStep("undo", () => Editor.Undo());
            AddUntilStep("undone", () => EditorBeatmap.ControlPointInfo.TimingPoints[2].Time, () => Is.EqualTo(8000));
            AddUntilStep("the third is still chosen", () => sections().Current.Value == EditorBeatmap.ControlPointInfo.TimingPoints[2] && field("Offset (ms)").Current.Value == "8000");

            AddStep("redo", () => Editor.Redo());
            AddUntilStep("so after redo", () => EditorBeatmap.ControlPointInfo.TimingPoints[2].Time == 8001 && sections().Current.Value == EditorBeatmap.ControlPointInfo.TimingPoints[2]);

            AddStep("change its tempo", () => click("BPM +0.1"));
            AddAssert("the first section is as it was", () => EditorBeatmap.ControlPointInfo.TimingPoints[0].BPM, () => Is.EqualTo(120));
        }

        [Test]
        public void OverlayAndSnapAreSeparateModes()
        {
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricTimeline>().Any(s => s.IsLoaded));
            AddAssert("lyric grid starts hidden", () => lyricGrid().Alpha == 0);
            AddStep("enable overlay", () => Editor.TimingToggle(TimingMenuItems.OVERLAY_GRID).Press());
            AddUntilStep("overlay on", () => Editor.TimingToggle(TimingMenuItems.OVERLAY_GRID).State.Value);
            AddUntilStep("grid draws over lyrics", () => lyricGrid().IsPresent && lyricGrid().ChildrenOfType<Box>().Any(b => b.Alpha > 0));
            AddStep("hide overlay", () => Editor.TimingToggle(TimingMenuItems.OVERLAY_GRID).Press());
            AddUntilStep("lyric grid hidden", () => !lyricGrid().IsPresent);
            AddStep("show overlay again", () => Editor.TimingToggle(TimingMenuItems.OVERLAY_GRID).Press());
            AddUntilStep("grid reappears", () => lyricGrid().IsPresent && lyricGrid().ChildrenOfType<Box>().Any(b => b.Alpha > 0));
            AddAssert("snap still off", () => !Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID).State.Value);
            AddAssert("reference takes no input", () => Editor.ChildrenOfType<TimingGrid>().All(g => !g.HandlePositionalInput));
            AddStep("enable snapping", () => Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID).Press());
            AddUntilStep("snapping on", () => Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID).State.Value);
        }

        [Test]
        public void EmptyMapCanCreateItsFirstTimingPoint()
        {
            AddStep("remove timing", () => EditorBeatmap.ControlPointInfo.Clear());
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("timing fields loaded", () => Editor.ChildrenOfType<TimingScreen>().Any(s => s.ChildrenOfType<FormTextBox>().Count(b => b.IsLoaded) == 3));
            AddAssert("default BPM", () => field("BPM").Current.Value == "120");
            AddAssert("default meter", () => field("Beats per bar").Current.Value == "4");
            AddStep("create first point", () => click("Apply"));
            AddUntilStep("timing exists", () => EditorBeatmap.ControlPointInfo.TimingPoints.Count == 1);
        }

        [Test]
        public void WordEdgeDragSnapsOnlyWhenEnabled()
        {
            AddUntilStep("word strip loaded", () => Editor.ChildrenOfType<LyricTimeline>().Any(s => s.IsLoaded));
            AddStep("select lyric line", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SelectedLine.Value = (TypeBeatHitObject)EditorBeatmap.HitObjects[0]);
            AddStep("enable snapping", () => Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID).Press());
            dragWordEnd(1900, 1840);
            AddUntilStep("end on grid", () => Math.Abs(wordEnd() - EditorBeatmap.ControlPointInfo.GetClosestSnappedTime(1840, Editor.BeatDivisor)) < 0.001);
            AddStep("disable snapping", () => Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID).Press());
            dragWordEnd(() => wordEnd(), 1810);
            AddUntilStep("end follows cursor freely", () => Math.Abs(wordEnd() - 1810) < 0.01);
        }

        [Test]
        public void NoteLengthsStaySynchronizedAcrossTabs()
        {
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricTimeline>().Any(s => s.IsLoaded));
            AddStep("choose half notes", () => Editor.SelectSubdivision(-2));
            AddAssert("half note selected", () => Editor.TimingMenu.CurrentSubdivision == -2);
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("timing loaded", () => Editor.ChildrenOfType<TimingScreen>().Any(s => s.IsLoaded));
            AddAssert("still half notes on the timing tab", () => Editor.TimingMenu.CurrentSubdivision == -2);
            AddStep("choose eighth notes", () => Editor.SelectSubdivision(2));
            AddAssert("beat divisor follows", () => Editor.BeatDivisor == 2);
            AddStep("back to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddAssert("eighth note selected", () => Editor.TimingMenu.CurrentSubdivision == 2);
        }

        [Test]
        public void MetronomeFollowsPlaybackAndPauses()
        {
            var ticks = new List<(int beat, double time)>();
            int count = 0;
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricTimeline>().Any(s => s.IsLoaded));
            AddStep("listen for ticks", () => Editor.ChildrenOfType<EditorMetronome>().Single().Ticked += beat => ticks.Add((beat, EditorClock.CurrentTime)));
            AddStep("whole-note grid", () => Editor.SelectSubdivision(-4));
            AddStep("enable metronome", () => Editor.TimingToggle(TimingMenuItems.METRONOME).Press());
            AddStep("play from start", () => { EditorClock.Seek(0); EditorClock.Start(); });
            AddUntilStep("hear two beats", () => ticks.Count >= 2);
            AddAssert("ticks follow BPM and fractional offset", () => ticks.All(t =>
            {
                double index = Math.Round((t.time - 123.456) / 500);
                return t.beat == (int)index % 4 && Math.Abs(t.time - (123.456 + index * 500)) < 16;
            }));
            AddStep("pause playback", () => { EditorClock.Stop(); count = ticks.Count; });
            AddWaitStep("wait while paused", 5);
            AddAssert("pause is silent", () => ticks.Count == count);
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("timing tab loaded", () => Editor.ChildrenOfType<TimingScreen>().Any(s => s.IsLoaded));
            AddAssert("metronome stays enabled on the timing tab", () => Editor.TimingToggle(TimingMenuItems.METRONOME).State.Value);
            AddAssert("only one metronome across tabs", () => Editor.ChildrenOfType<EditorMetronome>().Count() == 1);
            AddStep("disable metronome", () => Editor.TimingToggle(TimingMenuItems.METRONOME).Press());
            // Rewound first: a slow run can already be past any fixed time when playback paused.
            AddStep("rewind", () => EditorClock.Seek(0));
            AddUntilStep("rewound", () => EditorClock.CurrentTime < 100);
            AddStep("resume playback", () => EditorClock.Start());
            AddUntilStep("pass several beats", () => EditorClock.CurrentTime > 1400);
            AddAssert("disabled metronome silent", () => ticks.Count == count);
            AddStep("stop playback", () => EditorClock.Stop());
        }

        [Test]
        public void CaretSnapSharesTheTimingMenuAndStateAcrossTabs()
        {
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricTimeline>().Any(s => s.IsLoaded));
            AddAssert("caret snap sits right after grid snap", () =>
            {
                var items = Editor.TimingMenu.Items.ToList();
                return items.IndexOf(Editor.TimingToggle(TimingMenuItems.SNAP_TO_CARET)) == items.IndexOf(Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID)) + 1
                       && !Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID).State.Value && Editor.TimingToggle(TimingMenuItems.SNAP_TO_CARET).State.Value;
            });
            AddStep("disable caret snap", () => Editor.TimingToggle(TimingMenuItems.SNAP_TO_CARET).Press());
            AddAssert("lyric magnet disabled", () => !Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SnapToCaret.Value);
            AddStep("open timing", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("timing tab loaded", () => Editor.ChildrenOfType<TimingScreen>().Any(s => s.IsLoaded));
            AddAssert("menu shows caret off", () => !Editor.TimingToggle(TimingMenuItems.SNAP_TO_CARET).State.Value);
            AddStep("enable caret snap in timing", () => Editor.TimingToggle(TimingMenuItems.SNAP_TO_CARET).Press());
            AddAssert("lyric magnet enabled", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SnapToCaret.Value);
            AddStep("back to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddAssert("compose magnet follows", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SnapToCaret.Value);
            AddAssert("grid snap remains independent", () => !Editor.TimingToggle(TimingMenuItems.SNAP_TO_GRID).State.Value);
        }

        private TimingGrid lyricGrid() => Editor.ChildrenOfType<LyricTimeline>().Single().ChildrenOfType<TimingGrid>().Single();

        private double wordEnd() => ((TypeBeatHitObject)EditorBeatmap.HitObjects[0]).Line.Units[0].EndTime;
        private void dragWordEnd(double from, double to) => dragWordEnd(() => from, to);
        private void dragWordEnd(Func<double> from, double to)
        {
            Vector2 at(double time)
            {
                var strip = Editor.ChildrenOfType<LyricTimeline>().Single();
                return strip.ToScreenSpace(new Vector2(strip.PositionOf(time), strip.DrawHeight / 2));
            }
            AddStep("hover edge", () => InputManager.MoveMouseTo(at(from() - 1)));
            AddStep("press edge", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start drag", () => InputManager.MoveMouseTo(at(from() - 150)));
            AddStep("drag edge", () => InputManager.MoveMouseTo(at(to)));
            AddStep("release edge", () => InputManager.ReleaseButton(MouseButton.Left));
        }

        private FormDropdown<TimingControlPoint?> sections() => Editor.ChildrenOfType<TimingScreen>().Single().ChildrenOfType<FormDropdown<TimingControlPoint?>>().Single();
        private FormTextBox field(string caption) => Editor.ChildrenOfType<TimingScreen>().Single().ChildrenOfType<FormTextBox>().Single(b => b.Caption.ToString() == caption);

        private void click(string text)
        {
            var button = Editor.ChildrenOfType<RoundedButton>().First(b => b.Text.ToString() == text && b.IsPresent);
            InputManager.MoveMouseTo(button);
            InputManager.Click(MouseButton.Left);
        }
    }
}
