// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Review flags on the word strip: while placing, no gesture on the strip or the line boundaries band changes the
    /// map; dragging a word's edge shows where it was dragged to and makes a flag with that time; a click on empty
    /// space only seeks; a press picks what is under it, backing elements counting as nothing; pins follow their words,
    /// lines and windows; and the owner opens a flag from its pin while every other press on the strip edits as always.
    /// </summary>
    public partial class TestSceneEditorReviewTimeline : EditorTestScene
    {
        private ReviewTestSetup server = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [Resolved]
        private Storage storage { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>(),
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Review timeline";

            // The first line is the one ReviewTestSetup's flags were placed on: "hello" from 1000 to 1900, here with a
            // subdivision at 1400 to grab. The gap between the lines is empty space.
            addLine(beatmap, 0, 1000, 3000, Array.Empty<BackingVocal>(),
                new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 1900, SyllableBoundaries = new[] { 1400.0 } },
                new TimedUnit { Text = "world", StartTime = 2000, EndTime = 2900 });

            // The second carries everything else the strip lets a mapper grab: two words sharing an edge at 4300, a rest
            // in the first, a hold with a tick, then a subdivision, in the second, and a backing word whose anchor sits on the line's start.
            addLine(beatmap, 1, 3600, 5000, new[] { new BackingVocal("ooh", 4000, 4600, 0) },
                new TimedUnit { Text = "second", StartTime = 3600, EndTime = 4300, SyllableBoundaries = new[] { 3950.0 }, SyllableSplits = new[] { 5 }, Pauses = new[] { new WordPause(3850, 3950, 3) } },
                new TimedUnit
                {
                    Text = "line", StartTime = 4300, EndTime = 4900, SyllableBoundaries = new[] { 4850.0 }, SyllableSplits = new[] { 2 },
                    Objects = new WordObjects { Holds = new[] { new WordHold(1, 4450, 4800) { Ticks = new[] { 4600.0 } } } },
                });

            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, double start, double end, BackingVocal[] backing, params TimedUnit[] words)
        {
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = string.Join(' ', words.Select(w => w.Text)),
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = end,
                    Units = words,
                    BackingVocals = backing,
                },
            });
        }

        public override void SetUpSteps()
        {
            AddStep("serve reviews as a reviewer gets them", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                server = new ReviewTestSetup();
                server.Install(dummyApi);
                ReviewTestSetup.ClearReviewFiles(storage);
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true);

            // The line list sits over the strip; collapsed, the whole strip is in reach.
            AddStep("collapse the line list", () => compose().LineListSidebar.Expanded.Value = false);
            AddUntilStep("collapsed", () => compose().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 1);
            AddStep("put the playhead in the middle of the map", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(3000);
            });
            AddUntilStep("the strip is built and shows the whole map", () => strip().IsLoaded && strip().DrawnBandEndTime(lineAt(0)) != null
                                                                            && strip().TimeAt(0) < 900 && strip().TimeAt(strip().DrawWidth) > 5100);
        }

        [Test]
        public void TestPlacingLocksEveryGestureOnTheStrip()
        {
            int revision = 0;
            string before = string.Empty;

            AddStep("note the map", () =>
            {
                revision = EditorLineSnapshot.For(EditorBeatmap).Revision;
                before = snapshot();
            });

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            everyGesture("a word", () => at(2450, 0.5f), () => at(2700, 0.5f));
            everyGesture("a word's start", () => at(1000, 0.5f, 2), () => at(700, 0.5f));
            everyGesture("a word's end", () => at(1900, 0.5f, -2), () => at(2500, 0.5f));
            everyGesture("a subdivision", () => strip().SyllableHandleOf(lineAt(0), 0, 0).ScreenSpaceDrawQuad.Centre, () => at(1700, 0.5f));
            everyGesture("a line start", () => at(3600, 0.97f), () => at(3200, 0.97f));
            everyGesture("a line band", () => at(2950, 0.97f), () => at(2200, 0.97f));
            everyGesture("the gap between two words", () => at(1950, 0.5f), () => at(2200, 0.5f));
            everyGesture("empty space between the lines", () => at(3300, 0.5f), () => at(3450, 0.5f));
            everyGesture("the backing lane", () => at(2450, 0.1f), () => at(2700, 0.1f));
            everyGesture("a word, into the backing lane", () => at(2450, 0.5f), () => at(2450, 0.1f));
            everyGesture("the edge two words share", () => at(4300, 0.5f), () => at(4150, 0.5f));
            everyGesture("a rest", () => at(3900, 0.5f), () => at(3700, 0.5f));
            everyGesture("a rest's end", () => strip().PauseEndLines.Single().ScreenSpaceDrawQuad.Centre, () => at(4100, 0.5f));
            everyGesture("a hold", () => strip().HoldRegionAt(0).ScreenSpaceDrawQuad.Centre, () => at(4700, 0.5f));
            everyGesture("a hold's end", () => atHold(4800, -1), () => at(4850, 0.5f));
            everyGesture("a hold's tick", () => strip().HoldTickDots.Single().ScreenSpaceDrawQuad.Centre, () => at(4520, 0.5f));
            everyGesture("a backing word", () => backingBlock().ScreenSpaceDrawQuad.Centre, () => at(4400, 0.1f));
            everyGesture("a backing word's end", () => backingBlockEnd(), () => at(4800, 0.1f));
            everyGesture("a backing anchor", () => backingAnchor().ScreenSpaceDrawQuad.Centre, () => at(3700, 0.2f));

            doubleClickBoundariesBand();

            AddStep("select the first line and its second word", () =>
            {
                state().SelectLine(lineAt(0));
                state().SelectUnit(1);
            });
            AddUntilStep("first line active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(0)));
            AddStep("press the editing keys", () =>
            {
                InputManager.MoveMouseTo(at(2450, 0.5f));

                foreach (var key in new[] { Key.D, Key.P, Key.M, Key.Q, Key.Delete, Key.BackSpace })
                    InputManager.Key(key);
            });
            AddStep("call the panel's backing word actions", () =>
            {
                state().SelectLine(lineAt(1));
                state().ToggleBackingWord(0);

                var panel = Editor.ChildrenOfType<ActiveLineDetailPanel>().Single();
                panel.SubdivideSelectedBackingWords(lineAt(1));
                panel.RemoveSelectedBackingVocals(lineAt(1));
            });

            AddWaitStep("let any edit land", 3);
            AddAssert("the lines are unchanged", snapshot, () => Is.EqualTo(before));
            AddAssert("the line snapshot never moved", () => EditorLineSnapshot.For(EditorBeatmap).Revision, () => Is.EqualTo(revision));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);
            AddAssert("and nothing was flagged", () => ReviewSession.UnsentCount, () => Is.Zero);

            // The same double click on the band adds a line once the review stops, so it did reach the band above.
            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddUntilStep("editable again", () => !state().ReadOnly.Value);
            doubleClickBoundariesBand();
            AddUntilStep("the band adds a line", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Count, () => Is.EqualTo(3));
        }

        private void doubleClickBoundariesBand() => AddStep("double click the boundaries band between the lines", () =>
        {
            var band = Editor.ChildrenOfType<LineBoundariesBand>().Single();
            InputManager.MoveMouseTo(band.ToScreenSpace(new Vector2(band.PositionOf(3300), band.DrawHeight / 2)));
            InputManager.Click(MouseButton.Left);
            InputManager.Click(MouseButton.Left);
        });

        [Test]
        public void TestDraggingAWordEndMakesAFlagWithTheDraggedTime()
        {
            ReviewFlagPopover popover = null!;
            double dragged = 0;
            string before = string.Empty;

            AddStep("note the map", () => before = snapshot());
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            AddStep("grab the end of \"hello\"", () =>
            {
                InputManager.MoveMouseTo(at(1900, 0.5f, -2));
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag it past the next word's start", () => InputManager.MoveMouseTo(at(2400, 0.5f)));
            AddUntilStep("a ghost follows the drag, unclamped", () => strip().ReviewDragTime, () => Is.EqualTo(2400).Within(msPerPixel() * 2));
            AddAssert("the word did not move", () => lineAt(0).Line.Units[0].EndTime, () => Is.EqualTo(1900));
            AddStep("note the time and let go", () =>
            {
                dragged = strip().ReviewDragTime!.Value;
                InputManager.ReleaseButton(MouseButton.Left);
            });
            AddAssert("the ghost goes with the drag", () => strip().ReviewDragTime, () => Is.Null);

            AddUntilStep("the popover opens on the word's end", () => (popover = strip().ReviewPopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddUntilStep("above the strip, clear of the word blocks", () => opensAboveTheStrip(popover));
            AddAssert("with the dragged time and too early suggested", () =>
                popover.Target.IsNew && popover.Target.Anchor!.Part == MapReviewWire.PART_END
                                     && popover.Target.DraggedTime == dragged && popover.Kind.Value == ReviewFlagKind.Early);
            AddStep("add it", () => popover.CommitButton.TriggerClick());

            AddUntilStep("one unsent flag", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddAssert("on the end of \"hello\", too early, should be at the dragged time", () =>
            {
                var flag = ReviewSession.VisibleFlags.Single();
                return flag.IsDraft && flag.Part == MapReviewWire.PART_END && flag.WordText == "hello" && flag.AnchorMs == 1900
                       && flag.Kind == MapReviewWire.KIND_EARLY && flag.TargetMs is double target && Math.Abs(target - dragged) < 1;
            });
            AddUntilStep("its pin is on the strip, with a ghost at the time", () =>
                strip().ReviewPinFor(ReviewSession.VisibleFlags.Single().Key) != null && strip().ReviewGhostCount == 1);
            AddAssert("the map is as it was", snapshot, () => Is.EqualTo(before));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);

            AddStep("close any popover", () => strip().ReviewPopoverAnchor.Close());
            AddStep("click the pin", () =>
            {
                InputManager.MoveMouseTo(strip().ReviewPinFor(ReviewSession.VisibleFlags.Single().Key)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the pin opens that flag, not a new one", () => strip().ReviewPopoverAnchor.Popover is ReviewFlagPopover open && open.State.Value == Visibility.Visible
                                                                         && !open.Target.IsNew && open.Target.Key == ReviewSession.VisibleFlags.Single().Key);
            AddUntilStep("above the strip too, its pin uncovered", () => opensAboveTheStrip(strip().ReviewPopoverAnchor.Popover!));
        }

        [Test]
        public void TestAClickOnEmptySpaceSeeksAndFlagsNothing()
        {
            double expected = 0;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            AddStep("click between the lines", () =>
            {
                expected = strip().SnapToGrid(strip().TimeAt(strip().ToLocalSpace(at(3300, 0.5f)).X));
                InputManager.MoveMouseTo(at(3300, 0.5f));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the playhead goes there", () => EditorClock.CurrentTime, () => Is.EqualTo(expected).Within(1));
            AddAssert("no popover", () => !strip().ReviewPopoverAnchor.IsOpen);
            AddAssert("nothing flagged", () => ReviewSession.UnsentCount, () => Is.Zero);

            AddStep("click a word", () =>
            {
                InputManager.MoveMouseTo(at(2450, 0.5f));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("which opens it to be flagged", () => strip().ReviewPopoverAnchor.Popover is ReviewFlagPopover popover && popover.State.Value == Visibility.Visible
                                                               && popover.Target.Anchor?.WordText == "world" && popover.Target.Anchor.Part == MapReviewWire.PART_WHOLE);
            AddAssert("still nothing flagged until it is added", () => ReviewSession.UnsentCount, () => Is.Zero);
        }

        [Test]
        public void TestAPressPicksWhatIsUnderIt()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            clickAndExpect("the subdivision", () => strip().SyllableHandleOf(lineAt(0), 0, 0).ScreenSpaceDrawQuad.Centre,
                a => a.Scope == MapReviewWire.SCOPE_WORD && a.WordText == "hello" && a.Part == MapReviewWire.PART_BOUNDARY && a.BoundaryIndex == 0);
            clickAndExpect("the start of \"hello\"", () => at(1000, 0.5f, 2),
                a => a.Scope == MapReviewWire.SCOPE_WORD && a.WordText == "hello" && a.Part == MapReviewWire.PART_START);
            clickAndExpect("the second line's start", () => at(3600, 0.97f),
                a => a.Scope == MapReviewWire.SCOPE_LINES && a.LineIndex == 1 && a.LineCount == 1);

            // Drawn over the line boundaries: before the backing elements came first, this press opened the line's start.
            AddAssert("the backing anchor sits on the second line's boundary", () =>
                strip().BoundaryHandles[1].ScreenSpaceDrawQuad.Contains(backingAnchor().ScreenSpaceDrawQuad.Centre));
            AddStep("click the backing anchor", () =>
            {
                InputManager.MoveMouseTo(backingAnchor());
                InputManager.Click(MouseButton.Left);
            });
            AddWaitStep("let it open anything it would", 2);
            AddAssert("it picks nothing", () => !strip().ReviewPopoverAnchor.IsOpen);

            double expected = 0;

            AddStep("double click \"world\"", () =>
            {
                expected = strip().SnapToGrid(strip().TimeAt(strip().ToLocalSpace(at(2450, 0.5f)).X));
                InputManager.MoveMouseTo(at(2450, 0.5f));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the playhead goes there", () => EditorClock.CurrentTime, () => Is.EqualTo(expected).Within(1));
            AddAssert("with no popover left open", () => !strip().ReviewPopoverAnchor.IsOpen);

            ReviewFlagPopover popover = null!;
            const double stop = 3600 + TypeBeatEditorOperations.MIN_WORD_SPAN_MS;
            const string both = "\"second\" should end and \"line\" should start at 00:03:605";

            // From either side of the edge, past the start of "second", where the editor stops it.
            foreach (float side in new[] { -2f, 2f })
            {
                AddStep("grab the edge \"second\" and \"line\" share with Shift", () =>
                {
                    InputManager.MoveMouseTo(at(4300, 0.5f) + new Vector2(side, 0));
                    InputManager.PressKey(Key.ShiftLeft);
                    InputManager.PressButton(MouseButton.Left);
                });
                AddStep("drag", () => InputManager.MoveMouseTo(at(3400, 0.5f)));
                AddStep("let go", () =>
                {
                    InputManager.ReleaseButton(MouseButton.Left);
                    InputManager.ReleaseKey(Key.ShiftLeft);
                });
                AddUntilStep("the popover asks for both words", () => (popover = strip().ReviewPopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                                       && popover.Target.DraggedTime == stop && popover.DetailBox.Text == both);
                AddStep("add it", () => popover.CommitButton.TriggerClick());
                AddUntilStep("one flag, as converting an edited copy makes", () => ReviewSession.VisibleFlags.Select(f => (f.WordText, f.Part, f.Kind, f.AnchorMs, f.TargetMs, f.Text)),
                    () => Is.EqualTo(new[] { ("second", MapReviewWire.PART_END, MapReviewWire.KIND_LATE, (double?)4300, (double?)stop, both) }));
                AddAssert("the server would take it", () => ReviewFlagDetail.Refusal(ReviewSession.VisibleFlags[0]) == null);
                AddStep("undo", () => ReviewSession.UndoDraftChange());
                AddAssert("takes it back", () => ReviewSession.UnsentCount, () => Is.Zero);
            }

            AddAssert("and the words are as they were", () => lineAt(1).Line.Units[0].EndTime == 4300 && lineAt(1).Line.Units[1].StartTime == 4300);
        }

        // Past the word's edges and a hold, where the editor stops it too.
        [TestCase(0, 2100, "\"hello\" should have a pause from 00:01:400 to 00:01:880")]
        [TestCase(0, 900, "\"hello\" should have a pause from 00:01:020 to 00:01:400")]
        [TestCase(1, 4600, "\"line\" should have a pause from 00:04:800 to 00:04:850")]
        public void TestShiftDraggingASubdivisionAsksForAPause(int line, double time, string expected)
        {
            double cut = line == 0 ? 1400 : 4850;
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            AddStep("grab the subdivision with Shift", () =>
            {
                InputManager.MoveMouseTo(strip().SyllableHandleOf(lineAt(line), line, 0).ScreenSpaceDrawQuad.Centre);
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag", () => InputManager.MoveMouseTo(at(time, 0.5f)));
            AddStep("let go", () =>
            {
                InputManager.ReleaseButton(MouseButton.Left);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });
            AddUntilStep("the popover asks for a pause", () => (popover = strip().ReviewPopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                               && popover.Kind.Value == ReviewFlagKind.Other && popover.DetailBox.Text == expected);
            AddStep("add it", () => popover.CommitButton.TriggerClick());
            AddUntilStep("one flag, on the whole word", () => ReviewSession.VisibleFlags.Count == 1 && ReviewSession.VisibleFlags[0].Part == MapReviewWire.PART_WHOLE
                                                              && ReviewSession.VisibleFlags[0].Text == expected
                                                              && ReviewFlagDetail.Refusal(ReviewSession.VisibleFlags[0]) == null);
            AddAssert("the subdivision did not move", () => lineAt(line).Line.Units[line].SyllableBoundaries.Single(), () => Is.EqualTo(cut));
        }

        [Test]
        public void TestShiftDraggingASubdivisionStopsAtAPause()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            AddStep("grab the subdivision at the end of the pause with Shift", () =>
            {
                InputManager.MoveMouseTo(strip().SyllableHandleOf(lineAt(1), 0, 0).ScreenSpaceDrawQuad.Centre);
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag into the pause", () => InputManager.MoveMouseTo(at(3700, 0.5f)));
            AddUntilStep("it stays put", () => strip().ReviewDragTime, () => Is.EqualTo(3950));
            AddStep("let go", () =>
            {
                InputManager.ReleaseButton(MouseButton.Left);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });
        }

        [TestCase(Key.ControlLeft)]
        [TestCase(Key.WinLeft)]
        public void TestAModifierClickSelectsWordsAndFlagsNothing(Key modifier)
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("select the first line", () => state().SelectLine(lineAt(0)));
            AddUntilStep("no word of it is selected yet", () => state().ActiveLine.Value == lineAt(0) && state().SelectedUnitIndices.Count == 0);

            double clickedAt = 0;

            foreach (double time in new[] { 1200.0, 2450.0 })
            {
                AddUntilStep("not a double click with the last", () => Time.Current - clickedAt > 500);
                AddStep($"click the word at {time} with {modifier} held", () =>
                {
                    InputManager.MoveMouseTo(at(time, 0.5f));
                    InputManager.PressKey(modifier);
                    InputManager.Click(MouseButton.Left);
                    InputManager.ReleaseKey(modifier);
                    clickedAt = Time.Current;
                });
            }

            AddAssert("both words are selected", () => state().SelectedUnitIndices.OrderBy(i => i), () => Is.EqualTo(new[] { 0, 1 }));
            AddAssert("and nothing opened to be flagged", () => !strip().ReviewPopoverAnchor.IsOpen);
        }

        [Test]
        public void TestDraggingASubdivisionOrALineStartMakesAFlagWithTheDraggedTime()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            dragAndExpect("the subdivision", () => strip().SyllableHandleOf(lineAt(0), 0, 0).ScreenSpaceDrawQuad.Centre, 1600,
                a => a.WordText == "hello" && a.Part == MapReviewWire.PART_BOUNDARY && a.BoundaryIndex == 0);
            AddAssert("the subdivision did not move", () => lineAt(0).Line.Units[0].SyllableBoundaries.Single(), () => Is.EqualTo(1400));

            dragAndExpect("the second line's start", () => at(3600, 0.97f), 3300,
                a => a.Scope == MapReviewWire.SCOPE_LINES && a.LineIndex == 1);
            AddAssert("the line did not move", () => lineAt(1).Line.StartTime, () => Is.EqualTo(3600));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestEveryDragSnapsOntoThePlayheadAndOtherWordsBoundaries()
        {
            Func<Vector2> subdivision = () => strip().SyllableHandleOf(lineAt(0), 0, 0).ScreenSpaceDrawQuad.Centre;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            // The playhead is at 3000, in the gap between the lines, with no word boundary within reach of it.
            dragLandsOn("a subdivision, near the playhead", subdivision, () => at(3000, 0.5f, 5), () => 3000);
            dragLandsOn("a subdivision, near a word's start on the other line", subdivision, () => at(3600, 0.5f, -5), () => 3600);
            dragLandsOn("the end of \"hello\", near the start of \"world\"", () => at(1900, 0.5f, -2), () => at(2000, 0.5f, 6), () => 2000);
            dragLandsOn("the start of \"world\", near the end of \"hello\"", () => at(2000, 0.5f, 2), () => at(1900, 0.5f, -6), () => 1900);
            dragLandsOn("the second line's start, near the end of \"world\"", () => at(3600, 0.97f), () => at(2900, 0.97f, 6), () => 2900);

            // Far from everything, the cursor's own time.
            dragLandsOn("a subdivision, far from everything", subdivision, () => at(2450, 0.5f), () => timeAt(at(2450, 0.5f)));
            dragLandsOn("the end of \"hello\", far from everything", () => at(1900, 0.5f, -2), () => at(2450, 0.5f), () => timeAt(at(2450, 0.5f)));

            // Where the drag began never pulls: not the word's own start, nor the neighbour's end it shares an edge with.
            dragLandsOn("the start of \"hello\", nudged", () => at(1000, 0.5f, 2), () => at(1000, 0.5f, 5), () => timeAt(at(1000, 0.5f, 5)));
            dragLandsOn("the end of \"second\", nudged off the edge it shares", () => at(4300, 0.5f, -2), () => at(4300, 0.5f, 5), () => timeAt(at(4300, 0.5f, 5)));
        }

        /// <summary>
        /// Grabs <paramref name="what"/> and drags it to <paramref name="to"/> by way of a point well clear of the grab, so
        /// the drag has begun however near the grab <paramref name="to"/> is, then checks the time it lands on and lets go.
        /// </summary>
        private void dragLandsOn(string what, Func<Vector2> from, Func<Vector2> to, Func<double> expected)
        {
            AddStep($"grab {what}", () =>
            {
                InputManager.MoveMouseTo(from());
                InputManager.PressButton(MouseButton.Left);
                InputManager.MoveMouseTo(from() - new Vector2(0, 40));
            });
            AddStep("drag", () => InputManager.MoveMouseTo(to()));
            AddUntilStep("it lands where expected", () => strip().ReviewDragTime, () => Is.EqualTo(expected()).Within(0.01));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("one side to flag", () => strip().ReviewPopoverAnchor.Popover?.Target is ReviewFlagTarget { IsNew: true, Note: null });
            closePopover();
        }

        private double timeAt(Vector2 screenSpace) => strip().TimeAt(strip().ToLocalSpace(screenSpace).X);

        [Test]
        public void TestAnUnsentFlagSnapsAlongItsWord()
        {
            long key = 0;
            string before = string.Empty;

            AddStep("note the map", () => before = snapshot());
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("flag the start of \"hello\" too early, should be at 1100", () =>
            {
                var lines = TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();
                var flag = ReviewAnchors.CaptureWord(lines, 0, 0, ReviewFlagPart.Start);

                flag.Kind = MapReviewWire.KIND_EARLY;
                flag.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                flag.TargetMs = 1100;
                key = ReviewSession.AddDraft(flag);
            });
            AddUntilStep("its flag stands on the start", () => strip().ReviewPinFor(key) is Drawable pin && Math.Abs(xOf(pin) - strip().PositionOf(1000)) < 1);

            grabPin(() => key);
            dragPinTo(() => key, 1300);
            AddUntilStep("it snaps to the subdivision, not the cursor", () => xOf(strip().ReviewPinFor(key)!), () => Is.EqualTo(strip().PositionOf(1400)).Within(1));
            dragPinTo(() => key, 1700);
            AddUntilStep("then to the end", () => xOf(strip().ReviewPinFor(key)!), () => Is.EqualTo(strip().PositionOf(1900)).Within(1));
            dragPinTo(() => key, 2450);
            AddWaitStep("let it follow", 2);
            AddAssert("and never off its word", () => xOf(strip().ReviewPinFor(key)!), () => Is.EqualTo(strip().PositionOf(1900)).Within(1));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));

            AddUntilStep("the flag moved to the end, keeping its time, now too late", () =>
            {
                var flag = ReviewSession.VisibleFlags.SingleOrDefault();
                return flag != null && flag.Key == key && flag.Part == MapReviewWire.PART_END && flag.AnchorMs == 1900
                       && flag.TargetMs == 1100 && flag.Kind == MapReviewWire.KIND_LATE;
            });
            AddUntilStep("its flag is there", () => xOf(strip().ReviewPinFor(key)!), () => Is.EqualTo(strip().PositionOf(1900)).Within(1));
            AddAssert("no popover opened", () => !strip().ReviewPopoverAnchor.IsOpen);
            AddAssert("the map is as it was", snapshot, () => Is.EqualTo(before));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);
        }

        /// <summary>
        /// An open flag's "should be at" ghost blinks, over the steady ghosts of the flags around it, so it can be told which is whose.
        /// </summary>
        [Test]
        public void TestTheOpenFlagsGhostBlinks()
        {
            long early = 0;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("flag both ends of \"hello\", each with a time close to the other's", () =>
            {
                var lines = TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();

                var start = ReviewAnchors.CaptureWord(lines, 0, 0, ReviewFlagPart.Start);
                start.Kind = MapReviewWire.KIND_EARLY;
                start.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                start.TargetMs = 1450;
                early = ReviewSession.AddDraft(start);

                var end = ReviewAnchors.CaptureWord(lines, 0, 0, ReviewFlagPart.End);
                end.Kind = MapReviewWire.KIND_LATE;
                end.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                end.TargetMs = 1450;
                ReviewSession.AddDraft(end);
            });
            AddUntilStep("two steady ghosts", () => strip().ReviewGhostCount == 2 && strip().ReviewOpenGhost.Alpha == 0);

            AddStep("open the first flag", () =>
            {
                InputManager.MoveMouseTo(strip().ReviewPinFor(early)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is open", () => strip().ReviewPopoverAnchor.IsOpen && strip().ReviewPopoverAnchor.Target?.Key == early);
            AddUntilStep("its ghost is lit at its time", () => strip().ReviewOpenGhost.Alpha == 1
                                                              && Math.Abs(strip().ToLocalSpace(strip().ReviewOpenGhost.ScreenSpaceDrawQuad.Centre).X - strip().PositionOf(1450)) < 1);
            AddAssert("still two ghosts in all", () => strip().ReviewGhostCount, () => Is.EqualTo(2));
            AddUntilStep("then dims", () => strip().ReviewOpenGhost.Alpha, () => Is.LessThan(0.5f));
            AddUntilStep("and lights up again", () => strip().ReviewOpenGhost.Alpha, () => Is.EqualTo(1));

            AddStep("close it", () => strip().ReviewPopoverAnchor.Close());
            AddUntilStep("none blinks, both steady again", () => strip().ReviewOpenGhost.Alpha == 0 && strip().ReviewGhostCount == 2);
        }

        [Test]
        public void TestSubdivisionAndOtherFlagsStandOnTheWordsCentre()
        {
            long subdivision = 0;
            long other = 0;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("flag \"hello\"'s cut and the whole word", () =>
            {
                var lines = TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();

                var cut = ReviewAnchors.CaptureWord(lines, 0, 0, ReviewFlagPart.Boundary, 0);
                cut.Kind = MapReviewWire.KIND_SUBDIVISIONS;
                cut.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                cut.TargetMs = 1300;
                subdivision = ReviewSession.AddDraft(cut);

                var note = ReviewAnchors.CaptureWord(lines, 0, 0, ReviewFlagPart.Whole);
                note.Kind = MapReviewWire.KIND_OTHER;
                note.Severity = MapReviewWire.SEVERITY_SUGGESTION;
                note.Text = "look here";
                other = ReviewSession.AddDraft(note);
            });
            AddUntilStep("both stand on the word's centre, not its start or its cut", () => new[] { subdivision, other }.All(key =>
                key != 0 && strip().ReviewPinFor(key) is Drawable pin && Math.Abs(xOf(pin) - strip().PositionOf(1450)) < 1));

            grabPin(() => subdivision);
            dragPinTo(() => subdivision, 1900);
            AddWaitStep("let it follow", 2);
            AddAssert("the subdivision flag does not move along the word", () => xOf(strip().ReviewPinFor(subdivision)!), () => Is.EqualTo(strip().PositionOf(1450)).Within(1));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddAssert("it still points at the cut", () =>
            {
                var flag = ReviewSession.VisibleFlags.Single(f => f.Key == subdivision);
                return flag.Part == MapReviewWire.PART_BOUNDARY && flag.BoundaryIndex == 0;
            });
        }

        [Test]
        public void TestDraggingASentFlagWithdrawsItAndKeepsTheMovedCopyUnsent()
        {
            const long sent = 9301;

            AddStep("have a review of my own with a whole-word flag on \"hello\"", () =>
            {
                var list = ReviewTestSetup.ReviewerList();
                list.Reviews.Add(ReviewTestSetup.CreateReview(601, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(sent)));

                server.List = list;
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.FetchState.Value == ReviewFetchState.Loaded && ReviewSession.List?.Reviews.Count == 2);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("its flag stands on the word's start", () => strip().ReviewPinFor(sent) is Drawable pin && Math.Abs(xOf(pin) - strip().PositionOf(1000)) < 1);

            grabPin(() => sent);
            dragPinTo(() => sent, 1450);
            AddUntilStep("it snaps to the subdivision", () => xOf(strip().ReviewPinFor(sent)!), () => Is.EqualTo(strip().PositionOf(1400)).Within(1));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));

            AddUntilStep("the sent flag was withdrawn", () => server.RequestsOf<WithdrawMapReviewFlagRequest>().SingleOrDefault()?.FlagId == sent
                                                             && ReviewSession.VisibleFlags.All(f => f.Id != sent));
            AddAssert("and its copy on the subdivision is unsent, its time kept, now too late", () =>
            {
                var moved = ReviewSession.VisibleFlags.Single(f => f.IsDraft);
                return ReviewSession.UnsentCount == 1 && moved.Part == MapReviewWire.PART_BOUNDARY && moved.BoundaryIndex == 0 && moved.AnchorMs == 1400
                       && moved.TargetMs == 1100 && moved.Kind == MapReviewWire.KIND_LATE && moved.WordText == "hello";
            });
        }

        [Test]
        public void TestADragThatOutlivesPlacingOpensNothing()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);

            AddStep("grab the end of \"hello\"", () =>
            {
                InputManager.MoveMouseTo(at(1900, 0.5f, -2));
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag", () => InputManager.MoveMouseTo(at(2400, 0.5f)));
            AddUntilStep("the drag is placing a flag", () => strip().ReviewDragTime != null);
            AddStep("placing stops mid-drag", () => ReviewSession.StopPlacing());
            AddUntilStep("editable again", () => !state().ReadOnly.Value);
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddWaitStep("let it open anything it would", 2);

            // Not merely closed again by the popover once it sees placing is over: never opened at all.
            AddAssert("no popover was ever opened", () => strip().ReviewPopoverAnchor.Target, () => Is.Null);
            AddAssert("and the word did not move", () => lineAt(0).Line.Units[0].EndTime, () => Is.EqualTo(1900));
        }

        [Test]
        public void TestPinsFollowWhatTheyFlag()
        {
            const long lines_flag = 9101;
            const long end_flag = 9102;
            const long start_flag = 9103;
            const long detached_flag = 9104;

            AddStep("be the owner, with flags on two lines, a shared edge and a word that is gone", () =>
            {
                var lines = TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();
                var list = ReviewTestSetup.OwnerList();

                var gone = ReviewTestSetup.CreateFlag(detached_flag);
                gone.LineIndex = 5;
                gone.LineText = gone.WordText = "nowhere in this map";
                gone.TargetMs = 2500;

                list.Reviews[0].Flags.AddRange(new[]
                {
                    submitted(lines_flag, ReviewAnchors.CaptureLines(lines, 0, 2)),
                    submitted(end_flag, ReviewAnchors.CaptureWord(lines, 1, 0, ReviewFlagPart.End)),
                    submitted(start_flag, ReviewAnchors.CaptureWord(lines, 1, 1, ReviewFlagPart.Start)),
                    gone,
                });

                server.List = list;
                ReviewSession.Refresh();
            });
            AddUntilStep("read as the owner", () => ReviewSession.IsOwner && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddStep("view the first review", () => ReviewSession.Select(501));

            AddUntilStep("the lines flag marks both line starts", () => strip().ReviewPinsFor(lines_flag).Count == 2);
            AddAssert("one on each", () => strip().ReviewPinsFor(lines_flag).Select(xOf),
                () => Is.EqualTo(new[] { strip().PositionOf(1000), strip().PositionOf(3600) }).Within(1));
            AddAssert("the gone word has no pin, but its time has a ghost", () => strip().ReviewPinFor(detached_flag) == null && strip().ReviewGhostCount == 2);

            AddStep("click the second line's mark", () =>
            {
                InputManager.MoveMouseTo(strip().ReviewPinsFor(lines_flag)[1]);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the flag opens", () => strip().ReviewPopoverAnchor.IsOpen && strip().ReviewPopoverAnchor.Target?.Key == lines_flag);
            AddWaitStep("let it follow its mark", 3);
            AddAssert("it stays on the mark that was clicked", () => xOf(strip().ReviewPopoverAnchor), () => Is.EqualTo(strip().PositionOf(3600)).Within(1));

            AddStep("showing the other review", () => ReviewSession.Select(502));
            AddUntilStep("closes it", () => !strip().ReviewPopoverAnchor.IsOpen);
            AddAssert("and swaps the pins", () => strip().ReviewPinFor(9004) != null && strip().ReviewPinFor(9001) == null && strip().ReviewPinFor(lines_flag) == null);

            static APIMapReviewFlag submitted(long id, APIMapReviewFlag anchor)
            {
                anchor.Id = id;
                anchor.BeatmapId = ReviewTestSetup.BEATMAP_ID;
                anchor.Kind = MapReviewWire.KIND_OTHER;
                anchor.Severity = MapReviewWire.SEVERITY_SUGGESTION;
                anchor.Text = "look here";
                anchor.Status = MapReviewWire.STATUS_OPEN;
                anchor.Batch = 1;
                anchor.CreatedAt = DateTimeOffset.UnixEpoch;
                return anchor;
            }
        }

        [Test]
        public void TestTheOwnerOpensAFlagFromItsPinAndStillEdits()
        {
            ReviewFlagPopover popover = null!;
            double clockBefore = 0;

            AddStep("be the owner", () =>
            {
                server.List = ReviewTestSetup.OwnerList();
                ReviewSession.Refresh();
            });
            AddUntilStep("read as the owner", () => ReviewSession.IsOwner && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddStep("view the first review", () => ReviewSession.Select(501));
            AddAssert("nothing is locked", () => !state().ReadOnly.Value);

            AddUntilStep("the flagged word has a pin", () => strip().ReviewPinFor(9001) != null);
            AddAssert("its time a ghost", () => strip().ReviewGhostCount, () => Is.EqualTo(1));
            AddAssert("only that flag is on the strip", () => strip().ReviewPinCount, () => Is.EqualTo(1));

            AddStep("click the pin", () =>
            {
                clockBefore = EditorClock.CurrentTime;
                InputManager.MoveMouseTo(strip().ReviewPinFor(9001)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the flag opens", () => (popover = strip().ReviewPopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                 && popover.Target.Key == 9001);
            AddUntilStep("offering Fixed and Won't fix", () => popover.FixedButton.IsPresent && popover.WontFixButton.IsPresent);
            AddAssert("the press went to the pin alone", () => EditorClock.CurrentTime == clockBefore && state().SelectedLine.Value == null);

            AddStep("close it", () => strip().ReviewPopoverAnchor.Close());
            AddStep("drag the end of the flagged \"hello\" out to 1980", () =>
            {
                InputManager.MoveMouseTo(at(1900, 0.5f, -2));
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("move", () => InputManager.MoveMouseTo(at(1980, 0.5f)));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("the word was edited", () => lineAt(0).Line.Units[0].EndTime, () => Is.EqualTo(1980).Within(msPerPixel() * 2));
            AddAssert("no flag drag was shown", () => strip().ReviewDragTime, () => Is.Null);
            AddAssert("and the change is unsaved", () => Editor.HasUnsavedChanges);
            AddAssert("the whole-word pin stays on the word's start", () => xOf(strip().ReviewPinFor(9001)!), () => Is.EqualTo(strip().PositionOf(1000)).Within(1));

            AddStep("undo", () => InputManager.Keys(PlatformAction.Undo));
            AddUntilStep("the word is back", () => lineAt(0).Line.Units[0].EndTime, () => Is.EqualTo(1900));
            AddUntilStep("and the pin is still on it", () => strip().ReviewPinFor(9001) is Drawable pin && Math.Abs(xOf(pin) - strip().PositionOf(1000)) < 1);

            AddStep("open the flag again", () =>
            {
                InputManager.MoveMouseTo(strip().ReviewPinFor(9001)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("open", () => strip().ReviewPopoverAnchor.IsOpen);
            AddStep("zoom in on the far end of the strip", () =>
            {
                InputManager.MoveMouseTo(strip().ToScreenSpace(new Vector2(strip().DrawWidth * 0.95f, strip().DrawHeight * 0.97f)));
                InputManager.ScrollVerticalBy(10);
            });
            AddUntilStep("the word leaves the window", () => strip().TimeAt(0) > 1900 || strip().TimeAt(strip().DrawWidth) < 1000);
            AddUntilStep("its pin hides", () => strip().ReviewPinFor(9001), () => Is.Null);
            AddAssert("the popover stays open, on the strip", () => strip().ReviewPopoverAnchor.IsOpen
                                                                   && strip().ReviewPopoverAnchor.X >= 0 && strip().ReviewPopoverAnchor.X <= strip().DrawWidth);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestHoveringAFlagShowsWhatItSuggests(bool placing)
        {
            string before = string.Empty;
            int revision = 0;
            double hoveredAt = 0;
            var frames = new List<(double Time, float X, float Real, float Shown)>();
            Action<Drawable> record = null!;

            if (placing)
            {
                AddStep("have an earlier submission of their own", () =>
                {
                    server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9001)));
                    ReviewSession.Refresh();
                });
                AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
                AddAssert("placing starts", () => ReviewSession.StartPlacing());
            }
            else
                viewAsOwner();

            AddUntilStep("its pin is there", () => strip().ReviewPinFor(9001) != null);
            AddStep("note the map", () =>
            {
                before = snapshot();
                revision = EditorLineSnapshot.For(EditorBeatmap).Revision;
            });

            // Another test may have left the pointer there.
            AddStep("away from the flag", () => InputManager.MoveMouseTo(at(3300, 0.5f)));
            AddUntilStep("nothing shown", animated, () => Is.Empty);
            AddStep("hover the flag", () =>
            {
                hoveredAt = strip().Time.Current;
                strip().OnUpdate += record = _ =>
                {
                    if (animated().SingleOrDefault() is { } word)
                        frames.Add((strip().Time.Current - hoveredAt, word.Block.X, strip().WordBlockOf(lineAt(0), 0).Alpha, word.Parent!.Alpha));
                };
                InputManager.MoveMouseTo(strip().ReviewPinFor(9001)!);
            });
            AddUntilStep("played twice", () => frames.Count > 0 && frames[^1].Time > 400 + 2 * LyricTimeline.SuggestionAnimation.LOOP_MS);
            AddStep("stop recording", () => strip().OnUpdate -= record);
            AddAssert("not at once", () => frames[0].Time, () => Is.GreaterThanOrEqualTo(400));
            AddAssert("from where the word is", () => frames.First(f => f.Shown > 0).X, () => Is.EqualTo(strip().WordBlockOf(lineAt(0), 0).X).Within(5));
            AddAssert("to where it should be", () => frames.Max(f => f.X), () => Is.EqualTo(strip().ToLocalSpace(at(1100, 0.5f)).X).Within(1));
            AddAssert("without a jump back while it is all that shows", () => frames.Zip(frames.Skip(1)).Where(f => f.First.Shown == 1 && f.Second.Shown == 1).All(f => f.Second.X >= f.First.X));
            AddAssert("the word itself fades the other way", () => frames.Select(f => f.Real / frames[0].Real + f.Shown), () => Is.All.EqualTo(1).Within(0.01));
            AddAssert("and shows alone in between", () => frames.SkipWhile(f => f.Shown < 1).Any(f => f.Shown == 0));

            AddUntilStep("while it is away", () => strip().WordBlockOf(lineAt(0), 0).Alpha, () => Is.Zero);
            AddStep("leave", () => InputManager.MoveMouseTo(at(3300, 0.5f)));
            AddUntilStep("gone", animated, () => Is.Empty);
            AddAssert("the word is back", () => strip().WordBlockOf(lineAt(0), 0).Alpha, () => Is.GreaterThan(0.5f));

            hoverPin();
            AddUntilStep("shown again", animated, () => Is.Not.Empty);
            AddStep("open the flag", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("open", () => strip().ReviewPopoverAnchor.IsOpen);
            AddAssert("gone", animated, () => Is.Empty);
            AddStep("close it", () => strip().ReviewPopoverAnchor.Close());

            AddAssert("the map is as it was", snapshot, () => Is.EqualTo(before));
            AddAssert("never touched", () => EditorLineSnapshot.For(EditorBeatmap).Revision, () => Is.EqualTo(revision));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestASuggestionGoesOnceItIsDone()
        {
            viewAsOwner();
            hoverPin();
            AddUntilStep("shown", animatedText, () => Is.EqualTo("hello"));
            AddStep("retype the word", () => TypeBeatEditorOperations.SetWordText(EditorBeatmap, lineAt(0), 0, "hullo"));
            AddUntilStep("shown as it is now", animatedText, () => Is.EqualTo("hullo"));
            AddStep("do it", () => TypeBeatEditorOperations.MoveUnit(EditorBeatmap, lineAt(0), 0, 1100));
            AddUntilStep("gone", animated, () => Is.Empty);
            waitForHover();
            AddAssert("for good", animated, () => Is.Empty);
        }

        [TestCase("Remove this word", "")]
        [TestCase("look here", null)]
        public void TestWhatIsGoneAndAFreeComment(string text, string? left)
        {
            viewAsOwner(flag =>
            {
                flag.Kind = MapReviewWire.KIND_OTHER;
                flag.TargetMs = null;
                flag.Text = text;
            });
            hoverPin();
            waitForHover();
            AddUntilStep(left == null ? "nothing is shown" : "the word is covered with nothing", () => (panels().Length, suggestedBlocks().Length), () => Is.EqualTo((left == null ? 0 : 1, 0)));
            AddAssert("nothing moves", animated, () => Is.Empty);
            AddStep("open the flag", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("open", () => strip().ReviewPopoverAnchor.IsOpen);
            AddUntilStep(left == null ? "no preview offered" : "a preview offered", () => strip().ReviewPopoverAnchor.Popover!.PreviewButton.IsPresent, () => Is.EqualTo(left != null));
        }

        [TestCase("\"hello\" should have a pause from 00:01:300 to 00:01:500", 1300, 1500)]
        [TestCase("\"hello\" should be held from 00:01:500 to 00:01:700", 1500, 1700)]
        public void TestAPauseOrHoldOpensInTheWord(string text, double from, double to)
        {
            var widths = new List<float>();
            Action<Drawable> record = null!;

            viewAsOwner(flag => (flag.Kind, flag.TargetMs, flag.Text) = (MapReviewWire.KIND_OTHER, null, text));
            hoverPin();
            AddStep("watch it", () => strip().OnUpdate += record = _ =>
            {
                if (animated().SingleOrDefault() is { } word && word.Parent!.Alpha == 1)
                    widths.Add(word.Spans.Single().Width);
            });
            AddUntilStep("from its start to its end", () => animated().SingleOrDefault()?.Spans.Single() is { } span
                                                            && Math.Abs(span.X - x(from)) < 1 && Math.Abs(span.X + span.Width - x(to)) < 1);
            AddStep("stop watching", () => strip().OnUpdate -= record);
            AddAssert("opening all the way", () => widths, () => Is.Ordered);
            AddAssert("from nothing", () => widths[0], () => Is.LessThan(widths[^1] / 2));

            float x(double time) => strip().ToLocalSpace(at(time, 0.5f)).X;
        }

        [Test]
        public void TestTwoWordsMoveTheirSharedEdgeTogether()
        {
            var edges = new List<(float Left, float Right)>();
            Action<Drawable> record = null!;

            AddStep("have the words touch", () => TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, lineAt(0), 0, 1000, 2000));
            viewAsOwner(flag => (flag.Kind, flag.Part, flag.TargetMs, flag.WordEndMs, flag.AnchorMs, flag.Text) =
                (MapReviewWire.KIND_LATE, MapReviewWire.PART_END, 1700, 2000, 2000, "\"hello\" should end and \"world\" should start at 00:01:700"));
            hoverPin();
            AddStep("watch them", () => strip().OnUpdate += record = _ =>
            {
                if (animated() is { Length: 2 } both)
                    edges.Add((both[0].Block.X + both[0].Block.Width, both[1].Block.X));
            });
            AddUntilStep("all the way", () => edges.Count > 0 && Math.Abs(edges[^1].Right - strip().ToLocalSpace(at(1700, 0.5f)).X) < 1);
            AddStep("stop watching", () => strip().OnUpdate -= record);
            AddAssert("never apart", () => edges, () => Is.All.Matches<(float Left, float Right)>(e => Math.Abs(e.Left - e.Right) < 0.1f));
        }

        [Test]
        public void TestALineMovesWithItsStartAndBackingVocals()
        {
            AddStep("cut the backing word", () => TypeBeatEditorOperations.SetBackingVocalText(EditorBeatmap, lineAt(1), "o|oh"));
            AddAssert("in two pieces", () => lineAt(1).Line.BackingVocals.Count, () => Is.EqualTo(2));
            viewAsOwner(flag =>
            {
                (flag.Scope, flag.Kind, flag.LineIndex, flag.LineCount, flag.LineText, flag.AnchorMs) = (MapReviewWire.SCOPE_LINES, MapReviewWire.KIND_OTHER, 1, 1, "second line", 3600);
                (flag.UnitIndex, flag.Part, flag.WordText, flag.WordStartMs, flag.WordEndMs, flag.TargetMs, flag.Text) = (null, null, null, null, null, null, "Move this line 100 ms later");
            });
            hoverPin();
            AddUntilStep("its words, its start and both pieces are there, one behind a dotted line", () => (animated().Length, lines().Length, backings().Length, backings().Count(b => b.ChildrenOfType<FillFlowContainer>().Any())), () => Is.EqualTo((2, 1, 2, 1)));
            AddUntilStep("all moved", () => lines().Single().X, () => Is.EqualTo(x(3700)).Within(1));
            AddAssert("together", () => (animated()[0].Block.X - x(3700), backings()[0].X - x(4100)), () => Is.EqualTo((0f, 0f)).Using<(float, float)>((a, b) => Math.Abs(a.Item1 - b.Item1) < 1.5f && Math.Abs(a.Item2 - b.Item2) < 1.5f));

            LyricTimeline.SuggestedMark[] lines() => strip().ChildrenOfType<LyricTimeline.SuggestedMark>().Where(m => m.FindClosestParent<LyricTimeline.SuggestedWord>() == null).ToArray();
            LyricTimeline.SuggestedBacking[] backings() => strip().ChildrenOfType<LyricTimeline.SuggestedBacking>().ToArray();
            float x(double time) => strip().ToLocalSpace(at(time, 0.5f)).X;
        }

        [Test]
        public void TestZoomingOutShowsAllOfALongFlag()
        {
            viewAsOwner(flag =>
            {
                (flag.Scope, flag.Kind, flag.LineIndex, flag.LineCount, flag.LineText, flag.AnchorMs) = (MapReviewWire.SCOPE_LINES, MapReviewWire.KIND_OTHER, 0, 2, "hello world", 1000);
                (flag.UnitIndex, flag.Part, flag.WordText, flag.WordStartMs, flag.WordEndMs, flag.TargetMs, flag.Text) = (null, null, null, null, null, null, "Move these lines 100 ms later");
            });
            AddStep("keep it in the middle", () => EditorClock.Seek(1000));
            hoverPin();
            AddUntilStep("zoom in on it", () =>
            {
                InputManager.MoveMouseTo(strip().ReviewPinFor(9001)!);

                if (strip().VisibleRange < 800)
                    return true;

                InputManager.ScrollVerticalBy(1);
                return false;
            });
            AddStep("leave it", () => InputManager.MoveMouseTo(Vector2.Zero));
            AddUntilStep("nothing moves", () => animated().Length, () => Is.Zero);
            hoverPin();
            AddUntilStep("only what is near", () => animated().Length, () => Is.InRange(1, 3));
            AddUntilStep("zoom out again, without a blink", () =>
            {
                if (animated().Length == 0)
                    throw new InvalidOperationException("The preview went away.");

                if (strip().VisibleRange > 5000)
                    return true;

                InputManager.ScrollVerticalBy(-1);
                return false;
            });
            AddAssert("every word", () => animated().Length, () => Is.EqualTo(4));
        }

        [TestCase("o|oh", "o oh", 0)]
        [TestCase("o oh", "o|oh", 1)]
        public void TestABackingWordCutOrJoinedIsDrawnAsItWouldBe(string now, string suggested, int dividers)
        {
            AddStep($"have {now}", () => TypeBeatEditorOperations.SetBackingVocalText(EditorBeatmap, lineAt(1), now));
            viewAsOwner(flag =>
            {
                (flag.Scope, flag.Kind, flag.LineIndex, flag.LineCount, flag.LineText, flag.AnchorMs) = (MapReviewWire.SCOPE_LINES, MapReviewWire.KIND_OTHER, 1, 1, "second line", 3600);
                (flag.UnitIndex, flag.Part, flag.WordText, flag.WordStartMs, flag.WordEndMs, flag.TargetMs, flag.Text) = (null, null, null, null, null, null, $"Backing vocals should read \"{suggested}\"");
            });
            hoverPin();
            AddUntilStep("shown", () => strip().ChildrenOfType<LyricTimeline.SuggestedBacking>(), () => Is.Not.Empty);
            AddUntilStep("both words, with the dotted lines they would have", () =>
            {
                var visible = strip().ChildrenOfType<LyricTimeline.SuggestedBacking>().Where(b => b.Parent!.Alpha == 1 && b.Alpha > 0.5f).ToArray();
                return (visible.Length, visible.Count(b => b.ChildrenOfType<FillFlowContainer>().Any()));
            }, () => Is.EqualTo((2, dividers)));
        }

        [Test]
        public void TestAnotherTextFadesInAndBack()
        {
            viewAsOwner(flag => (flag.Kind, flag.TargetMs, flag.Text) = (MapReviewWire.KIND_OTHER, null, "Should read \"hallo\""));
            hoverPin();
            AddUntilStep("the other text", visibleText, () => Is.EqualTo("hallo"));
            AddUntilStep("its own again", visibleText, () => Is.EqualTo("hello"));

            string visibleText() => string.Concat(animated().SelectMany(w => w.Labels).Where(l => l.Alpha == 1).Select(l => l.Text));
        }

        [Test]
        public void TestPreviewPlaysBeforeAndAfter()
        {
            ReviewFlagPopover popover = null!;
            string before = string.Empty;

            viewAsOwner();
            AddStep("open the flag", () =>
            {
                InputManager.MoveMouseTo(strip().ReviewPinFor(9001)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("a preview is offered", () => (popover = strip().ReviewPopoverAnchor.Popover!)?.PreviewButton.IsPresent == true);
            AddStep("do what it says", () => TypeBeatEditorOperations.MoveUnit(EditorBeatmap, lineAt(0), 0, 1100));
            AddUntilStep("no longer", () => !popover.PreviewButton.IsPresent);
            AddStep("undo", () => Editor.Undo());
            AddUntilStep("offered again", () => popover.PreviewButton.IsPresent);

            AddStep("press it", () =>
            {
                before = snapshot();
                popover.PreviewButton.TriggerClick();
            });
            AddUntilStep("the player opens and the flag closes", () => player().State.Value == Visibility.Visible && popover.State.Value == Visibility.Hidden);
            AddAssert("the word before and after", () => player().ChildrenOfType<VersionPreviewPlayer.WordBlock>().Where(b => b.Changed).Select(b => (b.Word.Text, b.Word.StartTime)),
                () => Is.EquivalentTo(new[] { ("hello", 1000d), ("hello", 1100d) }));
            AddAssert("no version numbers", () => player().ChildrenOfType<RoundedButton>().Select(b => b.Text.ToString()), () => Is.SupersetOf(new[] { "Before", "After" }));
            AddAssert("the map is as it was", snapshot, () => Is.EqualTo(before));
            AddStep("close it", () => player().Hide());
        }

        private VersionPreviewPlayer player() => Editor.ChildrenOfType<VersionPreviewPlayer>().Single();

        private LyricTimeline.ReviewLayer.SuggestionPanel[] panels() => strip().ChildrenOfType<LyricTimeline.ReviewLayer.SuggestionPanel>().ToArray();

        private VersionPreviewPlayer.WordBlock[] suggestedBlocks() => strip().ChildrenOfType<VersionPreviewPlayer.WordBlock>().Where(b => b.Changed).ToArray();

        private LyricTimeline.SuggestedWord[] animated() => strip().ChildrenOfType<LyricTimeline.SuggestedWord>().ToArray();

        private string? animatedText() => animated().SingleOrDefault() is { } word ? string.Concat(word.Labels.Select(l => l.Text)) : null;

        private void hoverPin() => AddStep("hover the flag", () => InputManager.MoveMouseTo(strip().ReviewPinFor(9001)!));

        private void waitForHover()
        {
            double from = 0;
            AddStep("note the time", () => from = strip().Time.Current);
            AddUntilStep("well past the delay", () => strip().Time.Current > from + 800);
        }

        private void viewAsOwner(Action<APIMapReviewFlag>? change = null)
        {
            AddStep("be the owner", () =>
            {
                server.List = ReviewTestSetup.OwnerList();
                change?.Invoke(server.List.Reviews[0].Flags[0]);
                ReviewSession.Refresh();
            });
            AddUntilStep("read as the owner", () => ReviewSession.IsOwner && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddStep("view the first review", () => ReviewSession.Select(501));
            AddUntilStep("the flagged word has a pin", () => strip().ReviewPinFor(9001) != null);
        }

        [Test]
        public void TestANewFlagsPopoverOutlivesItsTimeLeavingTheWindow()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("click the start of \"hello\"", () =>
            {
                InputManager.MoveMouseTo(at(1000, 0.5f, 2));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("which opens it to be flagged", () => (popover = strip().ReviewPopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("start typing a time", () => popover.DetailBox.Text = "00:01:1");

            AddStep("zoom in on the far end of the strip", () =>
            {
                InputManager.MoveMouseTo(strip().ToScreenSpace(new Vector2(strip().DrawWidth * 0.95f, strip().DrawHeight * 0.97f)));
                InputManager.ScrollVerticalBy(10);
            });
            AddUntilStep("the word leaves the window", () => strip().TimeAt(0) > 1000 || strip().TimeAt(strip().DrawWidth) < 1000);
            AddAssert("the same popover is still open", () => strip().ReviewPopoverAnchor.Popover == popover && popover.State.Value == Visibility.Visible);
            AddAssert("with what was typed", () => popover.DetailBox.Text, () => Is.EqualTo("00:01:1"));
            AddAssert("waiting on the strip's edge", () => strip().ReviewPopoverAnchor.X, () => Is.EqualTo(0).Or.EqualTo(strip().DrawWidth));
            closePopover();
        }

        /// <summary>
        /// A click, a double click, a drag, and the modifier versions the strip gives meaning to (Ctrl, Alt and Shift),
        /// on <paramref name="what"/>, closing whatever popover each one opens.
        /// </summary>
        private void everyGesture(string what, Func<Vector2> from, Func<Vector2> to)
        {
            AddStep($"click {what}", () =>
            {
                InputManager.MoveMouseTo(from());
                InputManager.Click(MouseButton.Left);
            });
            closePopover();

            AddStep($"double click {what}", () =>
            {
                InputManager.MoveMouseTo(from());
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });
            closePopover();

            foreach (var modifier in new[] { Key.ControlLeft, Key.AltLeft })
            {
                AddStep($"{modifier} click {what}", () =>
                {
                    InputManager.MoveMouseTo(from());
                    InputManager.PressKey(modifier);
                    InputManager.Click(MouseButton.Left);
                    InputManager.ReleaseKey(modifier);
                });
                closePopover();
            }

            foreach (bool shift in new[] { false, true })
            {
                AddStep($"press {what}{(shift ? " with Shift" : string.Empty)}", () =>
                {
                    InputManager.MoveMouseTo(from());

                    if (shift)
                        InputManager.PressKey(Key.ShiftLeft);

                    InputManager.PressButton(MouseButton.Left);
                });
                AddStep("drag", () => InputManager.MoveMouseTo(to()));
                AddStep("let go", () =>
                {
                    InputManager.ReleaseButton(MouseButton.Left);
                    InputManager.ReleaseKey(Key.ShiftLeft);
                });
                closePopover();
            }
        }

        private void closePopover() => AddStep("close any popover", () => strip().ReviewPopoverAnchor.Close());

        /// <summary>A click on <paramref name="what"/> opens the popover to flag something new that matches <paramref name="expected"/>.</summary>
        private void clickAndExpect(string what, Func<Vector2> where, Func<APIMapReviewFlag, bool> expected)
        {
            AddStep($"click {what}", () =>
            {
                InputManager.MoveMouseTo(where());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("which opens it to be flagged", () => strip().ReviewPopoverAnchor.Popover is ReviewFlagPopover popover && popover.State.Value == Visibility.Visible
                                                               && popover.Target.Anchor is APIMapReviewFlag anchor && expected(anchor) && popover.Target.DraggedTime == null);
            closePopover();
        }

        /// <summary>
        /// A drag from <paramref name="what"/> to <paramref name="time"/> opens the popover to flag something new that
        /// matches <paramref name="expected"/>, with the time it was dragged to.
        /// </summary>
        private void dragAndExpect(string what, Func<Vector2> from, double time, Func<APIMapReviewFlag, bool> expected)
        {
            double dragged = 0;

            AddStep($"grab {what}", () =>
            {
                InputManager.MoveMouseTo(from());
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag", () => InputManager.MoveMouseTo(new Vector2(at(time, 0.5f).X, from().Y)));
            // Snapped to the grid, so near the time rather than on it.
            AddUntilStep("a ghost follows the drag", () => strip().ReviewDragTime is double at && Math.Abs(at - time) < 200);
            AddStep("note the time and let go", () =>
            {
                dragged = strip().ReviewDragTime!.Value;
                InputManager.ReleaseButton(MouseButton.Left);
            });
            AddUntilStep("which opens it to be flagged at that time", () => strip().ReviewPopoverAnchor.Popover is ReviewFlagPopover popover && popover.State.Value == Visibility.Visible
                                                                            && popover.Target.Anchor is APIMapReviewFlag anchor && expected(anchor)
                                                                            && popover.Target.DraggedTime == dragged);
            closePopover();
        }

        /// <summary>
        /// The screen point on the strip at <paramref name="time"/>, <paramref name="y"/> of the way down it, moved
        /// <paramref name="nudge"/> pixels along. Refused when the time is outside the strip's window, so a gesture never
        /// lands somewhere else on the screen by mistake.
        /// </summary>
        private Vector2 at(double time, float y, float nudge = 0)
        {
            float x = strip().PositionOf(time) + nudge;

            if (x < 0 || x > strip().DrawWidth)
                throw new InvalidOperationException($"{time} is outside the strip's window.");

            return strip().ToScreenSpace(new Vector2(x, strip().DrawHeight * y));
        }

        private double msPerPixel() => (strip().TimeAt(strip().DrawWidth) - strip().TimeAt(0)) / strip().DrawWidth;

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private LyricEditState state() => compose().EditState;

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        /// <summary>Whether <paramref name="popover"/> is shown above the word blocks, opening upward over the strip's top.</summary>
        private bool opensAboveTheStrip(ReviewFlagPopover popover)
        {
            var shown = popover.ScreenBounds;
            var area = strip().ScreenSpaceDrawQuad.AABBFloat;
            TestContext.Progress.WriteLine($"POPOVER {shown} STRIP {area} BLOCKS {strip().ReviewWordBlocksTop}");
            return shown.Height > 50 && shown.Top < area.Top && shown.Bottom <= strip().ReviewWordBlocksTop + 1
                   && shown.Left < area.Right && shown.Right > area.Left;
        }

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        /// <summary>
        /// Everything the lines are made of that an edit could touch.
        /// </summary>
        private string snapshot() => string.Join("|", EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>()
                                                                  .Select(h => $"{h.StartTime}-{h.Line.EndTime}:{h.Line.RawText}:{string.Join(",", h.Line.Units.Select(unitSnapshot))}"
                                                                         + $":{string.Join(",", h.Line.BackingVocals.Select(b => $"{b.Text}@{b.StartTime}-{b.EndTime}/{b.Anchor}/{b.Joined}"))}"));

        private static string unitSnapshot(TimedUnit u) =>
            $"{u.Text}@{u.StartTime}-{u.EndTime}/{string.Join(";", u.SyllableBoundaries)}/{string.Join(";", u.Pauses)}"
            + $"/{string.Join(";", u.Objects.Holds.Select(o => $"{o.Char}@{o.StartTime}-{o.EndTime}~{string.Join(";", o.Ticks)}"))}";

        /// <summary>At the height of the drawn hold, so a press lands on its handles.</summary>
        private Vector2 atHold(double time, float nudge = 0)
        {
            float y = strip().ToLocalSpace(strip().HoldRegionAt(0).ScreenSpaceDrawQuad.Centre).Y;
            return strip().ToScreenSpace(new Vector2(strip().PositionOf(time) + nudge, y));
        }

        private Drawable backingBlock() => strip().BackingBlockOf(lineAt(1), 0);

        private Drawable backingAnchor() => strip().BackingAnchorOf(lineAt(1), 0);

        /// <summary>Just inside the backing word's end, on its edge zone.</summary>
        private Vector2 backingBlockEnd()
        {
            var quad = backingBlock().ScreenSpaceDrawQuad;
            return new Vector2(quad.TopRight.X - 2, quad.Centre.Y);
        }

        /// <summary>Where the pin <paramref name="pin"/> is drawn, along the strip.</summary>
        private float xOf(Drawable pin) => strip().ToLocalSpace(pin.ScreenSpaceDrawQuad.Centre).X;

        /// <summary>Holds the pin of the flag with <paramref name="key"/> and drags it across to <paramref name="time"/>, keeping its height.</summary>
        private void dragPinTo(Func<long> key, double time) => AddStep($"drag it to {time}", () =>
        {
            float y = strip().ReviewPinFor(key())!.ScreenSpaceDrawQuad.Centre.Y;
            InputManager.MoveMouseTo(new Vector2(at(time, 0.5f).X, y));
        });

        private void grabPin(Func<long> key) => AddStep("grab its flag", () =>
        {
            InputManager.MoveMouseTo(strip().ReviewPinFor(key())!);
            InputManager.PressButton(MouseButton.Left);
        });
    }
}
