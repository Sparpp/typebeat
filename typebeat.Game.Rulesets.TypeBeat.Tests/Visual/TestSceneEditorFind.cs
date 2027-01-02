// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The line list's find and replace: opened by Ctrl+F or its magnifying glass, going through the lines that match, and
    /// replacing without losing timings.
    /// </summary>
    public partial class TestSceneEditorFind : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        private static readonly string[] lyrics =
        {
            "I had it under control",
            "Everything I loved",
            "everything that I owned",
            "And every time I think about it",
            "Love is all I loved",
        };

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = ruleset;

            for (int i = 0; i < lyrics.Length; i++)
            {
                double start = 1000 + i * 3000;
                string[] words = lyrics[i].Split(' ');

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = start,
                    LineIndex = i,
                    Granularity = TimingGranularity.Word,
                    Line = new LyricLine
                    {
                        RawText = lyrics[i],
                        StartTime = start,
                        EndTime = start + 3000,
                        SingEndTime = start + words.Length * 400,
                        Units = words.Select((w, j) => new TimedUnit
                        {
                            Text = w,
                            StartTime = start + j * 400,
                            EndTime = start + (j + 1) * 400,
                            Source = TimingSource.Explicit,
                            SyllableBoundaries = w.Length > 8 ? new[] { start + j * 400 + 130 } : Array.Empty<double>(),
                            SyllableSplits = w.Length > 8 ? new[] { 5 } : Array.Empty<int>(),
                        }).ToArray(),
                    },
                });
            }

            return beatmap;
        }

        [SetUpSteps]
        public void SetUpFind()
        {
            AddUntilStep("line list loaded", () => Editor.ChildrenOfType<LineListPanel>().SingleOrDefault()?.ChildrenOfType<LineListPanel.LineRow>().Count() == lyrics.Length);
            AddStep("select the first line", () => state().SelectLine(line(0)));
        }

        [Test]
        public void TestShortcutOpensAndEscapeCloses()
        {
            AddAssert("only the magnifying glass", () => search().DrawSize.X, () => Is.EqualTo(LyricSearchBar.ICON_SIZE));
            pressFind();
            AddUntilStep("find box focused", () => search().FindBox.HasFocus);
            AddUntilStep("opened out", () => search().DrawWidth > 300 && search().DrawWidth < panel().DrawWidth);
            AddUntilStep("the first line is below it", () => row(0).ScreenSpaceDrawQuad.TopLeft.Y >= search().ScreenSpaceDrawQuad.BottomLeft.Y);

            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddAssert("closed", () => !search().Open.Value);
            AddAssert("still in the editor, with the line selected", () => Editor.IsCurrentScreen() && state().SelectedLine.Value == line(0));
            AddUntilStep("back to the magnifying glass", () => search().DrawWidth == LyricSearchBar.ICON_SIZE);

            AddStep("click it", () => click(search()));
            AddUntilStep("open again", () => search().Open.Value && search().FindBox.HasFocus);
        }

        [Test]
        public void TestShortcutOpensACollapsedList()
        {
            AddStep("collapse the list", () => sidebar().Expanded.Value = false);
            pressFind();
            AddAssert("list is back", () => sidebar().Expanded.Value);
            AddUntilStep("find box focused", () => search().FindBox.HasFocus);
        }

        [Test]
        public void TestGoingThroughMatches()
        {
            pressFind();
            type("love");
            AddUntilStep("counted", () => search().ResultText, () => Is.EqualTo("1 of 3"));
            AddUntilStep("marked in the rows", () => new[] { 0, 1, 2, 3, 4 }.Select(i => row(i).VisibleSearchMatches.Count()), () => Is.EqualTo(new[] { 0, 1, 0, 0, 2 }));
            AddAssert("typing selects nothing", () => state().SelectedLine.Value == line(0));

            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddAssert("second match", () => search().ResultText, () => Is.EqualTo("2 of 3"));
            AddAssert("its line is selected", () => state().SelectedLine.Value == line(4));
            AddUntilStep("playhead went to it", () => Math.Abs(EditorClock.CurrentTime - line(4).Line.StartTime) < 1);
            AddAssert("the line's start was not stamped", () => line(4).Line.StartTime, () => Is.EqualTo(13000));

            AddStep("twice more", () =>
            {
                InputManager.Key(Key.Enter);
                InputManager.Key(Key.Enter);
            });
            AddAssert("round to the first", () => search().ResultText, () => Is.EqualTo("1 of 3"));
            AddStep("back with shift", () =>
            {
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.Key(Key.Enter);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });
            AddAssert("the last", () => search().ResultText, () => Is.EqualTo("3 of 3"));

            clickButton("Match case");
            AddUntilStep("only the lower case ones", () => search().ResultText.EndsWith("of 2", StringComparison.Ordinal));
            AddUntilStep("the box has focus again", () => search().FindBox.HasFocus);
            clickButton("Match whole word");
            AddUntilStep("none on its own", () => search().ResultText, () => Is.EqualTo("No results"));

            AddStep("close", () => InputManager.Key(Key.Escape));
            AddUntilStep("no marks left", () => !panel().ChildrenOfType<LineListPanel.LineRow>().SelectMany(r => r.VisibleSearchMatches).Any());
        }

        [Test]
        public void TestFindInSelection()
        {
            pressFind();
            type("i");
            AddStep("select two lines", () =>
            {
                state().SelectLine(line(1));
                state().ToggleLine(line(2));
            });
            clickButton("Match whole word");
            clickButton("Find in selection");
            AddUntilStep("only those", () => search().ResultText, () => Is.EqualTo("1 of 2"));
            AddStep("next", () => InputManager.Key(Key.Enter));
            AddAssert("still both, though one is selected now", () => search().ResultText, () => Is.EqualTo("2 of 2"));
            clickButton("Find in selection");
            AddUntilStep("all again", () => search().ResultText.EndsWith("of 5", StringComparison.Ordinal));
        }

        /// <summary>The lines selected are "Everything I loved" and "everything that I owned"; "And every time ..." comes after them.</summary>
        [Test]
        public void TestFindInSelectionLeavesOutADeletedLine()
        {
            findInTheTwoMiddleLines("every");
            AddUntilStep("one in each", () => search().ResultText.EndsWith("of 2", StringComparison.Ordinal));

            AddStep("delete the second of them", () => TypeBeatEditorOperations.DeleteLine(EditorBeatmap, line(2)));
            AddUntilStep("only the first is left", () => search().ResultText, () => Is.EqualTo("1 of 1"));

            openReplace();
            type("any");
            clickButton("Replace all");
            AddUntilStep("replaced in it", () => line(1).Line.RawText, () => Is.EqualTo("anything I loved"));
            AddAssert("not in the line that was not selected", () => line(2).Line.RawText, () => Is.EqualTo(lyrics[3]));
        }

        [Test]
        public void TestFindInSelectionKeepsItsLinesOverAnUndo()
        {
            AddStep("add a line above", () => TypeBeatEditorOperations.AddLine(EditorBeatmap, 2500));
            AddStep("select the second line of the song", () => state().SelectLine(line(2)));
            pressFind();
            type("i");
            clickButton("Match whole word");
            clickButton("Find in selection");
            AddUntilStep("found in it", () => matched(), () => Is.EqualTo(new[] { lyrics[1] }));

            AddStep("undo the added line", () => Editor.Undo());
            AddUntilStep("undone", () => EditorBeatmap.HitObjects.Count == lyrics.Length);
            AddUntilStep("the rows are new", () => panel().ChildrenOfType<LineListPanel.LineRow>().Count() == lyrics.Length);
            AddWaitStep("settle", 3);
            AddAssert("still found in it", () => matched(), () => Is.EqualTo(new[] { lyrics[1] }));
        }

        [Test]
        public void TestReplacingInTheSelectionAndUndoingItKeepsTheSelection()
        {
            findInTheTwoMiddleLines("every");
            openReplace();
            type("any");
            clickButton("Replace all");
            AddUntilStep("only in the two", () => new[] { 1, 2, 3 }.Select(i => line(i).Line.RawText), () => Is.EqualTo(new[] { "anything I loved", "anything that I owned", lyrics[3] }));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("the same two again", () => matched(), () => Is.EqualTo(new[] { lyrics[1], lyrics[2] }));
        }

        private void findInTheTwoMiddleLines(string text)
        {
            pressFind();
            type(text);
            AddStep("select two lines", () =>
            {
                state().SelectLine(line(1));
                state().ToggleLine(line(2));
            });
            clickButton("Find in selection");
        }

        /// <summary>The texts of the lines a match is marked in.</summary>
        private string[] matched() => panel().ChildrenOfType<LineListPanel.LineRow>().Where(r => r.VisibleSearchMatches.Any()).Select(r => r.HitObject.Line.RawText).ToArray();

        [Test]
        public void TestReplaceOneAfterTheOther()
        {
            pressFind();
            type("loved");
            openReplace();
            type("liked");
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("first replaced", () => line(1).Line.RawText, () => Is.EqualTo("Everything I liked"));
            AddAssert("the other not", () => line(4).Line.RawText, () => Is.EqualTo(lyrics[4]));
            AddUntilStep("on to the other", () => search().ResultText == "1 of 1" && state().SelectedLine.Value == line(4));
            AddAssert("timings kept", () => spans(1), () => Is.EqualTo(new[] { (4000d, 4400d), (4400d, 4800d), (4800d, 5200d) }));

            AddUntilStep("the replace box kept focus", () => search().ReplaceBox.HasFocus);
            AddStep("and that one", () => InputManager.Key(Key.Enter));
            AddUntilStep("replaced", () => line(4).Line.RawText, () => Is.EqualTo("Love is all I liked"));
            AddUntilStep("none left", () => search().ResultText, () => Is.EqualTo("No results"));
        }

        [TestCase("Replace")]
        [TestCase("All")]
        public void TestReplacingWithTheCaretInALineKeepsBoth(string how)
        {
            pressFind();
            type("loved");
            openReplace();
            type("liked");
            AddUntilStep("found", () => search().ResultText, () => Is.EqualTo("1 of 2"));

            AddStep("edit the second row", () => click(row(1).TextBox));
            AddUntilStep("in it", () => row(1).TextBox.HasFocus);
            // Two spaces, which the line does not keep: the box and the line then differ even once committed.
            AddStep("add a word", () => row(1).TextBox.Text = "Everything I  truly loved");

            AddStep($"click {how}", () => click(search().ChildrenOfType<LyricSearchBar.BarButton>().Single(b => b.Text == how)));
            AddUntilStep("out of the row", () => search().ReplaceBox.HasFocus);
            AddWaitStep("settle", 2);
            AddAssert("the word and the replacement", () => line(1).Line.RawText, () => Is.EqualTo("Everything I truly liked"));
            AddAssert("the other line", () => line(4).Line.RawText, () => Is.EqualTo(how == "All" ? "Love is all I liked" : lyrics[4]));
        }

        [Test]
        public void TestReplaceAllIsOneUndoStep()
        {
            AddStep("on someone else's map", () => EditorBeatmap.KeepsReviewEdits = true);
            pressFind();
            type("everything");
            openReplace();
            type("anything");
            clickButton("Preserve case");
            clickButton("Replace all");
            AddUntilStep("both, in their own case", () => new[] { line(1).Line.RawText, line(2).Line.RawText }, () => Is.EqualTo(new[] { "Anything I loved", "anything that I owned" }));
            AddAssert("the cut in the word is where it was", () => line(1).Line.Units[0].SyllableBoundaries, () => Is.EqualTo(new[] { 4130d }));
            AddAssert("before the same letters", () => line(1).Line.Units[0].SyllableSplits, () => Is.EqualTo(new[] { 3 }));
            AddAssert("noted for a review", () => ReviewEditLog.Read(EditorBeatmap.ReviewEdits),
                () => Is.EqualTo(new[] { new ReviewReplace("everything", "anything", MatchCase: false, WholeWord: false, PreserveCase: true, Original: false) }));

            AddStep("undo", () => Editor.Undo());
            AddAssert("both back", () => new[] { line(1).Line.RawText, line(2).Line.RawText }, () => Is.EqualTo(new[] { lyrics[1], lyrics[2] }));
            AddAssert("and the note gone", () => EditorBeatmap.ReviewEdits, () => Is.Null);
            AddUntilStep("and found again", () => search().ResultText.EndsWith("of 2", StringComparison.Ordinal));
        }

        [Test]
        public void TestMovingTheCutsOfAWord()
        {
            AddStep("divide a word in another place", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(2), "eve|rything that I owned"));
            AddStep("hold a letter in the other", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(1), "E=very|thing I loved"));
            pressFind();
            type("everything");
            AddUntilStep("both found", () => search().ResultText, () => Is.EqualTo("1 of 2"));
            type("every|thing");
            AddUntilStep("only the one divided there", () => search().ResultText == "1 of 1" && matched().Single() == lyrics[1]);

            openReplace();
            type("ever|ything");
            clickButton("Preserve case");
            clickButton("Replace all");
            AddUntilStep("moved, and still held", () => TypeBeatEditorOperations.PipeDisplayText(line(1).Line), () => Is.EqualTo("E=ver|ything I loved"));
            AddAssert("at its time", () => line(1).Line.Units[0].SyllableBoundaries, () => Is.EqualTo(new[] { 4130d }));
            AddAssert("the other left alone", () => TypeBeatEditorOperations.PipeDisplayText(line(2).Line), () => Is.EqualTo("eve|rything that I owned"));
            AddUntilStep("none left", () => search().ResultText, () => Is.EqualTo("No results"));
        }

        [Test]
        public void TestTakingAWordOutLeavesTheOthersAlone()
        {
            pressFind();
            type("think ");
            openReplace();
            clickButton("Replace all");
            AddUntilStep("taken out", () => line(3).Line.RawText, () => Is.EqualTo("And every time I about it"));
            AddAssert("the rest where it was", () => spans(3), () => Is.EqualTo(new[] { (10000d, 10400d), (10400d, 10800d), (10800d, 11200d), (11200d, 11600d), (12000d, 12400d), (12400d, 12800d) }));
        }

        [Test]
        public void TestAWholeLineCannotBeEmptied()
        {
            pressFind();
            type(lyrics[0]);
            openReplace();
            clickButton("Replace all");
            AddWaitStep("wait", 3);
            AddAssert("still there", () => line(0).Line.RawText, () => Is.EqualTo(lyrics[0]));
        }

        [Test]
        public void TestSearchStartsFromTheTextSelectedInARow()
        {
            AddStep("edit the second row", () => click(row(1).TextBox));
            AddStep("select all of it", () => row(1).TextBox.SelectAll());
            pressFind();
            AddUntilStep("searched for", () => search().Query.Value, () => Is.EqualTo(lyrics[1]));
            AddUntilStep("and found", () => search().ResultText, () => Is.EqualTo("1 of 1"));
        }

        [Test]
        public void TestNothingIsReplacedUnderReview()
        {
            AddStep("lock the map", () => state().ReadOnly.Value = true);
            pressFind();
            type("loved");
            AddUntilStep("found", () => search().ResultText, () => Is.EqualTo("1 of 2"));
            openReplace();
            type("liked");
            AddAssert("buttons off", () => button("Replace all").Enabled.Value, () => Is.False);
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddWaitStep("wait", 3);
            AddAssert("unchanged", () => line(1).Line.RawText, () => Is.EqualTo(lyrics[1]));
        }

        private void pressFind() => AddStep("press Ctrl+F", () =>
        {
            InputManager.PressKey(Key.ControlLeft);
            InputManager.Key(Key.F);
            InputManager.ReleaseKey(Key.ControlLeft);
        });

        private void type(string text)
        {
            AddUntilStep("a box has focus", () => search().FindBox.HasFocus || search().ReplaceBox.HasFocus);
            AddStep($"type \"{text}\"", () => ((TextBox)(search().FindBox.HasFocus ? search().FindBox : search().ReplaceBox)).Text = text);
        }

        private void openReplace()
        {
            clickButton("Toggle replace");
            AddUntilStep("replace box focused", () => search().ReplaceBox.HasFocus);
            AddWaitStep("let it open", 5);
        }

        private void clickButton(string tooltip) => AddStep($"click {tooltip}", () => click(button(tooltip)));

        private void click(Drawable drawable)
        {
            InputManager.MoveMouseTo(drawable);
            InputManager.Click(MouseButton.Left);
        }

        private LyricSearchBar.BarButton button(string tooltip) => search().ChildrenOfType<LyricSearchBar.BarButton>().Single(b => b.TooltipText.ToString() == tooltip);

        private LineListSidebar sidebar() => Editor.ChildrenOfType<LineListSidebar>().Single();
        private LineListPanel panel() => Editor.ChildrenOfType<LineListPanel>().Single();
        private LyricSearchBar search() => panel().Search;
        private LyricEditState state() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;
        private TypeBeatHitObject line(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];
        private LineListPanel.LineRow row(int index) => panel().ChildrenOfType<LineListPanel.LineRow>().Single(r => r.HitObject == line(index));
        private IEnumerable<(double, double)> spans(int index) => line(index).Line.Units.Select(u => (u.StartTime, u.EndTime));
    }
}
