// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The lyric editor's right-click menus: a right-click selects what it lands on unless that is already selected, never
    /// moves the playhead, and the items act on the selection (words, lines) or at the time right-clicked (empty space).
    /// While a review is placed the menus offer no edits.
    /// </summary>
    public partial class TestSceneEditorContextMenus : EditorTestScene
    {
        private const double playhead = 500;

        private ReviewTestSetup server = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [Resolved]
        private Storage storage { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        /// <summary>
        /// Line 0 "hello world" [1000..3000] (where ReviewTestSetup's flags stand), line 1 "red apple pie" [3000..5000],
        /// line 2 "third line" [5000..7000].
        /// </summary>
        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Context menus";

            addLine(beatmap, 0, 1000, 3000, ("hello", 1000, 1900), ("world", 2000, 2900));
            addLine(beatmap, 1, 3000, 5000, ("red", 3000, 3400), ("apple", 3400, 4000), ("pie", 4000, 4600));
            addLine(beatmap, 2, 5000, 7000, ("third", 5000, 5900), ("line", 6000, 6900));

            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, double start, double end, params (string Text, double Start, double End)[] words)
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
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true && rows().Count() == 3);
            AddStep("park the playhead before the map", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(playhead);
            });
            AddUntilStep("parked", () => !EditorClock.IsSeeking && EditorClock.CurrentTime == playhead);
        }

        [Test]
        public void TestRightClickOnAWordOfAnotherLineSelectsItAndOpensItsMenu()
        {
            AddStep("select line 0", () => state().SelectLine(lineAt(0)));
            AddUntilStep("line 0 active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(0)));
            showOnStrip(3700);

            rightClick("right-click line 1's apple", () => strip().WordBlockOf(lineAt(1), 1).ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("line 1 is active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(1)));
            AddAssert("with its apple alone selected", () => state().SelectedUnitIndices.SequenceEqual(new[] { 1 }) && state().SelectedUnitIndex.Value == 1);
            AddAssert("it is the word menu of a main-track word", () => labels().Contains("Delete") && labels().Contains("Move to backing track") && !labels().Contains("Move to main track"));
            AddAssert("the playhead did not move", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));
        }

        [Test]
        public void TestRightClickInsideAWordSelectionKeepsItAndDeleteRemovesAllOfIt()
        {
            AddStep("select line 1", () => state().SelectLine(lineAt(1)));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(1)));
            AddStep("select red and apple", () => state().SelectUnitRange(0, 1));
            showOnStrip(3500);

            rightClick("right-click red", () => strip().WordBlockOf(lineAt(1), 0).ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("both stay selected", () => state().SelectedUnitIndices.OrderBy(i => i).SequenceEqual(new[] { 0, 1 }));

            clickItem("Delete");

            AddUntilStep("both words are gone", () => lineAt(1).Line.RawText, () => Is.EqualTo("pie"));
            AddAssert("pie stayed where it is sung", () => lineAt(1).Line.Units.Single().StartTime == 4000 && lineAt(1).Line.Units.Single().EndTime == 4600);
            AddAssert("the playhead did not move", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));
        }

        [Test]
        public void TestRippleTrimCutsTheWordUnderThePlayheadFromTheKeyAndTheMenu()
        {
            // Line 1: red [3000, 3400], apple [3400, 4000], pie [4000, 4600].
            seekInto(1, 3200);
            AddStep("select pie, which the playhead is not in", () => state().SelectUnit(2));
            AddStep("press W", () => InputManager.Key(Key.W));
            AddAssert("nothing was cut", () => timesOf(1), () => Is.EqualTo(new[] { 3000d, 3400, 3400, 4000, 4000, 4600 }));

            AddStep("select red", () => state().SelectUnit(0));
            AddStep("press W", () => InputManager.Key(Key.W));
            AddAssert("red ends at the playhead, the rest followed", () => timesOf(1), () => Is.EqualTo(new[] { 3000d, 3200, 3200, 3800, 3800, 4400 }));
            AddAssert("the selection moved on to apple", () => state().SelectedUnitIndices.SequenceEqual(new[] { 1 }));

            seekInto(1, 3500);
            AddStep("select nothing", () => state().ClearUnitSelection());
            AddStep("press W", () => InputManager.Key(Key.W));
            AddAssert("the word under the playhead was cut", () => timesOf(1), () => Is.EqualTo(new[] { 3000d, 3200, 3200, 3500, 3500, 4100 }));
            AddAssert("still nothing selected", () => state().SelectedUnitIndices.Count == 0);

            seekInto(1, 3900);
            AddStep("click into the line's lyric box", () =>
            {
                InputManager.MoveMouseTo(lyricBox());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("focused", () => lyricBox().HasFocus);
            AddStep("type a W", () => InputManager.Key(Key.W));
            AddAssert("typing cuts nothing", () => timesOf(1), () => Is.EqualTo(new[] { 3000d, 3200, 3200, 3500, 3500, 4100 }));
            AddStep("leave the box", () => ((IFocusManager)InputManager).ChangeFocus(null));

            showOnStrip(3500);
            rightClick("right-click red", () => strip().WordBlockOf(lineAt(1), 0).ScreenSpaceDrawQuad.Centre);
            AddUntilStep("greyed, as the playhead is not in red", () => menuOpen() && item("Ripple trim").Action.Disabled);
            AddStep("close the menu", () => contextMenu().Close());
            rightClick("right-click pie", () => strip().WordBlockOf(lineAt(1), 2).ScreenSpaceDrawQuad.Centre);
            clickItem("Ripple trim");
            AddAssert("pie was cut", () => timesOf(1), () => Is.EqualTo(new[] { 3000d, 3200, 3200, 3500, 3500, 3900 }));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("pie is back", () => timesOf(1).Last(), () => Is.EqualTo(4100));
        }

        private void seekInto(int line, double time)
        {
            AddStep($"select line {line} and seek to {time}", () =>
            {
                state().SelectLine(lineAt(line));
                EditorClock.Seek(time);
            });
            AddUntilStep("there", () => !EditorClock.IsSeeking && EditorClock.CurrentTime == time && state().ActiveLine.Value == lineAt(line));
        }

        private OsuTextBox lyricBox() => rowOf(1).ChildrenOfType<OsuTextBox>().First();

        private double[] timesOf(int line) => lineAt(line).Line.Units.SelectMany(u => new[] { u.StartTime, u.EndTime }).ToArray();

        [Test]
        public void TestMoveToBackingTrackAndBackKeepsTheWordWhereItIsSung()
        {
            AddStep("select line 1", () => state().SelectLine(lineAt(1)));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(1)));
            showOnStrip(4300);

            rightClick("right-click pie", () => strip().WordBlockOf(lineAt(1), 2).ScreenSpaceDrawQuad.Centre);
            clickItem("Move to backing track");

            AddUntilStep("pie is a backing word", () => lineAt(1).Line.RawText == "red apple" && lineAt(1).Line.BackingVocals.Count == 1);
            AddAssert("sung where it was", () => lineAt(1).Line.BackingVocals[0] is var word && word.Text == "pie" && word.StartTime == 4000 && word.EndTime == 4600);

            AddUntilStep("its backing block is on the strip", () => strip().BackingBlockCount(lineAt(1)) == 1 && strip().BackingBlockOf(lineAt(1), 0).IsPresent);
            rightClick("right-click it", () => strip().BackingBlockOf(lineAt(1), 0).ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("the backing word is selected", () => state().BackingTrackSelected && state().SelectedBackingIndices.SequenceEqual(new[] { 0 }));
            AddAssert("it offers the main track", () => labels().Contains("Move to main track") && !labels().Contains("Move to backing track"));

            clickItem("Move to main track");

            AddUntilStep("pie is typed again", () => lineAt(1).Line.RawText == "red apple pie" && lineAt(1).Line.BackingVocals.Count == 0);
            AddAssert("still sung where it was", () => lineAt(1).Line.Units[2].StartTime == 4000 && lineAt(1).Line.Units[2].EndTime == 4600);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestQuantizeAllIncludesUnselectedLinesAndUndoesOnce(bool hotkey)
        {
            AddStep("select only the middle line", () =>
            {
                EditorBeatmap.ControlPointInfo.Add(0, new typebeat.Game.Beatmaps.ControlPoints.TimingControlPoint { BeatLength = 500 });
                compose().LineListSidebar.Expanded.Value = true;
                state().SelectLine(lineAt(1));
            });

            if (hotkey)
            {
                AddStep("press Ctrl+Shift+Q", () =>
                {
                    InputManager.PressKey(Key.ControlLeft);
                    InputManager.PressKey(Key.ShiftLeft);
                    InputManager.Key(Key.Q);
                    InputManager.ReleaseKey(Key.ShiftLeft);
                    InputManager.ReleaseKey(Key.ControlLeft);
                });
            }
            else
            {
                rightClick("right-click the middle row", () => rowOf(1).ScreenSpaceDrawQuad.Centre);
                AddUntilStep("the menu opens", menuOpen);
                clickItem("Quantize all");
            }

            AddUntilStep("all three lines snapped", () => firstEnd(0) != 1900 && firstEnd(1) != 3400 && firstEnd(2) != 5900);
            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("all three restored", () => firstEnd(0) == 1900 && firstEnd(1) == 3400 && firstEnd(2) == 5900);

            double firstEnd(int index) => lineAt(index).Line.Units[0].EndTime;
        }

        [Test]
        public void TestTheQuantizeGearQuantizesAllWithNothingSelected()
        {
            AddStep("a beat of half a second", () => EditorBeatmap.ControlPointInfo.Add(0, new typebeat.Game.Beatmaps.ControlPoints.TimingControlPoint { BeatLength = 500 }));
            AddUntilStep("the button is greyed out", () => quantize()?.Enabled.Value == false);
            AddStep("click its gear", () =>
            {
                InputManager.MoveMouseTo(Editor.ChildrenOfType<ActiveLineDetailPanel.QuantizeSettingsButton>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("its option is shown", () => option()?.IsPresent == true);
            AddUntilStep("below the button and on screen", () =>
            {
                var shown = option()!.ScreenSpaceDrawQuad.AABBFloat;
                var screen = Editor.ScreenSpaceDrawQuad.AABBFloat;
                return shown.Top > quantize()!.ScreenSpaceDrawQuad.AABBFloat.Bottom && shown.Left >= screen.Left && shown.Right <= screen.Right;
            });
            AddAssert("nothing was snapped yet", () => firstEnd(0) == 1900);
            AddStep("click it", () =>
            {
                InputManager.MoveMouseTo(option()!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("all three lines snapped", () => firstEnd(0) != 1900 && firstEnd(1) != 3400 && firstEnd(2) != 5900);
            AddUntilStep("closed", () => option() == null);
            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("all three restored", () => firstEnd(0) == 1900 && firstEnd(1) == 3400 && firstEnd(2) == 5900);

            double firstEnd(int index) => lineAt(index).Line.Units[0].EndTime;
            RoundedButton? quantize() => Editor.ChildrenOfType<RoundedButton>().SingleOrDefault(b => b.Text.ToString() == "Quantize (Q)");
            RoundedButton? option() => this.ChildrenOfType<RoundedButton>().SingleOrDefault(b => b.Text.ToString().StartsWith("Quantize all", System.StringComparison.Ordinal));
        }

        [Test]
        public void TestARowMenuSelectsItsLineOrActsOnTheWholeSelection()
        {
            AddStep("show the line list", () => compose().LineListSidebar.Expanded.Value = true);

            rightClick("right-click line 2's row", () => rowOf(2).ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("line 2 is selected alone", () => state().SelectedLine.Value == lineAt(2) && state().MultiSelectedLines.Count == 0);
            AddAssert("the playhead did not move", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));

            AddStep("select lines 0 and 1", () =>
            {
                state().SelectLine(lineAt(0));
                state().ToggleLine(lineAt(1));
            });
            rightClick("right-click line 1's row", () => rowOf(1).ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("both lines stay selected", () => state().MultiSelectedLines.SetEquals(new[] { lineAt(0), lineAt(1) }));
            AddAssert("merging is not offered for two lines", () => item("Merge next line").Action.Disabled);

            clickItem("Delete line");

            AddUntilStep("both lines are gone", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(l => l.Line.RawText), () => Is.EqualTo(new[] { "third line" }));
            AddAssert("the playhead did not move", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));
        }

        [Test]
        public void TestAWordMenuActsOnItsWordWhileLinesAreSelected()
        {
            AddStep("select lines 0 and 1", () =>
            {
                state().SelectLine(lineAt(0));
                state().ToggleLine(lineAt(1));
            });
            AddUntilStep("line 1 is active", () => state().ActiveLine.Value == lineAt(1));
            showOnStrip(5500);

            rightClick("right-click third", () => strip().WordBlockOf(lineAt(2), 0).ScreenSpaceDrawQuad.Centre);
            clickItem("Delete");

            AddUntilStep("third is gone, the lines are not", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(l => l.Line.RawText),
                () => Is.EqualTo(new[] { "hello world", "red apple pie", "line" }));
        }

        [Test]
        public void TestARowMenuPastesCopiedLines()
        {
            AddStep("show the line list", () => compose().LineListSidebar.Expanded.Value = true);
            AddStep("nothing copied", () => Editor.Clipboard.Content.Value = string.Empty);

            rightClick("right-click line 0's row", () => rowOf(0).ScreenSpaceDrawQuad.Centre);
            AddUntilStep("nothing to paste", () => menuOpen() && item("Paste line").Action.Disabled);
            clickItem("Copy");

            rightClick("right-click line 2's row", () => rowOf(2).ScreenSpaceDrawQuad.Centre);
            clickItem("Paste line");

            AddUntilStep("line 2 reads as line 0", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(l => l.Line.RawText),
                () => Is.EqualTo(new[] { "hello world", "red apple pie", "hello world" }));
            AddAssert("where line 2 was", () => lineAt(2).Line.StartTime, () => Is.EqualTo(5000));
        }

        [Test]
        public void TestAddLineHereAddsAtTheTimeRightClicked()
        {
            showOnStrip(8000);

            rightClick("right-click past the last line", () => at(8000));
            clickItem("Add line here");

            AddUntilStep("a fourth line", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Count, () => Is.EqualTo(4));
            AddAssert("starting where it was right-clicked", () => lineAt(3).Line.StartTime, () => Is.EqualTo(8000).Within(2));
            AddAssert("the playhead did not move", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));

            showOnStrip(5000);
            rightClick("right-click on line 2's start, under its first word", () => at(5005, 0.95f));

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("no line can be added there", () => item("Add line here").Action.Disabled);
        }

        [Test]
        public void TestPasteWordsHereInsertsIntoTheLineAtTheTimeRightClicked()
        {
            AddStep("copy line 0's hello", () =>
            {
                state().SelectLine(lineAt(0));
                compose().ApplySelection();
                state().SelectUnit(0);
                compose().Copy();
            });
            showOnStrip(4800);

            rightClick("right-click line 1 after pie", () => at(4800));

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("line 1 is active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(1)));

            clickItem("Paste words here");

            AddUntilStep("hello went in after pie", () => lineAt(1).Line.RawText, () => Is.EqualTo("red apple pie hello"));
            AddAssert("at the time right-clicked", () => lineAt(1).Line.Units[3].StartTime, () => Is.EqualTo(4800).Within(2));
            AddAssert("and is selected", () => state().SelectedUnitIndices.SequenceEqual(new[] { 3 }));
            AddAssert("the playhead did not move", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));
        }

        [Test]
        public void TestPasteWordsHereWorksPastTheLastLine()
        {
            AddStep("copy line 0's hello", () =>
            {
                state().SelectLine(lineAt(0));
                compose().ApplySelection();
                state().SelectUnit(0);
                compose().Copy();
            });
            showOnStrip(8000);

            rightClick("right-click past the last line", () => at(8000));
            clickItem("Paste words here");

            AddUntilStep("the last line took hello", () => lineAt(2).Line.RawText, () => Is.EqualTo("third line hello"));
            AddAssert("at the time right-clicked", () => lineAt(2).Line.Units[2].StartTime, () => Is.EqualTo(8000).Within(2));
            AddUntilStep("it is the line shown, with hello selected", () => state().ActiveLine.Value == lineAt(2) && state().SelectedUnitIndices.SequenceEqual(new[] { 2 }));
        }

        [Test]
        public void TestPasteWordsHereTakesCopiedBackingWords()
        {
            AddStep("copy a backing word of line 0", () =>
            {
                Assert.That(TypeBeatEditorOperations.MoveWordsToBacking(EditorBeatmap, lineAt(0), new[] { 0 }), Is.EqualTo(new[] { 0 }));
                state().SelectLine(lineAt(0));
                compose().ApplySelection();
                state().SelectBackingTrack();
                state().ToggleBackingWord(0);
                compose().Copy();
            });
            showOnStrip(4800);

            rightClick("right-click line 1 after pie", () => at(4800));
            clickItem("Paste words here");

            AddUntilStep("line 1 has it as a backing word", () => lineAt(1).Line.BackingVocals.Select(w => w.Text), () => Is.EqualTo(new[] { "hello" }));
            AddAssert("at the time right-clicked", () => lineAt(1).Line.BackingVocals[0].StartTime, () => Is.EqualTo(4800).Within(2));
            AddAssert("the typed words are as they were", () => lineAt(1).Line.RawText, () => Is.EqualTo("red apple pie"));
            AddAssert("and it is selected", () => state().BackingTrackSelected && state().SelectedBackingIndices.SequenceEqual(new[] { 0 }));
            AddAssert("the playhead did not move", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));

            showOnStrip(8000);
            rightClick("right-click past the last line", () => at(8000));
            AddUntilStep("greyed, as there is no line for it", () => menuOpen() && item("Paste words here").Action.Disabled);
        }

        [Test]
        public void TestUnderReviewTheMenusOfferNoEdits()
        {
            AddStep("have a sent flag of their own", () =>
            {
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9100)));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            showOnStrip(2000);

            rightClick("right-click world", () => strip().WordBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("it offers flagging, copying and pasting flags and replaying, nothing else", labels,
                () => Is.EqualTo(new[] { "Flag this word", "Copy flags", "Paste flags", "Replay line" }));
            AddAssert("world is selected", () => state().ActiveLine.Value == lineAt(0) && state().SelectedUnitIndex.Value == 1);

            clickItem("Flag this word");

            AddUntilStep("a new flag opens on it", () => strip().ReviewPopoverAnchor.Popover is ReviewFlagPopover popover && popover.State.Value == Visibility.Visible
                                                         && popover.Target.IsNew && popover.Target.Anchor?.WordText == "world");
            AddStep("close it", () => strip().ReviewPopoverAnchor.Close());

            rightClick("right-click empty space", () => at(2950));
            AddAssert("no menu", () => !menuOpen());

            AddStep("show the line list", () => compose().LineListSidebar.Expanded.Value = true);
            rightClick("right-click line 1's row", () => rowOf(1).ScreenSpaceDrawQuad.Centre);
            AddUntilStep("the menu opens", menuOpen);
            AddAssert("it offers copying alone", labels, () => Is.EqualTo(new[] { "Copy" }));

            AddStep("hide the line list", () => compose().LineListSidebar.Expanded.Value = false);
            AddUntilStep("their flag is on the strip", () => strip().ReviewPinFor(9100) is Drawable pin && pin.IsPresent);
            rightClick("right-click it", () => strip().ReviewPinFor(9100)!.ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("it offers copying and withdrawing", labels, () => Is.EqualTo(new[] { "Copy flag", "Withdraw" }));

            clickItem("Copy flag");
            AddAssert("the flag is on the clipboard", () => ReviewFlagClipboard.TryParse(Editor.Clipboard.Content.Value) != null);

            rightClick("right-click it again", () => strip().ReviewPinFor(9100)!.ScreenSpaceDrawQuad.Centre);
            clickItem("Withdraw");
            AddUntilStep("withdrawn", () => server.RequestsOf<WithdrawMapReviewFlagRequest>().Count(), () => Is.EqualTo(1));
        }

        [Test]
        public void TestTheOwnerHasNoMenuOnAFlag()
        {
            AddStep("be the owner", () =>
            {
                server.List = ReviewTestSetup.OwnerList();
                ReviewSession.Refresh();
            });
            AddUntilStep("read as the owner", () => ReviewSession.IsOwner && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddStep("view the first review", () => ReviewSession.Select(501));
            showOnStrip(2000);

            AddUntilStep("its flag is on the strip", () => strip().ReviewPinFor(9001) is Drawable pin && pin.IsPresent);
            rightClick("right-click it", () => strip().ReviewPinFor(9001)!.ScreenSpaceDrawQuad.Centre);
            AddWaitStep("give a menu time to open", 3);
            AddAssert("no menu", () => !menuOpen());
        }

        [Test]
        public void TestWithdrawIsGreyedForAnUnsentFlag()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("add an unsent flag", () => ReviewSession.AddDraft(ReviewTestSetup.CreateDraft()));
            showOnStrip(2000);

            AddUntilStep("its pin is on the strip", () => ReviewSession.VisibleFlags.SingleOrDefault() is APIMapReviewFlag flag && strip().ReviewPinFor(flag.Key) is Drawable pin
                                                          && pin.IsPresent);
            rightClick("right-click it", () => strip().ReviewPinFor(ReviewSession.VisibleFlags.Single().Key)!.ScreenSpaceDrawQuad.Centre);

            AddUntilStep("the menu opens", menuOpen);
            AddAssert("it cannot be withdrawn", () => item("Withdraw").Action.Disabled && !item("Copy flag").Action.Disabled);
        }

        /// <summary>Hides the line list and centres the strip's view on <paramref name="time"/>, waiting until it shows there.</summary>
        private void showOnStrip(double time)
        {
            AddStep("hide the line list", () => compose().LineListSidebar.Expanded.Value = false);
            AddUntilStep("hidden", () => compose().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 1);
            AddStep($"bring {time} into view", () => state().RequestViewSnap(time));
            AddUntilStep("in view", () => strip().IsLoaded && Math.Abs(strip().PositionOf(time) - strip().DrawWidth / 2) < 1);
        }

        private void rightClick(string description, Func<Vector2> screenSpacePosition)
        {
            AddStep(description, () =>
            {
                InputManager.MoveMouseTo(screenSpacePosition());
                InputManager.Click(MouseButton.Right);
            });
        }

        /// <summary>Clicks a menu item, once it is drawn and not greyed (triggered rather than aimed at, as the menu may still be opening).</summary>
        private void clickItem(string label)
        {
            AddUntilStep($"\"{label}\" can be clicked", () => menuOpen() && drawnItem(label) is DrawableOsuMenuItem drawn && drawn.IsPresent && !drawn.Item.Action.Disabled);
            AddStep($"click \"{label}\"", () => drawnItem(label)!.TriggerClick());
        }

        /// <summary>A point on the strip at <paramref name="time"/>, <paramref name="y"/> of the way down (the main track's middle by default), refused outside its window.</summary>
        private Vector2 at(double time, float y = 0.5f)
        {
            float x = strip().PositionOf(time);

            if (x < 0 || x > strip().DrawWidth)
                throw new InvalidOperationException($"{time} is outside the strip's window.");

            return strip().ToScreenSpace(new Vector2(x, strip().DrawHeight * y));
        }

        private OsuContextMenu contextMenu() => Editor.ChildrenOfType<OsuContextMenu>().Single();

        private bool menuOpen() => contextMenu().State == MenuState.Open;

        private string[] labels() => contextMenu().Items.Where(i => i is not OsuMenuItemSpacer).Select(i => i.Text.Value.ToString()).ToArray();

        private MenuItem item(string label) => contextMenu().Items.Single(i => i.Text.Value.ToString() == label);

        private DrawableOsuMenuItem? drawnItem(string label) => contextMenu().ChildrenOfType<DrawableOsuMenuItem>().SingleOrDefault(d => d.Item.Text.Value.ToString() == label);

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private LyricEditState state() => compose().EditState;

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private IEnumerable<LineListPanel.LineRow> rows() => Editor.ChildrenOfType<LineListPanel.LineRow>();

        private LineListPanel.LineRow rowOf(int index) => rows().Single(r => r.HitObject == lineAt(index));
    }
}
