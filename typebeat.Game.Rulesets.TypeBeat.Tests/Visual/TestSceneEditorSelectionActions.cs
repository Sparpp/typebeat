// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// What the lyric editor's buttons and keys do with the selection: they act on the track and on all the lines that are
    /// selected, a button is greyed out while it would do nothing, and an action that is refused says so.
    /// </summary>
    public partial class TestSceneEditorSelectionActions : EditorTestScene
    {
        private int refusals;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        /// <summary>Line 0 "hello world" [1000..3000] with "ooh" and "yeah" behind it, line 1 "red apple pie" [3000..5000].</summary>
        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Selection actions";

            // A grid of quarter seconds.
            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 1000 });

            addLine(beatmap, 0, 1000, 3000, new[] { ("hello", 1000.0, 1900.0), ("world", 2000.0, 2900.0) }, new BackingVocal("ooh", 1033, 1777), new BackingVocal("yeah", 2033, 2777));
            addLine(beatmap, 1, 3000, 5000, new[] { ("red", 3000.0, 3040.0), ("apple", 3400.0, 4000.0), ("pie", 4000.0, 4600.0) });

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, double start, double end, (string Text, double Start, double End)[] words, params BackingVocal[] backing)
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
                    SingEndTime = words[^1].End,
                    Units = words.Select(w => new TimedUnit { Text = w.Text, StartTime = w.Start, EndTime = w.End, Source = TimingSource.Explicit, Confidence = 1 }).ToArray(),
                    BackingVocals = backing,
                },
            });
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true
                                                 && Editor.ChildrenOfType<ActiveLineDetailPanel>().SingleOrDefault()?.IsLoaded == true);
            AddStep("count refusals", () =>
            {
                refusals = 0;
                state().ActionRefused += () => refusals++;
                EditorClock.Stop();
            });
        }

        [Test]
        public void TestTStampsTheSelectedBackingWord()
        {
            playheadTo(1500);
            selectBackingWord(0);

            AddStep("press T", () => InputManager.Key(Key.T));
            AddAssert("ooh starts at the playhead", () => backing()[0], () => Is.EqualTo((1500d, 1777d)));
            AddAssert("yeah is next", () => state().BackingTrackSelected && state().SelectedBackingIndices.SequenceEqual(new[] { 1 }));

            playheadTo(2250);
            AddStep("press T", () => InputManager.Key(Key.T));
            AddAssert("yeah starts at the playhead", () => backing()[1], () => Is.EqualTo((2250d, 2777d)));
            AddAssert("nothing is selected after the last one", () => state().BackingTrackSelected && state().SelectedBackingIndices.Count == 0);
            AddAssert("the typed words did not move", () => timesOf(0), () => Is.EqualTo(new[] { 1000d, 1900, 2000, 2900 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestTAfterTheLastWordIsRefused(bool backingTrack)
        {
            (double, double)[] sungBacking = null!;
            double[] typed = null!;

            selectLine(0);
            AddStep("select the last word", () =>
            {
                if (backingTrack)
                    state().SelectBackingWord(1);
                else
                    state().SelectUnit(1);
            });
            playheadTo(2250);
            AddStep("press T", () => InputManager.Key(Key.T));
            AddAssert("it starts at the playhead", () => backingTrack ? backing()[1].Item1 : timesOf(0)[2], () => Is.EqualTo(2250));
            AddStep("note the times", () => (sungBacking, typed) = (backing(), timesOf(0)));

            playheadTo(2990);
            AddStep("press T just before the next line", () => InputManager.Key(Key.T));
            AddAssert("refused", () => refusals, () => Is.EqualTo(1));
            AddAssert("nothing moved", () => backing().SequenceEqual(sungBacking) && timesOf(0).SequenceEqual(typed));

            playheadTo(1250);
            AddStep("go back and press T", () => InputManager.Key(Key.T));
            AddAssert("the line starts over at its first word", () => backingTrack ? backing()[0].Item1 : timesOf(0)[0], () => Is.EqualTo(1250));
        }

        [Test]
        public void TestTOnABackingTrackWithNoWordsIsRefused()
        {
            selectLine(1);
            playheadTo(3500);
            AddStep("pick the backing track, press T", () =>
            {
                state().SelectBackingTrack();
                InputManager.Key(Key.T);
            });
            AddAssert("refused, and the typed words did not move", () => refusals == 1 && timesOf(1).SequenceEqual(new[] { 3000d, 3040, 3400, 4000, 4000, 4600 }));
        }

        [Test]
        public void TestQuantizeSnapsSelectedBackingWords()
        {
            selectBackingWord(0);

            AddUntilStep("Quantize is lit", () => button("Quantize (Q)").Enabled.Value);
            AddStep("press Q", () => InputManager.Key(Key.Q));
            AddAssert("ooh is on the grid, yeah is not touched", backing, () => Is.EqualTo(new[] { (1000d, 1750d), (2033d, 2777d) }));
            AddAssert("ooh stays selected", () => state().BackingTrackSelected && state().SelectedBackingIndices.SequenceEqual(new[] { 0 }));

            AddStep("drop the word", () => state().SelectBackingTrack());
            AddUntilStep("Quantize is greyed", () => !button("Quantize (Q)").Enabled.Value);
        }

        [Test]
        public void TestDeleteLineButtonDeletesEverySelectedLine()
        {
            AddStep("select both lines", () =>
            {
                state().SelectLine(lineAt(0));
                state().ToggleLine(lineAt(1));
            });
            AddUntilStep("press delete line", () =>
            {
                button("delete line").TriggerClick();
                return EditorBeatmap.HitObjects.Count == 0;
            });
            AddUntilStep("nothing left for the button", () => !button("delete line").Enabled.Value);

            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("both are back", () => EditorBeatmap.HitObjects.Count, () => Is.EqualTo(2));
        }

        [Test]
        public void TestUndoneLineDeleteKeepsTheSelectedLine()
        {
            selectLine(0);
            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddUntilStep("the first line is gone", () => EditorBeatmap.HitObjects.Count == 1);

            selectLine(0);
            AddAssert("the other one is selected", () => state().SelectedLine.Value?.Line.RawText == "red apple pie");

            pressCtrlZ();
            AddUntilStep("the first is back", () => EditorBeatmap.HitObjects.Count == 2);
            AddWaitStep("settle", 2);
            AddAssert("the other one is still selected", () => state().SelectedLine.Value?.Line.RawText, () => Is.EqualTo("red apple pie"));

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddUntilStep("the selected line went", () => EditorBeatmap.HitObjects.Count == 1 && lineAt(0).Line.RawText == "hello world");
        }

        [Test]
        public void TestUndoneLinePasteSelectsNoOtherLine()
        {
            selectLine(1);
            AddStep("copy it, then select nothing", () =>
            {
                Editor.Copy();
                state().SelectedLine.Value = null;
            });
            playheadTo(2500);
            AddStep("paste between the lines", () => Editor.Paste());
            AddUntilStep("a line went in and is selected", () => EditorBeatmap.HitObjects.Count == 3 && state().SelectedLine.Value == lineAt(1));

            pressCtrlZ();
            AddUntilStep("it is gone", () => EditorBeatmap.HitObjects.Count == 2);
            AddWaitStep("settle", 2);
            AddAssert("nothing is selected", () => state().SelectedLine.Value, () => Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestCloningTheSelectedLinePutsACopyAtThePlayhead(bool marked)
        {
            AddStep("select line 1", () =>
            {
                if (marked)
                    state().ToggleLine(lineAt(1));
                else
                    state().SelectLine(lineAt(1));
            });
            AddUntilStep("it is active", () => state().ActiveLine.Value == lineAt(1));

            playheadTo(1000);
            AddStep("clone", () => Editor.Clone());
            AddAssert("another line starts there already", () => EditorBeatmap.HitObjects.Count == 2 && lineAt(1).Line.RawText == "red apple pie");

            playheadTo(2500);
            AddStep("clone", () => Editor.Clone());
            AddUntilStep("a copy went in there", () => EditorBeatmap.HitObjects.Count == 3 && lineAt(1).StartTime == 2500 && lineAt(1).Line.RawText == "red apple pie");
            AddAssert("the line itself is as it was", () => lineAt(2).StartTime == 3000 && lineAt(2).Line.RawText == "red apple pie" && timesOf(2).Last() == 4600);
            AddUntilStep("the copy is selected", () => state().SelectedLine.Value == lineAt(1) && state().MultiSelectedLines.Count == 0);

            pressCtrlZ();
            AddUntilStep("one undo takes it out", () => EditorBeatmap.HitObjects.Count == 2);
        }

        [Test]
        public void TestCloningAPickedLinePutsCopiesBehindIt()
        {
            AddStep("pick line 1 in the list", () =>
            {
                // Beside its text: a click in that is for typing.
                var row = Editor.ChildrenOfType<LineListPanel.LineRow>().Single(r => r.HitObject == lineAt(1));
                InputManager.MoveMouseTo(row.ToScreenSpace(new Vector2(12, 14)));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is active, the playhead at its start", () => state().ActiveLine.Value == lineAt(1) && !EditorClock.IsSeeking && EditorClock.CurrentTime == 3000);

            // Its words end at 4600, and a beat is a second.
            pressCtrlD();
            AddUntilStep("a copy is behind it", () => EditorBeatmap.HitObjects.Count == 3 && state().SelectedLine.Value == lineAt(2));
            AddAssert("on the beat, its words as they were", () => timesOf(2), () => Is.EqualTo(new[] { 5000d, 5040, 5400, 6000, 6000, 6600 }));
            AddAssert("the line itself is as it was", () => timesOf(1), () => Is.EqualTo(new[] { 3000d, 3040, 3400, 4000, 4000, 4600 }));

            pressCtrlD();
            AddUntilStep("the next is behind the copy", () => EditorBeatmap.HitObjects.Count == 4 && state().SelectedLine.Value == lineAt(3) && lineAt(3).StartTime == 7000);
            AddUntilStep("the playhead is there", () => !EditorClock.IsSeeking && EditorClock.CurrentTime == 7000);

            pressCtrlZ();
            AddUntilStep("one undo takes out one copy", () => EditorBeatmap.HitObjects.Count == 3);
        }

        [Test]
        public void TestCloningALineWithTheNextRightBehindItChangesNothing()
        {
            selectLine(0);
            playheadTo(1000);
            pressCtrlD();
            AddWaitStep("settle", 2);
            AddAssert("no line was added", () => EditorBeatmap.HitObjects.Count == 2 && timesOf(1).First() == 3000);
        }

        /// <summary>An undo replaces every line, the one worked on included: T goes on with the selected word, not with the line's first.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestUndoKeepsTheSelectedWord(bool lineSelected)
        {
            if (lineSelected)
                selectLine(1);

            playheadTo(3500);
            AddUntilStep("line 1 is shown", () => state().ActiveLine.Value == lineAt(1));
            AddStep("select apple", () => state().SelectUnit(1));
            AddStep("press T", () => InputManager.Key(Key.T));
            AddAssert("apple starts at the playhead, pie is next", () => (timesOf(1)[2], state().SelectedUnitIndex.Value), () => Is.EqualTo((3500d, 2)));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("undone", () => timesOf(1)[2] == 3400 && state().ActiveLine.Value == lineAt(1));
            AddAssert("pie is still selected", () => state().SelectedUnitIndex.Value == 2 && state().SelectedUnitIndices.SequenceEqual(new[] { 2 }));

            playheadTo(4100);
            AddStep("press T", () => InputManager.Key(Key.T));
            AddAssert("pie starts at the playhead", () => timesOf(1)[4], () => Is.EqualTo(4100));
            AddAssert("red did not move", () => timesOf(1)[0], () => Is.EqualTo(3000));
        }

        [Test]
        public void TestUndoKeepsTheSelectedBackingWord()
        {
            selectLine(0);
            selectBackingWord(1);
            AddStep("move yeah", () => TypeBeatEditorOperations.MoveBackingVocal(EditorBeatmap, lineAt(0), 1, 2100));
            AddAssert("moved", () => backing()[1].Item1, () => Is.EqualTo(2100));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("undone", () => backing()[1].Item1 == 2033 && state().ActiveLine.Value == lineAt(0));
            AddAssert("yeah is still selected", () => state().BackingTrackSelected && state().SelectedBackingIndices.SequenceEqual(new[] { 1 }) && state().SelectedBackingIndex.Value == 1);
        }

        /// <summary>A word the undo took away again leaves the selection with it.</summary>
        [Test]
        public void TestUndoOfAnAddedWordDropsItFromTheSelection()
        {
            selectLine(0);
            AddStep("select world", () => state().SelectUnit(1));
            AddStep("type a third word and add it to the selection", () =>
            {
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(0), "hello world too");
                state().ToggleUnit(2);
            });
            AddAssert("two words selected", () => state().SelectedUnitIndices.SetEquals(new[] { 1, 2 }) && state().SelectedUnitIndex.Value == 2);

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("undone", () => lineAt(0).Line.RawText == "hello world" && state().ActiveLine.Value == lineAt(0));
            AddAssert("world is left", () => state().SelectedUnitIndices.SequenceEqual(new[] { 1 }) && state().SelectedUnitIndex.Value == 1);
        }

        [Test]
        public void TestDeletingEveryWordOfALineDeletesTheLine()
        {
            selectLine(1);
            AddStep("select all words, press Delete", () =>
            {
                state().SelectAllUnits(3);
                InputManager.Key(Key.Delete);
            });
            AddUntilStep("the line is gone", () => EditorBeatmap.HitObjects.Count, () => Is.EqualTo(1));

            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("it is back", () => EditorBeatmap.HitObjects.Count == 2 && lineAt(1).Line.RawText == "red apple pie");
        }

        /// <summary>A line of "-" alone gives nothing to type, and the map's reader drops it: it goes with its last word, not with the next undo.</summary>
        [Test]
        public void TestDeletingAllButADashDeletesTheLine()
        {
            AddStep("line 1 is \"red - pie\"", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(1), "red - pie"));
            selectLine(1);
            AddStep("select red and pie", () =>
            {
                state().SelectUnit(0);
                state().ToggleUnit(2);
            });
            AddUntilStep("\"remove word\" is greyed out, as for a whole line", () => !button("remove word").Enabled.Value);

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddUntilStep("the line is gone", () => EditorBeatmap.HitObjects.Count, () => Is.EqualTo(1));

            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("it is back", () => EditorBeatmap.HitObjects.Count == 2 && lineAt(1).Line.RawText == "red - pie");

            selectLine(1);
            AddStep("select red", () => state().SelectUnit(0));
            AddUntilStep("one word can go", () => button("remove word").Enabled.Value);
            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddAssert("only red went", () => lineAt(1).Line.RawText, () => Is.EqualTo("- pie"));
        }

        [Test]
        public void TestEscapeDropsTheSelectionBeforeItLeavesTheEditor()
        {
            playheadTo(3500);
            AddUntilStep("line 1 is shown, not selected", () => state().ActiveLine.Value == lineAt(1) && state().SelectedLine.Value == null);

            AddStep("select apple", () => state().SelectUnit(1));
            AddStep("press Escape", () => InputManager.Key(Key.Escape));
            AddAssert("apple is dropped", () => state().SelectedUnitIndices.Count == 0 && state().SelectedUnitIndex.Value < 0);

            playheadTo(1500);
            AddUntilStep("line 0 is shown", () => state().ActiveLine.Value == lineAt(0));
            AddStep("select ooh", () => state().SelectBackingWord(0));
            AddStep("press Escape", () => InputManager.Key(Key.Escape));
            AddAssert("ooh is dropped, on the same track", () => state().BackingTrackSelected && state().SelectedBackingIndices.Count == 0 && state().SelectedBackingIndex.Value < 0);

            AddStep("select both lines", () =>
            {
                state().SelectLine(lineAt(0));
                state().ToggleLine(lineAt(1));
            });
            AddStep("press Escape", () => InputManager.Key(Key.Escape));
            AddAssert("the lines are dropped", () => state().SelectedLine.Value == null && state().MultiSelectedLines.Count == 0);
            AddAssert("still in the editor", () => Editor.IsCurrentScreen());

            AddStep("press Escape with nothing selected", () => InputManager.Key(Key.Escape));
            AddUntilStep("the editor is left", () => !Editor.IsCurrentScreen());
        }

        /// <summary>The screen is disposed on another thread, where disarming the Time button must not start a transform.</summary>
        [Test]
        public void TestLeavingDuringATapPassEmptiesTheTimeButton()
        {
            EditorRulesetAction button = null!;

            AddStep("start a tap pass", () =>
            {
                button = Editor.RulesetAction;
                Editor.ChildrenOfType<LyricComposeScreen>().Single().ToggleTapTiming();
            });
            AddUntilStep("armed", () => button.Armed.Value);
            AddStep("leave the editor", () => Editor.Exit());
            AddUntilStep("the screen was disposed of whole", () => !button.Armed.Value && button.Activated == null);
        }

        /// <summary>Finish writes the lines the pass started from, so an edit made beside it would go with it.</summary>
        [Test]
        public void TestEditsBesideATapPassAreRefused()
        {
            selectLine(1);
            AddStep("start a tap pass, the song stopped", () =>
            {
                compose().ToggleTapTiming();
                EditorClock.Stop();
            });
            AddUntilStep("recording", () => compose().TapTiming.Active && compose().TapTiming.HasFocus);

            AddStep("click the line's text box", clickLineBox);
            AddWaitStep("wait for the focus to settle", 3);
            AddAssert("it cannot be typed in", () => !lineBox().HasFocus);
            AddAssert("the pass still has the keys", () => compose().TapTiming.HasFocus);

            AddStep("replace \"pie\" everywhere", () =>
            {
                var search = Editor.ChildrenOfType<LineListPanel>().Single().Search;
                search.Open.Value = true;
                search.Query.Value = "pie";
                search.Replacement.Value = "tart";
            });
            AddWaitStep("let it search", 3);
            AddStep("press replace all", () => Editor.ChildrenOfType<LineListPanel>().Single().Search.ReplaceAll!());
            AddAssert("refused", () => (refusals, lineAt(1).Line.RawText), () => Is.EqualTo((1, "red apple pie")));

            showOnStrip(3700);
            dragBy("apple", () => strip().WordBlockOf(lineAt(1), 1), new Vector2(30, 0));
            AddAssert("refused", () => refusals, () => Is.EqualTo(2));
            AddAssert("nothing moved", () => timesOf(1), () => Is.EqualTo(new[] { 3000d, 3040, 3400, 4000, 4000, 4600 }));

            AddStep("cancel the pass", () => compose().TapTiming.Cancel());
            showOnStrip(3700);
            dragBy("apple", () => strip().WordBlockOf(lineAt(1), 1), new Vector2(-30, 0));
            AddAssert("it moves now", () => timesOf(1)[2], () => Is.LessThan(3400));

            AddStep("show the line list", () => compose().LineListSidebar.Expanded.Value = true);
            AddUntilStep("shown", () => compose().LineListSidebar.CoveredWidth > 200);
            AddStep("click the line's text box", clickLineBox);
            AddUntilStep("it takes text again", () => lineBox().HasFocus);

            void clickLineBox()
            {
                InputManager.MoveMouseTo(lineBox());
                InputManager.Click(MouseButton.Left);
            }
        }

        [Test]
        public void TestLineButtonsAreGreyedWhileTheyWouldDoNothing()
        {
            playheadTo(4000);
            selectLine(1);

            AddUntilStep("on the last line with no word selected only adding and deleting apply", lit, () => Is.EqualTo(new[] { "add line", "delete line" }));

            AddStep("select apple", () => state().SelectUnit(1));
            AddUntilStep("it can be split and quantized", lit, () => Is.EqualTo(new[] { "add line", "split line (S)", "Quantize (Q)", "delete line" }));

            selectLine(0);
            AddUntilStep("line 0 can be merged", lit, () => Is.EqualTo(new[] { "add line", "merge next (M)", "delete line" }));

            playheadTo(3000);
            AddUntilStep("no line can be added where one starts", lit, () => Is.EqualTo(new[] { "merge next (M)", "delete line" }));
        }

        [Test]
        public void TestAPauseWithNoRoomIsRefused()
        {
            selectLine(1);
            AddStep("select red, too short for one, and press P", () =>
            {
                state().SelectUnit(0);
                InputManager.Key(Key.P);
            });
            AddAssert("refused", () => refusals == 1 && lineAt(1).Line.Units[0].Pauses.Count == 0);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestDraggingAWordOfAnotherLineSelectsIt(bool backingTrack)
        {
            selectLine(1);
            showOnStrip(2000);
            dragBy("the second word of line 0", () => backingTrack ? strip().BackingBlockOf(lineAt(0), 1) : strip().WordBlockOf(lineAt(0), 1), new Vector2(-15, 0));

            AddAssert("it moved", () => backingTrack ? backing()[1].Item1 < 2033 : timesOf(0)[2] < 2000);
            AddUntilStep("line 0 is active", () => state().ActiveLine.Value == lineAt(0));
            AddAssert("the word is selected", () => state().BackingTrackSelected == backingTrack
                                                    && (backingTrack ? state().SelectedBackingIndices : state().SelectedUnitIndices).SetEquals(new[] { 1 }));

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddAssert("only the word went", () => (EditorBeatmap.HitObjects.Count, lineAt(0).Line.Units.Count, backing().Length), () => Is.EqualTo(backingTrack ? (2, 2, 1) : (2, 1, 2)));
        }

        [Test]
        public void TestDraggingAWordOfAnotherLineToTheBackingTrackSelectsItThere()
        {
            selectLine(1);
            showOnStrip(2000);
            dragBy("hello up into the lane", () => strip().WordBlockOf(lineAt(0), 0),
                () => new Vector2(0, strip().ScreenSpaceDrawQuad.TopLeft.Y + strip().ScreenSpaceDrawQuad.Height * LyricTimeline.BACKING_LANE_HEIGHT * 0.5f
                                     - strip().WordBlockOf(lineAt(0), 0).ScreenSpaceDrawQuad.Centre.Y));

            AddUntilStep("line 0 is active", () => state().ActiveLine.Value == lineAt(0));
            AddAssert("hello is the first backing word", () => lineAt(0).Line.BackingVocals.Select(w => w.Text), () => Is.EqualTo(new[] { "hello", "ooh", "yeah" }));
            AddAssert("and the selected one", () => state().BackingTrackSelected && state().SelectedBackingIndices.SetEquals(new[] { 0 }) && state().SelectedUnitIndices.Count == 0);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestClickingAWordDropsTheSelectedLines(bool backingTrack)
        {
            selectBothLines();
            showOnStrip(2000);
            AddStep("click the first word of line 0", () =>
            {
                InputManager.MoveMouseTo(backingTrack ? strip().BackingBlockOf(lineAt(0), 0) : strip().WordBlockOf(lineAt(0), 0));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is selected", () => state().ActiveLine.Value == lineAt(0)
                                                 && (backingTrack ? state().SelectedBackingIndices : state().SelectedUnitIndices).SetEquals(new[] { 0 }));

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddAssert("only the word went", () => (EditorBeatmap.HitObjects.Count, lineAt(0).Line.Units.Count, backing().Length), () => Is.EqualTo(backingTrack ? (2, 2, 1) : (2, 1, 2)));
        }

        [Test]
        public void TestClickingALineOnTheStripDropsTheSelectedLines()
        {
            selectBothLines();
            showOnStrip(4000);
            AddStep("click line 1 past its last word", () =>
            {
                InputManager.MoveMouseTo(strip().ToScreenSpace(new Vector2(strip().PositionOf(4800), strip().DrawHeight * 0.5f)));
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("it is the only line selected", () => state().SelectedLine.Value == lineAt(1) && state().MultiSelectedLines.Count == 0);
        }

        [Test]
        public void TestPickingTheBackingTrackInASelectedLineKeepsTheSelectedLines()
        {
            selectBothLines();
            showOnStrip(4000);
            AddStep("click line 1 in the backing lane", clickBackingLane);
            AddAssert("the backing track is picked and both lines are selected", () => state().BackingTrackSelected && state().MultiSelectedLines.Count == 2);
            AddStep("click there again", clickBackingLane);
            AddAssert("it is the only line selected", () => state().BackingTrackSelected && state().SelectedLine.Value == lineAt(1) && state().MultiSelectedLines.Count == 0);

            void clickBackingLane()
            {
                InputManager.MoveMouseTo(strip().ToScreenSpace(new Vector2(strip().PositionOf(4800), strip().DrawHeight * LyricTimeline.BACKING_LANE_HEIGHT / 2)));
                InputManager.Click(MouseButton.Left);
            }
        }

        [Test]
        public void TestSelectingAllWordsDropsTheSelectedLines()
        {
            selectBothLines();
            AddStep("press Ctrl+A", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.A);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddAssert("line 1's words are selected, not the lines", () => state().SelectedUnitIndices.SetEquals(new[] { 0, 1, 2 }) && state().MultiSelectedLines.Count == 0);
        }

        [TestCase(false, Key.ControlLeft)]
        [TestCase(false, Key.WinLeft)]
        [TestCase(true, Key.ControlLeft)]
        [TestCase(true, Key.WinLeft)]
        public void TestCtrlOrCommandClickAddsAWord(bool backingTrack, Key modifier)
        {
            selectLine(0);
            showOnStrip(2000);
            AddStep("click both words, the second with the key held", () =>
            {
                InputManager.MoveMouseTo(backingTrack ? strip().BackingBlockOf(lineAt(0), 0) : strip().WordBlockOf(lineAt(0), 0));
                InputManager.Click(MouseButton.Left);
                InputManager.PressKey(modifier);
                InputManager.MoveMouseTo(backingTrack ? strip().BackingBlockOf(lineAt(0), 1) : strip().WordBlockOf(lineAt(0), 1));
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(modifier);
            });
            AddAssert("both are selected", () => (backingTrack ? state().SelectedBackingIndices : state().SelectedUnitIndices).SetEquals(new[] { 0, 1 }));
        }

        /// <summary>
        /// Undo and redo pan the strip to what they changed for everything a line holds, not only its typed words' text and
        /// times (<see cref="TestSceneTypeBeatEditorUndo"/> has those).
        /// </summary>
        [TestCase("backing word")]
        [TestCase("letter split")]
        [TestCase("pause")]
        [TestCase("hold")]
        public void TestUndoAndRedoShowTheEdit(string kind)
        {
            string before = string.Empty, after = string.Empty;

            AddStep("divide hello", () => TypeBeatEditorOperations.AddSyllableBoundary(EditorBeatmap, lineAt(0), 0, 1450));
            AddStep($"change a {kind} of line 0", () =>
            {
                before = contents();

                switch (kind)
                {
                    case "backing word":
                        TypeBeatEditorOperations.StampBackingVocalStart(EditorBeatmap, lineAt(0), 0, 1300);
                        break;

                    case "letter split":
                        TypeBeatEditorOperations.SetSyllableSplit(EditorBeatmap, lineAt(0), 0, 0, 4);
                        break;

                    case "pause":
                        TypeBeatEditorOperations.InsertWordPause(EditorBeatmap, lineAt(0), 1, 2400);
                        break;

                    case "hold":
                        TypeBeatEditorOperations.AddHold(EditorBeatmap, lineAt(0), 1, 1, 2000);
                        break;
                }

                after = contents();
            });
            AddAssert("it changed", () => after, () => Is.Not.EqualTo(before));

            lookAway();
            press("Ctrl+Z", Key.ControlLeft);
            AddUntilStep("undone", contents, () => Is.EqualTo(before));
            AddUntilStep("the strip shows it", () => Math.Abs(viewCentre() - 1500) < 1000);

            lookAway();
            press("Ctrl+Shift+Z", Key.ControlLeft, Key.ShiftLeft);
            AddUntilStep("redone", contents, () => Is.EqualTo(after));
            AddUntilStep("the strip shows it", () => Math.Abs(viewCentre() - 1500) < 1000);

            double viewCentre() => strip().TimeAt(strip().DrawWidth / 2);

            void lookAway()
            {
                AddStep("look at 9000", () => state().RequestViewSnap(9000));
                AddUntilStep("line 0 is out of view", () => Math.Abs(viewCentre() - 9000) < 100 && strip().PositionOf(3000) < 0);
            }

            void press(string name, params Key[] modifiers) => AddStep($"press {name}", () =>
            {
                foreach (var key in modifiers)
                    InputManager.PressKey(key);

                InputManager.Key(Key.Z);

                foreach (var key in modifiers)
                    InputManager.ReleaseKey(key);
            });

            string contents() => string.Join('/', lineAt(0).Line.BackingVocals)
                                 + string.Join('/', lineAt(0).Line.Units.Select(u => $"{string.Join(',', u.SyllableSplits)} {string.Join(',', u.Pauses)} {string.Join(',', u.Objects.Holds.Select(h => (h.Char, h.StartTime, h.EndTime)))}"));
        }

        /// <summary>A click is handled before it takes the focus from the box, so the box commits after the button has acted.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestMergingLinesWithTheCaretInOneKeepsBoth(bool typed)
        {
            selectLine(0);
            clickLineBox(0);

            // Two spaces, which the line does not keep: the box and the line then differ even once committed.
            if (typed)
                AddStep("correct a word", () => lineBox(0).Text = "hello  worlds (ooh yeah)");

            clickButton("merge next (M)");
            AddUntilStep("one line", () => EditorBeatmap.HitObjects.Count == 1);
            AddUntilStep("out of the box", () => !lineBox(0).HasFocus);
            AddWaitStep("settle", 2);
            AddAssert("with the words of both", () => lineAt(0).Line.RawText, () => Is.EqualTo(typed ? "hello worlds red apple pie" : "hello world red apple pie"));
            AddAssert("at their times", () => timesOf(0)[4..], () => Is.EqualTo(new[] { 3000d, 3040, 3400, 4000, 4000, 4600 }));
        }

        [Test]
        public void TestAddingAWordWithTheCaretInTheLineAddsIt()
        {
            selectLine(1);
            clickLineBox(1);
            clickButton("add word");
            AddUntilStep("out of the box", () => !lineBox(1).HasFocus);
            AddWaitStep("settle", 2);
            AddAssert("a word more", () => lineAt(1).Line.Units.Count, () => Is.EqualTo(4));
        }

        [Test]
        public void TestShowingTheOtherScriptWithTheCaretInALineKeepsBoth()
        {
            string original = string.Empty;

            AddStep("give line 1 an original", () =>
            {
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(1), "hitori de");
                TypeBeatEditorOperations.SetLineOriginal(EditorBeatmap, lineAt(1), "ひとりで");
                original = lineAt(1).Line.Original!;
            });
            AddUntilStep("the other script can be shown", () => scriptButton().Enabled.Value && scriptButton().IsPresent);
            clickLineBox(1);
            AddStep("show it", () =>
            {
                InputManager.MoveMouseTo(scriptButton());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("shown", () => state().ShowOriginalLyrics.Value && !lineBox(1).HasFocus);
            AddWaitStep("settle", 2);
            AddAssert("the original is as it was", () => lineAt(1).Line.Original, () => Is.EqualTo(original));
            AddAssert("so are the words", () => lineAt(1).Line.RawText, () => Is.EqualTo("hitori de"));

            RoundedButton scriptButton() => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<RoundedButton>().Single(b => b.Text.ToString().StartsWith("Lyrics:", StringComparison.Ordinal));
        }

        private OsuTextBox lineBox(int index) => Editor.ChildrenOfType<LineListPanel.LineRow>().Single(r => r.HitObject == lineAt(index)).TextBox;

        private void clickLineBox(int index)
        {
            AddStep($"click into line {index}'s text", () =>
            {
                InputManager.MoveMouseTo(lineBox(index));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the caret is in it", () => lineBox(index).HasFocus);
        }

        private void clickButton(string text)
        {
            AddUntilStep($"{text} is lit", () => button(text).Enabled.Value);
            AddStep($"click {text}", () =>
            {
                InputManager.MoveMouseTo(button(text));
                InputManager.Click(MouseButton.Left);
            });
        }

        /// <summary>R pauses at the end of its line, unless the replay was left before: line 0's would pause at 3200.</summary>
        [TestCase("paused and played on from line 1")]
        [TestCase("sought to line 1 while it played")]
        [TestCase("sought to the start of line 1 while it played")]
        [TestCase("timed line 1 by tapping")]
        public void TestAReplayLeftBeforeItsEndPausesNothingLater(string how)
        {
            selectLine(0);
            AddStep("press R", () => InputManager.Key(Key.R));
            AddUntilStep("line 0 plays", () => EditorClock.IsRunning);

            if (!how.StartsWith("sought", StringComparison.Ordinal))
            {
                AddStep("pause", () => EditorClock.Stop());
                AddUntilStep("paused", () => !EditorClock.IsRunning);
            }

            AddStep(how, () =>
            {
                state().SelectLine(lineAt(1));

                if (how == "timed line 1 by tapping")
                    Editor.ChildrenOfType<LyricComposeScreen>().Single().ToggleTapTiming();
                else
                    // A real track lands on the sample before the time asked for.
                    EditorClock.Seek(how == "sought to the start of line 1 while it played" ? 2999.98 : 3050);

                EditorClock.Start();
            });
            AddUntilStep("it plays on", () => EditorClock.CurrentTime, () => Is.GreaterThan(3600));
            AddAssert("without a pause", () => EditorClock.IsRunning && state().ReplayStopTime == null);

            if (how == "timed line 1 by tapping")
                AddStep("end the pass", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().ToggleTapTiming());
        }

        /// <summary>The second time is where the replay itself begins, on the sample before it as with a real track.</summary>
        [TestCase(2000)]
        [TestCase(399.98)]
        public void TestAReplaySoughtWithinItsLineStillPauses(double time)
        {
            selectLine(0);
            AddStep("press R", () => InputManager.Key(Key.R));
            AddUntilStep("line 0 plays", () => EditorClock.IsRunning && EditorClock.CurrentTime > 1000);
            AddStep($"go to {time}", () => EditorClock.Seek(time));
            AddUntilStep("paused after the line", () => !EditorClock.IsRunning && EditorClock.CurrentTime >= 3200 && EditorClock.CurrentTime < 4000);
        }

        /// <summary>Line 0's replay pauses in line 1, 200 ms after line 0 ends.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestReplayingALineKeepsItAndItsWord(bool selected)
        {
            if (selected)
                selectLine(0);
            else
            {
                playheadTo(1500);
                AddUntilStep("line 0 is shown, not selected", () => state().ActiveLine.Value == lineAt(0) && state().SelectedLine.Value == null);
            }

            AddStep("select world", () => state().SelectUnit(1));
            pressRAndWait();
            pressRAndWait();
            AddAssert("no more is selected than before", () => state().SelectedLine.Value, () => Is.EqualTo(selected ? lineAt(0) : null));

            if (!selected)
            {
                playheadTo(3800);
                AddUntilStep("the playhead's line is shown again", () => state().ActiveLine.Value == lineAt(1));
            }

            void pressRAndWait()
            {
                AddStep("press R", () => InputManager.Key(Key.R));
                AddAssert("line 0 is to be played", () => state().ReplayStopTime, () => Is.EqualTo(3200));
                AddUntilStep("from its start", () => EditorClock.IsRunning && EditorClock.CurrentTime < 2900);
                AddUntilStep("played", () => !EditorClock.IsRunning && EditorClock.CurrentTime >= 3200);
                AddWaitStep("settle", 3);
                AddAssert("line 0 and its word are still the ones worked on", () => state().ActiveLine.Value == lineAt(0) && state().SelectedUnitIndices.SetEquals(new[] { 1 }));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestAddingALineDropsTheSelectedLines(bool onTheStrip)
        {
            selectBothLines();

            if (onTheStrip)
            {
                showOnStrip(5500);
                AddStep("double click past the last line", () =>
                {
                    InputManager.MoveMouseTo(strip().ToScreenSpace(new Vector2(strip().PositionOf(5500), strip().DrawHeight / 2)));
                    InputManager.Click(MouseButton.Left);
                    InputManager.Click(MouseButton.Left);
                });
            }
            else
            {
                playheadTo(5500);
                clickButton("add line");
            }

            AddUntilStep("a third line, the one selected", () => EditorBeatmap.HitObjects.Count == 3 && state().SelectedLine.Value == lineAt(2));
            AddUntilStep("and shown", () => state().ActiveLine.Value == lineAt(2));
            AddAssert("alone", () => state().MultiSelectedLines, () => Is.Empty);

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddUntilStep("only the new line went", () => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Select(h => h.Line.RawText), () => Is.EquivalentTo(new[] { "hello world", "red apple pie" }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestPastingWordsDropsTheSelectedLines(bool backingWords)
        {
            if (backingWords)
                selectBackingWord(0);
            else
            {
                selectLine(1);
                AddStep("select red", () => state().SelectUnit(0));
            }

            AddStep("copy it", () => Editor.Copy());
            selectBothLines();
            playheadTo(4700);
            AddStep("paste", () => Editor.Paste());
            AddAssert("it is in line 1", () => (lineAt(1).Line.Units.Count, lineAt(1).Line.BackingVocals.Count), () => Is.EqualTo(backingWords ? (3, 1) : (4, 0)));
            AddAssert("no lines are selected with it", () => state().MultiSelectedLines, () => Is.Empty);

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddAssert("only the pasted word went", () => (EditorBeatmap.HitObjects.Count, lineAt(1).Line.Units.Count, lineAt(1).Line.BackingVocals.Count), () => Is.EqualTo((2, 3, 0)));
        }

        [Test]
        public void TestASubdividedBackingWordTakenOutOfTheSelectionIsKept()
        {
            selectBackingWord(0);
            AddStep("subdivide ooh, select all", () =>
            {
                TypeBeatEditorOperations.SubdivideBackingVocal(EditorBeatmap, lineAt(0), 0, null);
                state().SelectAllBackingWords(lineAt(0).Line.BackingVocals.Count);
            });
            AddAssert("ooh is in two pieces", () => backing().Length, () => Is.EqualTo(3));
            showOnStrip(2000);
            AddStep("Ctrl+click ooh", () =>
            {
                var block = strip().BackingBlockOf(lineAt(0), 0);

                // Its subdivision is in the middle.
                InputManager.MoveMouseTo(block.ToScreenSpace(new Vector2(block.DrawWidth / 4, block.DrawHeight / 2)));
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddAssert("only yeah is selected", () => state().SelectedBackingIndices, () => Is.EquivalentTo(new[] { 2 }));

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddAssert("ooh is still there", () => TypeBeatEditorOperations.BackingVocalText(lineAt(0).Line).Replace("|", string.Empty), () => Is.EqualTo("ooh"));
        }

        [Test]
        public void TestDraggingABackingWordOfAnotherLinePastItsNeighbourSelectsIt()
        {
            selectLine(1);
            showOnStrip(2000);
            dragBy("ooh past yeah", () => strip().BackingBlockOf(lineAt(0), 0),
                () => new Vector2(strip().ToScreenSpace(new Vector2(strip().PositionOf(2200), 0)).X - strip().ToScreenSpace(new Vector2(strip().PositionOf(1000), 0)).X, 0));

            AddAssert("they swapped places", () => lineAt(0).Line.BackingVocals.Select(w => w.Text), () => Is.EqualTo(new[] { "yeah", "ooh" }));
            AddUntilStep("line 0 is active", () => state().ActiveLine.Value == lineAt(0));
            AddAssert("ooh is selected", () => state().SelectedBackingIndices, () => Is.EquivalentTo(new[] { 1 }));

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddAssert("ooh went", () => lineAt(0).Line.BackingVocals.Select(w => w.Text), () => Is.EqualTo(new[] { "yeah" }));
        }

        [Test]
        public void TestSplittingAWordWithAltClickSelectsIt()
        {
            selectLine(1);
            AddStep("subdivide apple, select pie", () =>
            {
                TypeBeatEditorOperations.AddSyllableBoundary(EditorBeatmap, lineAt(1), 1, 3700);
                state().SelectUnit(2);
            });
            showOnStrip(3700);
            AddStep("Alt+click apple's subdivision", () =>
            {
                InputManager.MoveMouseTo(strip().SyllableHandleOf(lineAt(1), 1, 0));
                InputManager.PressKey(Key.AltLeft);
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(Key.AltLeft);
            });
            AddAssert("apple is two words", () => lineAt(1).Line.Units.Select(u => u.Text), () => Is.EqualTo(new[] { "red", "ap", "ple", "pie" }));
            AddAssert("the first of them is selected", () => state().SelectedUnitIndices, () => Is.EquivalentTo(new[] { 1 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestSplittingALineKeepsTheWordSelected(bool withTheKey)
        {
            selectLine(1);
            AddStep("select apple", () => state().SelectUnit(1));

            if (withTheKey)
                AddStep("press S", () => InputManager.Key(Key.S));
            else
                clickButton("split line (S)");

            AddUntilStep("two lines of it", () => EditorBeatmap.HitObjects.Count == 3 && lineAt(1).Line.RawText == "red" && lineAt(2).Line.RawText == "apple pie");
            AddUntilStep("the second is active", () => state().ActiveLine.Value == lineAt(2));
            AddAssert("with apple selected", () => state().SelectedUnitIndices, () => Is.EquivalentTo(new[] { 0 }));

            pressCtrlZ();
            AddUntilStep("one line of it again", () => EditorBeatmap.HitObjects.Count == 2 && lineAt(1).Line.RawText == "red apple pie");
            AddUntilStep("still the one worked on", () => state().ActiveLine.Value == lineAt(1) && state().SelectedLine.Value == lineAt(1));
            AddAssert("at apple", () => state().SelectedUnitIndices, () => Is.EquivalentTo(new[] { 1 }));

            AddStep("press S", () => InputManager.Key(Key.S));
            AddUntilStep("split again", () => EditorBeatmap.HitObjects.Count == 3 && state().ActiveLine.Value == lineAt(2));
            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddAssert("apple went, and nothing else", () => new[] { 1, 2 }.Select(i => lineAt(i).Line.RawText), () => Is.EqualTo(new[] { "red", "pie" }));
        }

        [TestCase("a subdivision")]
        [TestCase("a pause")]
        [TestCase("a hold")]
        public void TestDraggingAHandleInsideAWordSelectsTheWord(string kind)
        {
            string before = string.Empty;

            AddStep($"give apple {kind}", () =>
            {
                switch (kind)
                {
                    case "a subdivision":
                        TypeBeatEditorOperations.AddSyllableBoundary(EditorBeatmap, lineAt(1), 1, 3700);
                        break;

                    case "a pause":
                        TypeBeatEditorOperations.InsertWordPause(EditorBeatmap, lineAt(1), 1, 3700);
                        break;

                    case "a hold":
                        TypeBeatEditorOperations.AddHold(EditorBeatmap, lineAt(1), 1, 1, 3600);
                        break;
                }
            });
            selectLine(0);
            showOnStrip(3700);
            AddAssert("nothing of line 1 is selected", () => state().SelectedUnitIndices.Count == 0);
            AddStep("note apple", () => before = apple());

            dragBy(kind, () => kind switch
            {
                "a subdivision" => strip().SyllableHandleOf(lineAt(1), 1, 0),
                "a pause" => handle("PauseEdgeHandle"),
                _ => handle("HoldEdgeHandle"),
            }, new Vector2(16, 0));

            AddAssert("it moved", apple, () => Is.Not.EqualTo(before));
            AddUntilStep("line 1 is active", () => state().ActiveLine.Value == lineAt(1));
            AddAssert("apple is selected", () => state().SelectedUnitIndices, () => Is.EquivalentTo(new[] { 1 }));

            Drawable handle(string type) => strip().ChildrenOfType<Drawable>().Last(d => d.GetType().Name == type);

            string apple()
            {
                var unit = lineAt(1).Line.Units[1];
                return $"{string.Join(',', unit.SyllableBoundaries)} {string.Join(',', unit.Pauses)} {string.Join(',', unit.Objects.Holds.Select(h => (h.StartTime, h.EndTime)))}";
            }
        }

        private void selectBothLines()
        {
            AddStep("select both lines", () =>
            {
                state().SelectLine(lineAt(0));
                state().ToggleLine(lineAt(1));
            });
            AddUntilStep("line 1 is active", () => state().ActiveLine.Value == lineAt(1));
        }

        /// <summary>Drags what <paramref name="target"/> finds by <paramref name="distance"/> in screen space.</summary>
        private void dragBy(string description, Func<Drawable> target, Vector2 distance) => dragBy(description, target, () => distance);

        private void dragBy(string description, Func<Drawable> target, Func<Vector2> distance)
        {
            Vector2 end = Vector2.Zero;

            AddStep($"grab {description}", () =>
            {
                end = target().ScreenSpaceDrawQuad.Centre + distance();
                InputManager.MoveMouseTo(target());
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("start the drag", () => InputManager.MoveMouseTo(InputManager.CurrentState.Mouse.Position + new Vector2(10, 0)));
            AddStep("drag it", () => InputManager.MoveMouseTo(end));
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
        }

        private void showOnStrip(double time)
        {
            AddStep("hide the line list", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().LineListSidebar.Expanded.Value = false);
            AddUntilStep("hidden", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 1);
            AddStep($"bring {time} into view", () => state().RequestViewSnap(time));
            AddUntilStep("in view", () => strip().IsLoaded && Math.Abs(strip().PositionOf(time) - strip().DrawWidth / 2) < 1);
        }

        private void playheadTo(double time)
        {
            AddStep($"playhead to {time}", () => EditorClock.Seek(time));
            AddUntilStep("there", () => !EditorClock.IsSeeking && EditorClock.CurrentTime == time);
        }

        private void pressCtrlD() => AddStep("press ctrl+d", () =>
        {
            InputManager.PressKey(Key.ControlLeft);
            InputManager.Key(Key.D);
            InputManager.ReleaseKey(Key.ControlLeft);
        });

        private void pressCtrlZ() => AddStep("press ctrl+z", () =>
        {
            InputManager.PressKey(Key.ControlLeft);
            InputManager.Key(Key.Z);
            InputManager.ReleaseKey(Key.ControlLeft);
        });

        private void selectLine(int index)
        {
            AddStep($"select line {index}", () => state().SelectLine(lineAt(index)));
            AddUntilStep("it is active", () => state().ActiveLine.Value == lineAt(index));
        }

        private void selectBackingWord(int index)
        {
            selectLine(0);
            AddStep($"select backing word {index}", () => state().SelectBackingWord(index));
        }

        private string[] lit() => new[] { "add line", "split line (S)", "merge next (M)", "Quantize (Q)", "delete line" }.Where(text => button(text).Enabled.Value).ToArray();

        private RoundedButton button(string text)
            => Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().ChildrenOfType<RoundedButton>().Single(b => b.Text.ToString() == text);

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private OsuTextBox lineBox() => Editor.ChildrenOfType<LineListPanel.LineRow>().Single(r => r.HitObject == lineAt(1)).TextBox;

        private LyricEditState state() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private (double, double)[] backing() => lineAt(0).Line.BackingVocals.Select(w => (w.StartTime, w.EndTime)).ToArray();

        private double[] timesOf(int index) => lineAt(index).Line.Units.SelectMany(u => new[] { u.StartTime, u.EndTime }).ToArray();
    }
}
