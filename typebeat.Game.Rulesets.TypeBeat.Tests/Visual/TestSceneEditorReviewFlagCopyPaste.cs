// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Copy flags and Paste flags while a review is placed: the flags on the selected words are copied with their places
    /// among those words, and pasted as new unsent flags from the first selected word on, as one step of Undo.
    /// </summary>
    public partial class TestSceneEditorReviewFlagCopyPaste : EditorTestScene
    {
        private ReviewTestSetup server = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [Resolved]
        private Storage storage { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        /// <summary>
        /// Line 0 "one two three" (where ReviewTestSetup's flags stand), line 1 "four five six" and line 2 "seven". "one",
        /// "two", "four" and "five" each have one subdivision, 200 ms into the word.
        /// </summary>
        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Flag copy and paste";

            addLine(beatmap, 0, 1000, 4000, ("one", 1000, 1900, 1200), ("two", 2000, 2900, 2200), ("three", 3000, 3900, null));
            addLine(beatmap, 1, 4000, 7000, ("four", 4000, 4900, 4200), ("five", 5000, 5900, 5200), ("six", 6000, 6900, null));
            addLine(beatmap, 2, 7000, 9000, ("seven", 7000, 7900, null));

            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, double start, double end, params (string Text, double Start, double End, double? Boundary)[] words)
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
                    Units = words.Select(w => new TimedUnit
                    {
                        Text = w.Text,
                        StartTime = w.Start,
                        EndTime = w.End,
                        SyllableBoundaries = w.Boundary is double b ? new[] { b } : Array.Empty<double>(),
                        Source = TimingSource.Explicit,
                        Confidence = 1,
                    }).ToArray(),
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
            AddStep("hold the playhead before the map, with nothing copied", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(500);
                Editor.Clipboard.Content.Value = string.Empty;
            });
            AddStep("hide the line list", () => compose().LineListSidebar.Expanded.Value = false);
        }

        [Test]
        public void TestTheMenuCopiesTheSelectedWordsFlagsAndPastesThemAsOneStep()
        {
            startPlacingWithFlags();

            AddStep("select line 0's \"one\"", () =>
            {
                state().SelectLine(lineAt(0));
                compose().ApplySelection();
                state().SelectUnit(0);
            });
            showOnStrip(2000);
            AddStep("ctrl-click \"two\" on the strip", () =>
            {
                InputManager.MoveMouseTo(strip().WordBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre);
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddAssert("both are selected", () => state().SelectedUnitIndices.OrderBy(i => i), () => Is.EqualTo(new[] { 0, 1 }));
            AddAssert("and nothing was opened to be flagged", () => !strip().ReviewPopoverAnchor.IsOpen);

            rightClick("right-click \"one\"", () => strip().WordBlockOf(lineAt(0), 0).ScreenSpaceDrawQuad.Centre);
            AddUntilStep("the menu opens", menuOpen);
            AddAssert("it offers copying and pasting flags", labels, () => Is.EqualTo(new[] { "Flag this word", "Copy flags", "Paste flags", "Replay line" }));
            AddAssert("the selection is kept", () => state().SelectedUnitIndices.OrderBy(i => i), () => Is.EqualTo(new[] { 0, 1 }));
            AddAssert("with no flags copied, nothing to paste", () => item("Paste flags").Action.Disabled);

            clickItem("Copy flags");
            AddAssert("the four flags on the two words are copied, not the one on \"three\"", () =>
                ReviewFlagClipboard.TryParseFlags(Editor.Clipboard.Content.Value)?.Flags.Select(f => (f.Word, f.Part, f.Kind)),
                () => Is.EqualTo(new[]
                {
                    (0, MapReviewWire.PART_START, MapReviewWire.KIND_EARLY),
                    (0, MapReviewWire.PART_WHOLE, MapReviewWire.KIND_SUBDIVISIONS),
                    (1, MapReviewWire.PART_BOUNDARY, MapReviewWire.KIND_LATE),
                    (1, MapReviewWire.PART_WHOLE, MapReviewWire.KIND_OTHER),
                }));

            AddStep("select line 1's words", () =>
            {
                state().SelectLine(lineAt(1));
                compose().ApplySelection();
                state().SelectUnitRange(0, 2);
            });
            showOnStrip(5000);
            rightClick("right-click \"five\"", () => strip().WordBlockOf(lineAt(1), 1).ScreenSpaceDrawQuad.Centre);
            AddUntilStep("the menu opens", menuOpen);
            AddAssert("its words carry no flags to copy", () => item("Copy flags").Action.Disabled);

            clickItem("Paste flags");
            assertPastedOnLineOne();
            AddAssert("the clipboard still holds the flags", () => ReviewFlagClipboard.TryParseFlags(Editor.Clipboard.Content.Value)?.Flags.Count, () => Is.EqualTo(4));

            AddStep("press ctrl+z once", () => pressControl(Key.Z));
            AddUntilStep("the whole paste is taken back", () => unsentOn(1), () => Is.Empty);
            AddAssert("the flags it was copied from stay", () => ReviewSession.UnsentCount, () => Is.EqualTo(5));

            AddStep("press ctrl+y once", () => pressControl(Key.Y));
            assertPastedOnLineOne();
        }

        [Test]
        public void TestTheKeysCopyAndPasteFlagsAndWhatHasNoWordIsLeftOut()
        {
            startPlacingWithFlags();

            AddStep("select line 0's \"one\" and \"two\"", () =>
            {
                state().SelectLine(lineAt(0));
                compose().ApplySelection();
                state().SelectUnitRange(0, 1);
            });
            AddStep("put the pointer away from the strip", () => InputManager.MoveMouseTo(Editor.ScreenSpaceDrawQuad.TopLeft + new Vector2(20, 120)));
            AddStep("press ctrl+c", () => pressControl(Key.C));
            AddAssert("the flags are copied", () => ReviewFlagClipboard.TryParseFlags(Editor.Clipboard.Content.Value)?.Flags.Count, () => Is.EqualTo(4));

            AddStep("select line 2's \"seven\"", () =>
            {
                state().SelectLine(lineAt(2));
                compose().ApplySelection();
                state().SelectUnit(0);
            });
            AddStep("press ctrl+v", () => pressControl(Key.V));

            AddUntilStep("the first word's flags land on \"seven\"; the second word's have no word to go on", () => unsentOn(2).Select(f => (f.WordText, f.Part, f.Kind)),
                () => Is.EqualTo(new[]
                {
                    ("seven", MapReviewWire.PART_START, MapReviewWire.KIND_EARLY),
                    ("seven", MapReviewWire.PART_WHOLE, MapReviewWire.KIND_SUBDIVISIONS),
                }));
            AddAssert("the time keeps its distance from the start", () => unsentOn(2)[0].TargetMs, () => Is.EqualTo(7100));

            AddStep("press ctrl+z once", () => pressControl(Key.Z));
            AddUntilStep("the paste is taken back", () => unsentOn(2), () => Is.Empty);
            AddAssert("the flags it was copied from stay", () => ReviewSession.UnsentCount, () => Is.EqualTo(5));
        }

        [Test]
        public void TestTheEditMenusCopyAndPasteAreCopyFlagsAndPasteFlagsWhilePlacing()
        {
            startPlacingWithFlags();

            AddAssert("Copy and Paste read Copy flags and Paste flags", editLabels, () => Is.EqualTo(new[]
            {
                CommonStrings.Undo.ToString(), CommonStrings.Redo.ToString(), "Copy flags", "Paste flags", "Paste timings",
                CommonStrings.Clone.ToString(),
            }));
            AddAssert("with no flags copied, nothing to paste", () => editItem("Paste flags").Action.Disabled);

            AddStep("select line 0's \"one\" and \"two\"", () =>
            {
                state().SelectLine(lineAt(0));
                compose().ApplySelection();
                state().SelectUnitRange(0, 1);
            });
            AddUntilStep("Copy flags is on", () => !editItem("Copy flags").Action.Disabled);
            invokeEditItem("Copy flags");
            AddAssert("the four flags on the two words are copied, not the words", () => ReviewFlagClipboard.TryParseFlags(Editor.Clipboard.Content.Value)?.Flags.Count,
                () => Is.EqualTo(4));

            AddStep("select line 1's words", () =>
            {
                state().SelectLine(lineAt(1));
                compose().ApplySelection();
                state().SelectUnitRange(0, 2);
            });
            AddUntilStep("its words carry no flags to copy, and the copied ones can be pasted",
                () => editItem("Copy flags").Action.Disabled && !editItem("Paste flags").Action.Disabled);
            AddAssert("Clone and Paste timings stay off", () => new[] { CommonStrings.Clone.ToString(), "Paste timings" }
                .All(label => editItem(label).Action.Disabled));

            invokeEditItem("Paste flags");
            assertPastedOnLineOne();
            AddAssert("the map is unchanged", () => lineAt(1).Line.RawText, () => Is.EqualTo("four five six"));

            AddStep("press ctrl+z once", () => pressControl(Key.Z));
            AddUntilStep("the whole paste is taken back", () => unsentOn(1), () => Is.Empty);
            AddAssert("the flags it was copied from stay", () => ReviewSession.UnsentCount, () => Is.EqualTo(5));
        }

        /// <summary>One flag copied from its popover, pasted onto another word: its time keeps its distance from the flagged spot.</summary>
        [Test]
        public void TestOneCopiedFlagsTimeIsMeasuredFromItsSpot()
        {
            AddAssert("moved with the spot", () =>
            {
                var copied = new APIMapReviewFlag { Kind = MapReviewWire.KIND_EARLY, Severity = MapReviewWire.SEVERITY_MUST_FIX, AnchorMs = 1000, TargetMs = 1100 };
                var lines = TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();
                var pasted = ReviewFlagClipboard.TryParseFlags(ReviewFlagClipboard.Serialize(copied))!.Flags.Single().PlaceOn(lines, 1, 0)!;

                return pasted.AnchorMs != 1000 ? pasted.TargetMs - pasted.AnchorMs : null;
            }, () => Is.EqualTo(100));
        }

        [Test]
        public void TestOutsideReviewTheMenuAndKeysAreUnchanged()
        {
            AddStep("put copied flags on the clipboard", () =>
            {
                var flags = new ReviewFlagClipboard.FlagsPayload();
                flags.Flags.Add(ReviewFlagClipboard.PlacedFlag.Of(new APIMapReviewFlag { Kind = MapReviewWire.KIND_EARLY, Severity = MapReviewWire.SEVERITY_MUST_FIX }, 0,
                    ReviewFlagPart.Whole, -1, null));
                Editor.Clipboard.Content.Value = ReviewFlagClipboard.Serialize(flags);
            });
            AddStep("select line 1's \"four\"", () =>
            {
                state().SelectLine(lineAt(1));
                compose().ApplySelection();
                state().SelectUnit(0);
            });
            showOnStrip(5000);

            AddAssert("the Edit menu reads Copy and Paste line", () => editLabels().Contains(CommonStrings.Copy.ToString()) && editLabels().Contains("Paste line")
                                                                       && !editLabels().Any(l => l.Contains("flag")));
            AddAssert("with only flags copied, Paste line has nothing to paste", () => editItem("Paste line").Action.Disabled);

            rightClick("right-click \"four\"", () => strip().WordBlockOf(lineAt(1), 0).ScreenSpaceDrawQuad.Centre);
            AddUntilStep("the menu opens", menuOpen);
            AddAssert("it is the word menu, with Copy and no flags", () => labels().Contains("Copy") && labels().Contains("Delete") && !labels().Any(l => l.Contains("flag")));
            AddStep("close it", () => InputManager.Key(Key.Escape));

            AddStep("put the pointer away from the strip", () => InputManager.MoveMouseTo(Editor.ScreenSpaceDrawQuad.TopLeft + new Vector2(20, 120)));
            AddStep("press ctrl+v", () => pressControl(Key.V));
            AddAssert("the map is unchanged", () => lineAt(1).Line.RawText, () => Is.EqualTo("four five six"));
            AddAssert("no flag is placed", () => ReviewSession.UnsentCount, () => Is.Zero);

            AddStep("press ctrl+c", () => pressControl(Key.C));
            AddAssert("the word is copied, as always", () => LyricTimingClipboard.TryParse(Editor.Clipboard.Content.Value).units?.Units.Single().Text, () => Is.EqualTo("four"));

            AddStep("empty the clipboard", () => Editor.Clipboard.Content.Value = string.Empty);
            invokeEditItem(CommonStrings.Copy.ToString());
            AddAssert("Edit > Copy copies the word too", () => LyricTimingClipboard.TryParse(Editor.Clipboard.Content.Value).units?.Units.Single().Text, () => Is.EqualTo("four"));

            AddStep("select line 2's \"seven\", the playhead past it", () =>
            {
                state().SelectLine(lineAt(2));
                compose().ApplySelection();
                state().SelectUnit(0);
                EditorClock.Seek(8000);
            });
            AddUntilStep("with a word copied it reads Paste words, and is on", () => !editItem("Paste words").Action.Disabled);
            invokeEditItem("Paste words");
            AddUntilStep("Edit > Paste words puts the word down at the playhead", () => lineAt(2).Line.RawText, () => Is.EqualTo("seven four"));
            AddAssert("still no flag is placed", () => ReviewSession.UnsentCount, () => Is.Zero);
        }

        /// <summary>
        /// Starts placing and keeps five unsent flags on line 0: on "one" a too early on its start (should be at 1100) and a
        /// split suggestion "o|ne"; on "two" a too late on its subdivision (should be at 2150) and a note; on "three" a too
        /// early on its end.
        /// </summary>
        private void startPlacingWithFlags()
        {
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("keep five unsent flags on line 0", () =>
            {
                ReviewSession.AddDraft(flag(0, ReviewFlagPart.Start, -1, MapReviewWire.KIND_EARLY, MapReviewWire.SEVERITY_MUST_FIX, f => f.TargetMs = 1100));
                ReviewSession.AddDraft(flag(0, ReviewFlagPart.Whole, -1, MapReviewWire.KIND_SUBDIVISIONS, MapReviewWire.SEVERITY_SUGGESTION, f => f.TargetSplit = "o|ne"));
                ReviewSession.AddDraft(flag(1, ReviewFlagPart.Boundary, 0, MapReviewWire.KIND_LATE, MapReviewWire.SEVERITY_MUST_FIX, f => f.TargetMs = 2150));
                ReviewSession.AddDraft(flag(1, ReviewFlagPart.Whole, -1, MapReviewWire.KIND_OTHER, MapReviewWire.SEVERITY_SUGGESTION, f => f.Text = "check this"));
                ReviewSession.AddDraft(flag(2, ReviewFlagPart.End, -1, MapReviewWire.KIND_EARLY, MapReviewWire.SEVERITY_SUGGESTION, f => f.TargetMs = 3950));
            });
            AddAssert("all five kept", () => ReviewSession.UnsentCount, () => Is.EqualTo(5));
        }

        private APIMapReviewFlag flag(int unitIndex, ReviewFlagPart part, int boundaryIndex, string kind, string severity, Action<APIMapReviewFlag> detail)
        {
            var flag = ReviewAnchors.CaptureWord(lyricLines(), 0, unitIndex, part, boundaryIndex);
            flag.Kind = kind;
            flag.Severity = severity;
            detail(flag);
            return flag;
        }

        /// <summary>The four copied flags as they land from line 1's "four" on, each at its place with what fits there.</summary>
        private void assertPastedOnLineOne()
        {
            AddUntilStep("four new unsent flags on line 1", () => unsentOn(1).Count, () => Is.EqualTo(4));
            AddAssert("a too early on the start of \"four\", its time as far from the start", () => unsentOn(1)[0] is var f
                                                                                                && f.WordText == "four" && f.Part == MapReviewWire.PART_START
                                                                                                && f.Kind == MapReviewWire.KIND_EARLY
                                                                                                && f.Severity == MapReviewWire.SEVERITY_MUST_FIX
                                                                                                && f.TargetMs == 4100);
            AddAssert("a split suggestion on \"four\", without the split, which is not one of \"four\"", () => unsentOn(1)[1] is var f
                && f.WordText == "four" && f.Part == MapReviewWire.PART_WHOLE && f.Kind == MapReviewWire.KIND_SUBDIVISIONS && f.Severity == MapReviewWire.SEVERITY_SUGGESTION
                && f.TargetSplit == null);
            AddAssert("a too late on the subdivision of \"five\", its time as far from the subdivision", () => unsentOn(1)[2] is var f
                && f.WordText == "five" && f.Part == MapReviewWire.PART_BOUNDARY && f.BoundaryIndex == 0 && f.Kind == MapReviewWire.KIND_LATE
                && f.Severity == MapReviewWire.SEVERITY_MUST_FIX && f.TargetMs == 5150);
            AddAssert("the note on \"five\"", () => unsentOn(1)[3] is var f
                                                  && f.WordText == "five" && f.Part == MapReviewWire.PART_WHOLE && f.Kind == MapReviewWire.KIND_OTHER
                                                  && f.Text == "check this");
        }

        private List<APIMapReviewFlag> unsentOn(int lineIndex) => ReviewSession.VisibleFlags.Where(f => f.IsDraft && f.LineIndex == lineIndex).ToList();

        private void pressControl(Key key)
        {
            InputManager.PressKey(Key.ControlLeft);
            InputManager.Key(key);
            InputManager.ReleaseKey(Key.ControlLeft);
        }

        /// <summary>Centres the strip's view on <paramref name="time"/>, waiting until it shows there.</summary>
        private void showOnStrip(double time)
        {
            AddUntilStep("line list hidden", () => compose().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 1);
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

        private IEnumerable<MenuItem> editMenu() => Editor.ChildrenOfType<EditorMenuBar>().Single().Items.Single(i => i.Text.Value.ToString() == CommonStrings.MenuBarEdit.ToString()).Items;

        private string[] editLabels() => editMenu().Where(i => i is not OsuMenuItemSpacer).Select(i => i.Text.Value.ToString()).ToArray();

        private MenuItem editItem(string label) => editMenu().Single(i => i.Text.Value.ToString() == label);

        /// <summary>Runs an Edit menu item as a click on it would (once it is on).</summary>
        private void invokeEditItem(string label) => AddStep($"Edit > {label}", () =>
        {
            Assert.That(editItem(label).Action.Disabled, Is.False);
            editItem(label).Action.Value?.Invoke();
        });

        private OsuContextMenu contextMenu() => Editor.ChildrenOfType<OsuContextMenu>().Single();

        private bool menuOpen() => contextMenu().State == MenuState.Open;

        private string[] labels() => contextMenu().Items.Where(i => i is not OsuMenuItemSpacer).Select(i => i.Text.Value.ToString()).ToArray();

        private MenuItem item(string label) => contextMenu().Items.Single(i => i.Text.Value.ToString() == label);

        private DrawableOsuMenuItem? drawnItem(string label) => contextMenu().ChildrenOfType<DrawableOsuMenuItem>().SingleOrDefault(d => d.Item.Text.Value.ToString() == label);

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private LyricEditState state() => compose().EditState;

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private List<LyricLine> lyricLines() => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();
    }
}
