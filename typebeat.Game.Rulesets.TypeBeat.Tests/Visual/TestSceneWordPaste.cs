// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Input;
using osu.Framework.Testing;
using osuTK;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The word paste's UI. Backlog 343: one click on a word of ANOTHER line selects that line and
    /// that word, so the paste lands there and not on word zero. Backlog 344: with no word selected
    /// the copied word is inserted at the playhead, and with the playhead outside the line it is
    /// refused with the panel's error flash.
    /// </summary>
    public partial class TestSceneWordPaste : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        /// <summary>
        /// Line 0 "eat apple now" [1000..3000], its "apple" 1400..2400 cut at 1700 ("ap|ple"). Line 1
        /// "red apple pie" [3000..5000]: red 3000..3400, apple 3400..4000, pie 4000..4600.
        /// </summary>
        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Word";
            beatmap.BeatmapInfo.Metadata.Title = "Paste";

            addLine(beatmap, 0, 1000, 3000,
                unit("eat", 1000, 1400),
                new TimedUnit
                {
                    Text = "apple", StartTime = 1400, EndTime = 2400, Source = TimingSource.Explicit, Confidence = 1,
                    SyllableBoundaries = new[] { 1700d }, SyllableSplits = new[] { 2 },
                },
                unit("now", 2500, 2900));
            addLine(beatmap, 1, 3000, 5000, unit("red", 3000, 3400), unit("apple", 3400, 4000), unit("pie", 4000, 4600));

            return beatmap;
        }

        private static TimedUnit unit(string text, double start, double end)
            => new TimedUnit { Text = text, StartTime = start, EndTime = end, Source = TimingSource.Explicit, Confidence = 1 };

        private static void addLine(Beatmap beatmap, int index, double start, double end, params TimedUnit[] units)
            => beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Granularity = TimingGranularity.Syllable,
                Line = new LyricLine
                {
                    RawText = string.Join(' ', units.Select(u => u.Text)),
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = units[^1].EndTime,
                    Units = units,
                },
            });

        private LyricComposeScreen screen() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private LyricEditState state() => screen().EditState;

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        /// <summary>Selects line 0's "apple" and copies it.</summary>
        private void copyTheSourceApple()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("park the playhead between the lines", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(3000);
            });
            AddStep("select line 0", () => state().SelectedLine.Value = lineAt(0));
            AddUntilStep("line 0 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("select its apple and copy", () =>
            {
                state().SelectUnit(1);
                screen().Copy();
            });
        }

        [Test]
        public void TestOneClickOnAnotherLinesWordSelectsItAndThePasteLandsThere()
        {
            copyTheSourceApple();

            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);
            AddAssert("line 1's apple is on screen", () => strip().PositionOf(3700) > 0 && strip().PositionOf(3700) < strip().DrawWidth);

            AddStep("click line 1's apple once", () =>
            {
                InputManager.MoveMouseTo(strip().ToScreenSpace(new Vector2(strip().PositionOf(3700), strip().DrawHeight / 2)));
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("line 1 is active", () => state().ActiveLine.Value == lineAt(1));
            AddUntilStep("and its apple is selected", () => state().SelectedUnitIndex.Value == 1);

            AddStep("paste timings", () => screen().PasteTimings());

            // 600 of room (up to pie) for the 1000 pattern: scaled by 0.6, the cut 300 in lands 180 in.
            AddAssert("the apple took the cut", () => lineAt(1).Line.Units[1].SyllableBoundaries.SequenceEqual(new[] { 3580d }));
            AddAssert("and the split", () => lineAt(1).Line.Units[1].SyllableSplits.SequenceEqual(new[] { 2 }));
            AddAssert("red was not re-timed", () => lineAt(1).Line.Units[0].StartTime == 3000 && lineAt(1).Line.Units[0].EndTime == 3400);
            AddAssert("pie was not crushed", () => lineAt(1).Line.Units[2].StartTime == 4000 && lineAt(1).Line.Units[2].EndTime == 4600);
        }

        /// <summary>
        /// Backlog 344 end to end: Ctrl+C on a word, one click on the grey space of ANOTHER line
        /// (which seeks the playhead there and selects the line with no word), Ctrl+V: the copied word
        /// goes in at the playhead as a new word, and the line's own "apple" is not re-timed (the
        /// no-selection text match of 343 is gone).
        /// </summary>
        [Test]
        public void TestCtrlVWithNoWordSelectedInsertsTheCopiedWordAtThePlayhead()
        {
            double playhead = 0;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("park the playhead between the lines", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(3000);
            });
            AddStep("select line 0", () => state().SelectedLine.Value = lineAt(0));
            AddUntilStep("line 0 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("select its apple", () => state().SelectUnit(1));
            AddStep("Ctrl+C", () => InputManager.Keys(PlatformAction.Copy));

            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);
            AddAssert("line 1's tail is on screen", () => strip().PositionOf(4800) > 0 && strip().PositionOf(4800) < strip().DrawWidth);

            AddStep("click line 1's grey space after pie", () =>
            {
                InputManager.MoveMouseTo(strip().ToScreenSpace(new Vector2(strip().PositionOf(4800), strip().DrawHeight / 2)));
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("line 1 active, no word selected", () => state().ActiveLine.Value == lineAt(1) && state().SelectedUnitIndex.Value == -1);
            AddUntilStep("the playhead reached the click", () => !EditorClock.IsSeeking && Math.Abs(EditorClock.CurrentTime - 4800) < 50);
            AddStep("Ctrl+V", () =>
            {
                playhead = EditorClock.CurrentTime;
                pressCtrlV();
            });

            AddAssert("the apple went in after pie", () => lineAt(1).Line.RawText == "red apple pie apple");
            AddAssert("at the playhead", () => lineAt(1).Line.Units[3].StartTime == playhead);
            AddAssert("with its cut", () => lineAt(1).Line.Units[3].SyllableBoundaries.Count == 1 && lineAt(1).Line.Units[3].SyllableSplits.SequenceEqual(new[] { 2 }));
            AddAssert("the line's own apple was not re-timed", () => lineAt(1).Line.Units[1].StartTime == 3400 && lineAt(1).Line.Units[1].EndTime == 4000
                                                                   && lineAt(1).Line.Units[1].SyllableBoundaries.Count == 0);
            AddAssert("pie was not moved", () => lineAt(1).Line.Units[2].StartTime == 4000 && lineAt(1).Line.Units[2].EndTime == 4600);
            AddAssert("the inserted word is selected", () => state().SelectedUnitIndex.Value == 3);
        }

        [Test]
        public void TestAPasteWithNoWordSelectedAndThePlayheadOutsideTheLineIsRefused()
        {
            int refusals = 0;
            string before = string.Empty;

            copyTheSourceApple();

            // Line 1 is selected from outside the strip, so the playhead stays inside line 0.
            AddStep("move the playhead into line 0", () => EditorClock.Seek(2000));
            AddStep("select line 1, no word", () => state().SelectedLine.Value = lineAt(1));
            AddUntilStep("line 1 active, nothing selected", () => state().ActiveLine.Value == lineAt(1) && state().SelectedUnitIndex.Value == -1);

            AddStep("paste", () =>
            {
                state().ActionRefused += () => refusals++;
                before = describe(lineAt(1).Line);
                screen().Paste();
            });

            AddAssert("refused", () => refusals == 1);
            AddAssert("line 1 unchanged, its own apple included", () => describe(lineAt(1).Line) == before);
        }

        /// <summary>
        /// Past the last line (sung to 4600) Paste works with line 0 selected: near it the word joins that line, and far out it
        /// is a line of its own. Either way the line that took it is shown, with the word selected.
        /// </summary>
        [Test]
        public void TestPastingPastTheLastLine()
        {
            int refusals = 0;

            copyTheSourceApple();

            AddStep("watch for refusals", () => state().ActionRefused += () => refusals++);
            AddStep("move the playhead past the last line", () => EditorClock.Seek(7000));
            AddAssert("line 0 is still the active one", () => state().ActiveLine.Value == lineAt(0));
            AddStep("paste", () => screen().Paste());

            AddAssert("the last line took the word", () => lineAt(1).Line.RawText, () => Is.EqualTo("red apple pie apple"));
            AddAssert("at the playhead", () => lineAt(1).Line.Units[3].StartTime, () => Is.EqualTo(7000).Within(1));
            AddUntilStep("the last line is shown, the word selected", () => state().ActiveLine.Value == lineAt(1) && state().SelectedUnitIndices.SequenceEqual(new[] { 3 }));

            AddStep("move far past it", () => EditorClock.Seek(30000));
            AddStep("paste", () => screen().Paste());

            AddAssert("the word is a line of its own", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(l => l.Line.RawText),
                () => Is.EqualTo(new[] { "eat apple now", "red apple pie apple", "apple" }));
            AddAssert("starting at the playhead", () => lineAt(2).Line.StartTime, () => Is.EqualTo(30000).Within(1));
            AddUntilStep("that line is shown, the word selected", () => state().ActiveLine.Value == lineAt(2) && state().SelectedUnitIndices.SequenceEqual(new[] { 0 }));
            AddAssert("nothing was refused", () => refusals == 0);
        }

        /// <summary>
        /// The reported bug: a word copied and pasted straight back into its OWN line did nothing, because
        /// the copy leaves it selected and the one paste re-timed a selected word (onto its own timing).
        /// Paste now always inserts at the playhead, so the word goes in again; re-timing is Paste timings.
        /// </summary>
        [Test]
        public void TestAWordPastedBackIntoItsOwnLineGoesInAgain()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("park the playhead in the gap after apple", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2450);
            });
            AddStep("select line 0", () => state().SelectedLine.Value = lineAt(0));
            AddUntilStep("line 0 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("select its apple", () => state().SelectUnit(1));
            AddStep("Ctrl+C", () => InputManager.Keys(PlatformAction.Copy));
            AddAssert("apple is still selected", () => state().SelectedUnitIndex.Value == 1);

            AddStep("Ctrl+V", pressCtrlV);

            AddAssert("a second apple went in", () => lineAt(0).Line.RawText == "eat apple apple now");
            AddAssert("at the playhead", () => lineAt(0).Line.Units[2].StartTime == 2450);
            AddAssert("the copied apple was not re-timed", () => lineAt(0).Line.Units[1].StartTime == 1400 && lineAt(0).Line.Units[1].EndTime == 2400);
        }

        [Test]
        public void TestPasteTimingsWithNoWordSelectedIsRefused()
        {
            int refusals = 0;
            string before = string.Empty;

            copyTheSourceApple();

            AddStep("select line 1, no word", () => state().SelectedLine.Value = lineAt(1));
            AddUntilStep("line 1 active, nothing selected", () => state().ActiveLine.Value == lineAt(1) && state().SelectedUnitIndex.Value == -1);

            AddStep("Ctrl+Shift+V", () =>
            {
                state().ActionRefused += () => refusals++;
                before = describe(lineAt(1).Line);
                InputManager.PressKey(Key.ControlLeft);
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.Key(Key.V);
                InputManager.ReleaseKey(Key.ShiftLeft);
                InputManager.ReleaseKey(Key.ControlLeft);
            });

            AddAssert("refused", () => refusals == 1);
            AddAssert("line 1 unchanged", () => describe(lineAt(1).Line) == before);
        }

        /// <summary>
        /// The reported clip: every word of one line copied, every word of another selected, Paste timings.
        /// A select-all makes the LAST word primary, and the paste used to start there, laying only the
        /// run's first word onto it. It starts at the first selected word, so the whole run lands.
        /// </summary>
        [Test]
        public void TestPasteTimingsOverASelectAllStartsAtTheFirstWord()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("select line 0", () => state().SelectedLine.Value = lineAt(0));
            AddUntilStep("line 0 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("select all its words and copy", () =>
            {
                state().SelectAllUnits(3);
                screen().Copy();
            });

            AddStep("select line 1", () => state().SelectedLine.Value = lineAt(1));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(1));
            AddStep("select all its words", () => state().SelectAllUnits(3));
            AddAssert("pie is the primary word", () => state().SelectedUnitIndex.Value == 2);

            AddStep("paste timings", () => screen().PasteTimings());

            // eat 0..400, apple 400..1400 (cut 300 in), now 1500..1900, laid from red's start (3000): it fits unscaled.
            AddAssert("red took eat's span", () => lineAt(1).Line.Units[0].StartTime == 3000 && lineAt(1).Line.Units[0].EndTime == 3400);
            AddAssert("apple took apple's span and cut", () => lineAt(1).Line.Units[1].StartTime == 3400 && lineAt(1).Line.Units[1].EndTime == 4400
                                                               && lineAt(1).Line.Units[1].SyllableBoundaries.SequenceEqual(new[] { 3700d }));
            AddAssert("pie took now's span", () => lineAt(1).Line.Units[2].StartTime == 4500 && lineAt(1).Line.Units[2].EndTime == 4900);
            AddAssert("line 1 kept its own words", () => lineAt(1).Line.RawText == "red apple pie");
        }

        [Test]
        public void TestCtrlDLeavesTheMapAloneWhileTextIsTyped([Values] bool typing)
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("the playhead after pie", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(4700);
            });
            AddUntilStep("it is there", () => !EditorClock.IsSeeking && EditorClock.CurrentTime == 4700);
            AddStep("select line 1", () => state().SelectedLine.Value = lineAt(1));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(1));
            AddStep("select its apple", () => state().SelectUnit(1));

            if (typing)
                AddStep("type in the line's text", () => ((IFocusManager)InputManager).ChangeFocus(Editor.ChildrenOfType<LineListPanel.LineRow>().Last().TextBox));

            AddStep("Ctrl+D", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.D);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddAssert(typing ? "no word was added" : "the apple is there twice", () => lineAt(1).Line.RawText, () => Is.EqualTo(typing ? "red apple pie" : "red apple pie apple"));
        }

        /// <summary>Ctrl+V as keys, which the editor reads as its rebindable paste action.</summary>
        private void pressCtrlV()
        {
            InputManager.PressKey(Key.ControlLeft);
            InputManager.Key(Key.V);
            InputManager.ReleaseKey(Key.ControlLeft);
        }

        private static string describe(LyricLine line)
            => string.Join(" ", line.Units.Select(u => $"{u.Text}:{u.StartTime}-{u.EndTime}/{string.Join(",", u.SyllableBoundaries)}"));
    }
}
