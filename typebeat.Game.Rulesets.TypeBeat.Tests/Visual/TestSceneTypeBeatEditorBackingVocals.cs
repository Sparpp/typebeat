// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The editor's BACKING VOCAL lane (backlog 445): a second track across the top of the word strip,
    /// the main word blocks squeezed into the bottom of it to make room; a block per backing word,
    /// placed by when it is sung and dragged like a word; a draggable anchor below each block for where
    /// it pops up across the line, joined to the block's bottom-centre by a dotted line; and the line
    /// row's backing field that types them in.
    /// </summary>
    public partial class TestSceneTypeBeatEditorBackingVocals : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Backing";

            addLine(beatmap, 0, 1000, 5000, new[] { ("i", 1000.0, 1400.0), ("wanna", 1400.0, 2200.0), ("let", 2200.0, 2800.0), ("my", 2800.0, 3400.0), ("hair", 3400.0, 4600.0) },
                new BackingVocal("down", 3000, 3600), new BackingVocal("down", 3800, 4400));
            addLine(beatmap, 1, 5000, 8000, new[] { ("down", 5000.0, 7000.0) });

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
                    Units = words.Select(w => new TimedUnit { Text = w.Text, StartTime = w.Start, EndTime = w.End, Source = TimingSource.Explicit }).ToArray(),
                    BackingVocals = backing,
                },
            });
        }

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private LyricEditState state() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private void showLineOne()
        {
            AddUntilStep("strip built", () => Editor.ChildrenOfType<LyricTimeline>().SingleOrDefault() is LyricTimeline s && s.IsLoaded
                                                && s.DrawnBandEndTime(lineAt(0)) != null && s.BackingBlockCount(lineAt(0)) == 2);
            AddStep("select line 1 and bring it into view", () =>
            {
                state().SelectedLine.Value = lineAt(0);
                EditorClock.Seek(3000);
            });
            AddUntilStep("line 1 in view", () => Math.Abs(strip().TimeAt(strip().DrawWidth / 2) - 3000) < 200);

            // The line list sidebar overlays the left of the strip while it is open; out of the way, so
            // a press near a line's start lands on the strip.
            AddStep("collapse the line list", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().LineListSidebar.Expanded.Value = false);
            AddUntilStep("collapsed", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 1);
            AddAssert("line 1's start is on screen", () => strip().PositionOf(1000) > 20);
        }

        [Test]
        public void TestTheLaneSitsAboveTheSqueezedMainTrack()
        {
            showLineOne();

            AddAssert("the word blocks are 80% as tall as before", () =>
            {
                var strip = this.strip().ScreenSpaceDrawQuad;
                var word = this.strip().WordBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad;
                return Math.Abs(word.Height - strip.Height * 0.55f * LyricTimeline.MAIN_TRACK_HEIGHT) < 1;
            });

            AddAssert("and centred in the middle of the strip", () =>
            {
                var strip = this.strip().ScreenSpaceDrawQuad;
                var word = this.strip().WordBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad;
                return Math.Abs(word.Centre.Y - strip.Centre.Y) < 1;
            });

            AddAssert("the backing blocks and anchors sit above them", () =>
            {
                float wordTop = strip().WordBlockOf(lineAt(0), 0).ScreenSpaceDrawQuad.TopLeft.Y;
                return Enumerable.Range(0, 2).All(i => strip().BackingBlockOf(lineAt(0), i).ScreenSpaceDrawQuad.BottomLeft.Y < wordTop
                                                       && strip().BackingAnchorOf(lineAt(0), i).ScreenSpaceDrawQuad.BottomLeft.Y < wordTop);
            });

            AddAssert("each block is placed by when it is sung", () =>
            {
                var block = strip().BackingBlockOf(lineAt(0), 0);
                return Math.Abs(strip().TimeAt(strip().ToLocalSpace(block.ScreenSpaceDrawQuad.TopLeft).X) - 3000) < 5
                       && Math.Abs(strip().TimeAt(strip().ToLocalSpace(block.ScreenSpaceDrawQuad.TopRight).X) - 3600) < 5;
            });

            // Unplaced anchors spread across the line's own lyric width, between its hollow edge rings
            // (backlog 509): a quarter and three quarters of the way from one ring to the other.
            AddUntilStep("the anchors spread evenly across the line's width by default", () =>
            {
                if (strip().BackingLineEdges(lineAt(0)) is not { } edges)
                    return false;

                double band(double fraction) => 1000 + fraction * 4000; // the line's band is [1000, 5000]
                double at(int i) => strip().TimeAt(strip().ToLocalSpace(strip().BackingAnchorOf(lineAt(0), i).ScreenSpaceDrawQuad.Centre).X);
                double span = edges.End - edges.Start;

                return Math.Abs(at(0) - band(edges.Start + span / 4)) < 5 && Math.Abs(at(1) - band(edges.Start + span * 3 / 4)) < 5;
            });

            AddAssert("a dotted line joins each block's bottom-centre to its anchor", () => Enumerable.Range(0, 2).All(i =>
            {
                var (blockEnd, anchorEnd) = strip().BackingConnectorEnds(lineAt(0), i);
                var block = strip().BackingBlockOf(lineAt(0), i).ScreenSpaceDrawQuad;
                var anchor = strip().BackingAnchorOf(lineAt(0), i).ScreenSpaceDrawQuad;
                var bottomCentre = (block.BottomLeft + block.BottomRight) / 2;
                return Vector2.Distance(blockEnd, bottomCentre) < 1.5f
                       && Math.Abs(anchorEnd.X - anchor.Centre.X) < 1.5f
                       && anchorEnd.Y < anchor.Centre.Y && anchorEnd.Y > anchor.TopLeft.Y - 1;
            }));

            AddAssert("the line boundaries run through both tracks", () => strip().BoundaryHandles.All(handle =>
                Math.Abs(handle.ScreenSpaceDrawQuad.Height - strip().ScreenSpaceDrawQuad.Height) < 1));
        }

        [Test]
        public void TestTheLineEdgesMarkWhereTheLyricEndsInGameplay()
        {
            AddUntilStep("the line is measured", () => strip().BackingLineEdges(lineAt(0)) != null);

            AddAssert("a short line's edges sit inside the stage, either side of its middle", () =>
            {
                var (start, end) = strip().BackingLineEdges(lineAt(0))!.Value;
                return start > 0 && start < 0.5 && Math.Abs(start + end - 1) < 1e-6;
            });

            AddUntilStep("two hollow rings on the anchor row, at those edges", () =>
            {
                var bounds = strip().BackingLineBoundsOf(lineAt(0));
                var (start, end) = strip().BackingLineEdges(lineAt(0))!.Value;
                float at(int i) => strip().ToLocalSpace(bounds[i].ScreenSpaceDrawQuad.Centre).X;
                float expected(double fraction) => strip().PositionOf(1000) + (float)fraction * (strip().PositionOf(5000) - strip().PositionOf(1000));

                return bounds.Count == 2 && bounds.All(b => b.Alpha > 0)
                                         && Math.Abs(at(0) - expected(start)) < 1 && Math.Abs(at(1) - expected(end)) < 1;
            });

            AddAssert("a line without backing vocals has none", () => strip().BackingLineBoundsOf(lineAt(1)).Count == 0);
        }

        [Test]
        public void TestDraggingAnAnchorPlacesItAndDoubleClickPutsItBack()
        {
            showLineOne();

            float lineStart = 0;

            AddStep("settle on the second anchor", () =>
            {
                InputManager.MoveMouseTo(strip().BackingAnchorOf(lineAt(0), 1));
                lineStart = strip().ToScreenSpace(new Vector2(strip().PositionOf(1000), 0)).X;
            });
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start the drag", () => InputManager.MoveMouseTo(strip().BackingAnchorOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre - new Vector2(40, 0)));

            // While it is dragged, gameplay takes the editor's place, and the drag carries on against the strip as it was.
            AddUntilStep("gameplay is up in the editor's place", () => Editor.PreviewShown && Editor.ChildrenOfType<BackingVocalPreview>().Single().Display != null);
            AddStep("drag it past the line's left end", () => InputManager.MoveMouseTo(new Vector2(lineStart - 30, InputManager.CurrentState.Mouse.Position.Y)));
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("the editor is back", () => !Editor.PreviewShown && Editor.EditorContent.Alpha == 1);

            AddAssert("the word now pops up at the very start of the line", () => lineAt(0).Line.BackingVocals[1].Anchor == 0);
            AddAssert("its time is unchanged", () => lineAt(0).Line.BackingVocals[1].StartTime == 3800);
            AddAssert("and the other anchor is untouched", () => lineAt(0).Line.BackingVocals[0].Anchor == null);
            AddUntilStep("drawn on the line's boundary", () => Math.Abs(strip().ToLocalSpace(strip().BackingAnchorOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre).X - strip().PositionOf(1000)) < 1);

            // Sitting on the boundary, it is still the anchor a press there takes, not the boundary.
            AddStep("double-click it", () =>
            {
                InputManager.MoveMouseTo(strip().BackingAnchorOf(lineAt(0), 1));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("it is back on its default place", () => lineAt(0).Line.BackingVocals[1].Anchor == null);
            AddAssert("and the line's start never moved", () => lineAt(0).Line.StartTime == 1000);
        }

        /// <summary>
        /// Dragging an anchor puts gameplay in the editor's place, at the moment its word pops up, with song select's background
        /// reveal: the word follows the mouse there, and letting go brings the editor back.
        /// </summary>
        [Test]
        public void TestDraggingAnAnchorShowsGameplayInTheEditorsPlace()
        {
            BackingVocalPreview preview = null!;
            float wordX = 0;

            showLineOne();

            AddStep("settle on the second anchor", () => InputManager.MoveMouseTo(strip().BackingAnchorOf(lineAt(0), 1)));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddAssert("a press alone leaves the editor", () => !Editor.PreviewShown);
            AddStep("start the drag", () => InputManager.MoveMouseTo(InputManager.CurrentState.Mouse.Position - new Vector2(30, 0)));

            AddUntilStep("gameplay is up in the editor's place", () => Editor.PreviewShown && (preview = Editor.ChildrenOfType<BackingVocalPreview>().Single()).Display != null);
            AddUntilStep("and the editor has gone", () => Editor.EditorContent.Alpha == 0);
            AddAssert("at the moment the word has popped up", () => preview.Moment, () => Is.EqualTo(3800 + LyricLineDisplay.BACKING_POP_DURATION_MS));
            AddUntilStep("its line shows both its words", () => preview.Display!.BackingVocalText(0).Alpha == 1 && preview.Display!.BackingVocalText(1).Alpha == 1);
            AddUntilStep("settled in place", () => preview.Scale == Vector2.One && preview.Alpha == 1 && preview.Width == 1);

            AddStep("note where the word is", () => wordX = preview.Display!.BackingVocalText(1).ScreenSpaceDrawQuad.Centre.X);
            AddStep("drag right", () => InputManager.MoveMouseTo(InputManager.CurrentState.Mouse.Position + new Vector2(60, 0)));
            AddUntilStep("the word moves right with it", () => preview.Display!.BackingVocalText(1).ScreenSpaceDrawQuad.Centre.X > wordX + 5);
            AddUntilStep("to the place now stored", () => preview.Display!.BackingStageFractionAt(preview.Display!.BackingVocalText(1).ScreenSpaceDrawQuad.Centre),
                () => Is.EqualTo(lineAt(0).Line.BackingVocals[1].Anchor).Within(0.002));
            AddAssert("the other word stays where it was", () => lineAt(0).Line.BackingVocals[0].Anchor == null);

            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("the editor comes back", () => !Editor.PreviewShown && Editor.EditorContent.Alpha == 1 && Editor.EditorContent.Scale == Vector2.One);
            AddUntilStep("and the preview is gone", () => !Editor.ChildrenOfType<BackingVocalPreview>().Any());

            AddStep("double-click the anchor", () =>
            {
                InputManager.MoveMouseTo(strip().BackingAnchorOf(lineAt(0), 1));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is back on its default place", () => lineAt(0).Line.BackingVocals[1].Anchor == null);
            AddAssert("with no gameplay shown for a click", () => !Editor.PreviewShown);
        }

        [Test]
        public void TestDraggingABackingBlockRetimesOnlyItsWord()
        {
            double[] typed = null!;

            showLineOne();
            AddStep("remember the typed words", () => typed = lineAt(0).Line.Units.Select(u => u.StartTime).ToArray());

            AddStep("settle on the first block", () => InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 0)));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start the drag", () => InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 0).ScreenSpaceDrawQuad.Centre - new Vector2(40, 0)));
            AddStep("drag it half a second earlier", () =>
            {
                var block = strip().BackingBlockOf(lineAt(0), 0).ScreenSpaceDrawQuad;
                float dx = strip().ToScreenSpace(new Vector2(strip().PositionOf(2500), 0)).X - strip().ToScreenSpace(new Vector2(strip().PositionOf(3000), 0)).X;
                InputManager.MoveMouseTo(new Vector2(block.Centre.X + dx + 40, block.Centre.Y));
            });
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            AddAssert("the backing word moved earlier", () => lineAt(0).Line.BackingVocals[0].StartTime < 2900);
            AddAssert("keeping its length", () => Math.Abs(lineAt(0).Line.BackingVocals[0].EndTime - lineAt(0).Line.BackingVocals[0].StartTime - 600) < 1);
            AddAssert("no typed word moved", () => lineAt(0).Line.Units.Select(u => u.StartTime).SequenceEqual(typed));
        }

        [Test]
        public void TestClickingATrackPicksItAndDimsTheOther()
        {
            showLineOne();

            AddAssert("the main track is picked to begin with, the lane dimmed", () =>
                !state().BackingTrackSelected && strip().MainTrackAlpha == 1 && strip().BackingLaneAlpha == LyricTimeline.UNSELECTED_TRACK_ALPHA);

            AddStep("click the empty backing lane", () => InputManager.MoveMouseTo(laneSpaceAt(1500)));
            AddStep("click", () => InputManager.Click(MouseButton.Left));

            AddUntilStep("the backing track is picked", () => state().BackingTrackSelected && state().SelectedBackingIndex.Value == -1);
            AddUntilStep("and the main track is the dimmed one", () =>
                strip().BackingLaneAlpha == 1 && strip().MainTrackAlpha == LyricTimeline.UNSELECTED_TRACK_ALPHA);
            AddAssert("the lane is lit and the main track shaded, so even an empty lane shows it is picked", () => strip().BackingLaneLit);
            AddAssert("the typed-word actions grey out", () => !panelButton("subdivide (D)").Enabled.Value && !panelButton("insert pause (P)").Enabled.Value);

            AddStep("click a backing block", () =>
            {
                InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 1));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("that backing word is selected", () => state().SelectedBackingIndex.Value == 1);

            AddStep("click a word block", () =>
            {
                InputManager.MoveMouseTo(strip().WordBlockOf(lineAt(0), 2));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("back on the main track", () => !state().BackingTrackSelected && state().SelectedUnitIndex.Value == 2 && state().SelectedBackingIndex.Value == -1);
            AddUntilStep("with the lane dimmed again", () => strip().BackingLaneAlpha == LyricTimeline.UNSELECTED_TRACK_ALPHA);
            AddAssert("and shaded", () => !strip().BackingLaneLit);
        }

        [Test]
        public void TestAddWordAndRemoveWordWorkOnThePickedTrack()
        {
            int words = 0;

            showLineOne();
            AddStep("remember the typed words", () => words = lineAt(0).Line.Units.Count);

            AddStep("pick the backing lane at 1500", () =>
            {
                InputManager.MoveMouseTo(laneSpaceAt(1500));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("backing track picked", () => state().BackingTrackSelected);
            AddUntilStep("with no word selected there is none to remove", () => !panelButton("remove word").Enabled.Value);

            AddStep("add word", () => clickPanelButton("add word"));
            AddUntilStep("a backing word lands at the playhead", () => lineAt(0).Line.BackingVocals.Count == 3
                                                                 && lineAt(0).Line.BackingVocals[0].Text == TypeBeatEditorOperations.NEW_WORD_TEXT
                                                                 && Math.Abs(lineAt(0).Line.BackingVocals[0].StartTime - EditorClock.CurrentTime) < 1);
            AddAssert("selected, and no typed word was added", () => state().SelectedBackingIndex.Value == 0 && lineAt(0).Line.Units.Count == words);
            AddUntilStep("the strip draws it", () => strip().BackingBlockCount(lineAt(0)) == 3);

            AddUntilStep("which can be removed", () => panelButton("remove word").Enabled.Value);
            AddStep("remove word", () => clickPanelButton("remove word"));
            AddUntilStep("the selected backing word goes", () => lineAt(0).Line.BackingVocals.Select(w => w.Text).SequenceEqual(new[] { "down", "down" }));
            AddAssert("still no typed word touched", () => lineAt(0).Line.Units.Count == words);

            AddStep("select the second backing word and press Delete", () =>
            {
                state().SelectBackingWord(1);
                InputManager.Key(Key.Delete);
            });
            AddUntilStep("Delete removes it", () => lineAt(0).Line.BackingVocals.Count == 1);
            AddAssert("the line is still there", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Count == 2);
        }

        [Test]
        public void TestTheLineListShowsAndEditsBackingVocalsInBrackets()
        {
            AddUntilStep("strip built", () => Editor.ChildrenOfType<LyricTimeline>().SingleOrDefault()?.IsLoaded == true);

            AddUntilStep("a line with backing vocals ends with them in brackets", () => row(0).TextBox.Text == "i wanna let my hair (down down)");
            AddUntilStep("a line without any shows no brackets", () => row(1).TextBox.Text == "down");

            AddStep("click into line 2's text", () =>
            {
                InputManager.MoveMouseTo(row(1).TextBox);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("focused", () => row(1).TextBox.HasFocus);
            AddStep("type backing vocals after it", () => row(1).TextBox.Text = "down (hey  ho)");
            AddStep("commit", () => InputManager.Key(Key.Enter));

            AddUntilStep("they are line 2's backing vocals", () => lineAt(1).Line.BackingVocals.Select(w => w.Text).SequenceEqual(new[] { "hey", "ho" }));
            AddAssert("and the typed line is untouched", () => lineAt(1).Line.RawText == "down" && lineAt(1).Line.Units.Count == 1);
            AddUntilStep("the row shows them as stored", () => row(1).TextBox.Text == "down (hey ho)");

            AddStep("click into line 1's text", () =>
            {
                InputManager.MoveMouseTo(row(0).TextBox);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("focused", () => row(0).TextBox.HasFocus);
            AddStep("retype the lyric and drop the brackets", () => row(0).TextBox.Text = "i wanna let my hair loose");
            AddStep("commit", () => InputManager.Key(Key.Enter));

            AddUntilStep("the lyric took the edit", () => lineAt(0).Line.RawText == "i wanna let my hair loose");
            AddAssert("and its backing vocals are gone", () => lineAt(0).Line.BackingVocals.Count == 0);
            AddUntilStep("so are the brackets", () => row(0).TextBox.Text == "i wanna let my hair loose");
        }

        private LineListPanel.LineRow row(int index) => Editor.ChildrenOfType<LineListPanel.LineRow>().Single(r => r.HitObject == lineAt(index));

        private typebeat.Game.Graphics.UserInterfaceV2.RoundedButton panelButton(string text)
            => Editor.ChildrenOfType<ActiveLineDetailPanel>().Single()
                     .ChildrenOfType<typebeat.Game.Graphics.UserInterfaceV2.RoundedButton>().Single(b => b.Text.ToString() == text);

        private void clickPanelButton(string text)
        {
            InputManager.MoveMouseTo(panelButton(text));
            InputManager.Click(MouseButton.Left);
        }

        /// <summary>A screen-space point in the backing lane's empty space at <paramref name="time"/>, below the blocks (pick a time away from the anchors).</summary>
        private Vector2 laneSpaceAt(double time)
        {
            var quad = strip().ScreenSpaceDrawQuad;
            float x = strip().ToScreenSpace(new Vector2(strip().PositionOf(time), 0)).X;
            return new Vector2(x, quad.TopLeft.Y + quad.Height * LyricTimeline.BACKING_LANE_HEIGHT * 0.75f);
        }

        [Test]
        public void TestBackingWordsMultiSelectLikeWords()
        {
            showLineOne();

            AddStep("click the first backing block", () =>
            {
                InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 0));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0 }));

            AddStep("ctrl-click the second", () =>
            {
                InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 1));
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddUntilStep("both are selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0, 1 }));

            AddStep("ctrl-click the first again", () =>
            {
                InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 0));
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddUntilStep("it toggles out", () => state().SelectedBackingIndices.SetEquals(new[] { 1 }));

            AddStep("shift-click the first", () =>
            {
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });
            AddUntilStep("the run is selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0, 1 }));

            double[] starts = null!;
            AddStep("remember where they are", () => starts = lineAt(0).Line.BackingVocals.Select(w => w.StartTime).ToArray());
            AddStep("settle on the second block", () => InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 1)));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start the drag", () => InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre - new Vector2(40, 0)));
            AddStep("drag the group earlier", () =>
            {
                var block = strip().BackingBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad;
                float dx = strip().ToScreenSpace(new Vector2(strip().PositionOf(2500), 0)).X - strip().ToScreenSpace(new Vector2(strip().PositionOf(3000), 0)).X;
                InputManager.MoveMouseTo(new Vector2(block.Centre.X + dx + 40, block.Centre.Y));
            });
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            AddAssert("both moved by the same distance", () =>
            {
                var words = lineAt(0).Line.BackingVocals;
                double moved = words[0].StartTime - starts[0];
                return moved < -100 && Math.Abs(words[1].StartTime - starts[1] - moved) < 0.01;
            });
            AddAssert("and stay selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0, 1 }));

            AddStep("press Delete", () => InputManager.Key(Key.Delete));
            AddUntilStep("both go", () => lineAt(0).Line.BackingVocals.Count == 0);
            AddAssert("the typed words stay", () => lineAt(0).Line.Units.Count == 5);
        }

        private void dragEdge(string name, int word, bool end, double ms, bool shift = false)
        {
            Vector2 edge() => end
                ? strip().BackingBlockOf(lineAt(0), word).ScreenSpaceDrawQuad.TopRight + new Vector2(-2, 5)
                : strip().BackingBlockOf(lineAt(0), word).ScreenSpaceDrawQuad.TopLeft + new Vector2(2, 5);

            Vector2 from = default;

            AddStep("settle on the edge", () => InputManager.MoveMouseTo(from = edge()));
            AddStep("press", () =>
            {
                if (shift)
                    InputManager.PressKey(Key.ShiftLeft);

                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("start the drag", () => InputManager.MoveMouseTo(from + new Vector2(20, 0)));
            AddStep(name, () => InputManager.MoveMouseTo(from + new Vector2(strip().ToScreenSpace(new Vector2(strip().PositionOf(3000 + ms), 0)).X
                                                                              - strip().ToScreenSpace(new Vector2(strip().PositionOf(3000), 0)).X, 0)));
            AddStep("release", () =>
            {
                InputManager.ReleaseButton(MouseButton.Left);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });
        }

        [Test]
        public void TestDraggingAnEdgeOfSeveralSelectedBackingWordsResizesAll()
        {
            showLineOne();
            AddStep("select both", () =>
            {
                state().SelectBackingWord(0);
                state().SelectBackingRange(0, 1);
            });

            dragEdge("drag the first one's end later", 0, end: true, 100);

            AddAssert("both got longer by the same", () =>
            {
                var words = lineAt(0).Line.BackingVocals;
                double longer = words[0].EndTime - 3600;
                return longer > 50 && Math.Abs(words[1].EndTime - 4400 - longer) < 0.01 && words[0].StartTime == 3000 && words[1].StartTime == 3800;
            });
            AddAssert("and stay selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0, 1 }));
        }

        [Test]
        public void TestShiftDraggingATouchingEdgeMovesBothBackingWords()
        {
            showLineOne();
            AddStep("let the two touch", () => TypeBeatEditorOperations.SetBackingVocalTiming(EditorBeatmap, lineAt(0), 0, 3000, 3800));

            dragEdge("drag the edge earlier", 0, end: true, -300, shift: true);

            AddAssert("both follow it", () =>
            {
                var words = lineAt(0).Line.BackingVocals;
                return words[0].EndTime < 3700 && words[1].StartTime == words[0].EndTime && words[0].StartTime == 3000 && words[1].EndTime == 4400;
            });
        }

        [Test]
        public void TestCtrlClickBetweenTwoBackingWordsJoinsThem()
        {
            showLineOne();

            AddStep("ctrl-click the gap", () =>
            {
                InputManager.MoveMouseTo(strip().BackingJoinOf(lineAt(0), 0));
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Click(MouseButton.Left);
                InputManager.ReleaseKey(Key.ControlLeft);
            });

            AddAssert("one word in two pieces", () => TypeBeatEditorOperations.BackingVocalText(lineAt(0).Line), () => Is.EqualTo("down|down"));
            AddAssert("held through the gap", () => lineAt(0).Line.BackingVocals[0].EndTime, () => Is.EqualTo(3800));
            AddAssert("and selected", () => state().BackingTrackSelected && state().SelectedBackingIndex.Value == 0);
            AddUntilStep("nothing left to join", () => strip().BackingJoinOf(lineAt(0), 0).Alpha == 0 && strip().BackingJoinOf(lineAt(0), 1).Alpha == 0);
        }

        [Test]
        public void TestCopiedBackingWordsPasteOntoAnotherLine()
        {
            showLineOne();

            AddStep("select both backing words", () =>
            {
                InputManager.MoveMouseTo(laneSpaceAt(1500));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("backing track picked", () => state().BackingTrackSelected);
            AddStep("select all", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.A);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddUntilStep("both selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0, 1 }));

            AddStep("copy", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().Copy());

            AddStep("go to line 2 with the playhead in it", () =>
            {
                state().SelectedLine.Value = lineAt(1);
                EditorClock.Seek(5500);
            });
            AddUntilStep("line 2 active", () => state().ActiveLine.Value == lineAt(1));
            AddStep("paste", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().Paste());

            AddUntilStep("line 2 has them, from the playhead, spaced as they were", () =>
            {
                var words = lineAt(1).Line.BackingVocals;
                return words.Select(w => w.Text).SequenceEqual(new[] { "down", "down" })
                       && Math.Abs(words[0].StartTime - 5500) < 1 && Math.Abs(words[1].StartTime - words[0].StartTime - 800) < 1;
            });
            AddAssert("selected on the backing track", () => state().BackingTrackSelected && state().SelectedBackingIndices.SetEquals(new[] { 0, 1 }));
            AddAssert("line 1 kept its own", () => lineAt(0).Line.BackingVocals.Count == 2);
            AddAssert("no typed word was added", () => lineAt(1).Line.Units.Count == 1);
        }

        [Test]
        public void TestSubdividingABackingWord()
        {
            showLineOne();

            AddStep("spell the first word out", () => TypeBeatEditorOperations.SetBackingVocalText(EditorBeatmap, lineAt(0), "ha down"));
            AddStep("click its block", () =>
            {
                InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), 0));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0 }));

            AddStep("press D", () => InputManager.Key(Key.D));
            AddUntilStep("the word is in two pieces", () => TypeBeatEditorOperations.BackingVocalText(lineAt(0).Line) == "h|a down");
            AddUntilStep("still one block for it", () => strip().BackingBlockCount(lineAt(0)) == 2);
            AddAssert("and still selected", () => state().SelectedBackingIndices.SetEquals(new[] { 0 }));
            AddUntilStep("a divider is drawn at the cut alone", () => strip().BackingDividerOf(lineAt(0), 1).Alpha > 0
                                                                      && strip().BackingDividerOf(lineAt(0), 2).Alpha == 0);
            AddUntilStep("the later piece has its own anchor", () => strip().BackingAnchorOf(lineAt(0), 1).Alpha > 0);
            AddAssert("and its own dotted line, from its own piece", () =>
                strip().BackingConnectorEnds(lineAt(0), 1).Block.X > strip().BackingConnectorEnds(lineAt(0), 0).Block.X);

            double cut = 0;
            AddStep("remember the cut", () => cut = lineAt(0).Line.BackingVocals[1].StartTime);
            AddStep("settle on the divider", () => InputManager.MoveMouseTo(strip().BackingDividerOf(lineAt(0), 1)));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("drag it later", () => InputManager.MoveMouseTo(strip().BackingDividerOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre + new Vector2(30, 0)));
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
            AddAssert("the later piece starts later", () => lineAt(0).Line.BackingVocals[1].StartTime > cut);
            AddAssert("and the first ends there", () => lineAt(0).Line.BackingVocals[0].EndTime == lineAt(0).Line.BackingVocals[1].StartTime);

            AddStep("settle on the divider again", () => InputManager.MoveMouseTo(strip().BackingDividerOf(lineAt(0), 1)));
            AddStep("double-click it", () =>
            {
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the word is whole again", () => TypeBeatEditorOperations.BackingVocalText(lineAt(0).Line) == "ha down");
        }

        /// <summary>
        /// Backlog 460: a backing word dragged onto another goes on a track of its own, and past it the
        /// two swap places in the order (and in the line list's brackets); with the backing track
        /// selected, the wheel scrolls through the tracks, and Ctrl+wheel still zooms.
        /// </summary>
        [Test]
        public void TestDraggingOneWordOntoAnotherStacksAndReordersThem()
        {
            Vector2 pressAt = default;
            double window = 0;

            float screenDistance(double ms) => strip().ToScreenSpace(new Vector2(strip().PositionOf(3000 + ms), 0)).X - strip().ToScreenSpace(new Vector2(strip().PositionOf(3000), 0)).X;
            double windowLength() => strip().TimeAt(strip().DrawWidth) - strip().TimeAt(0);

            showLineOne();
            AddStep("name the two words", () => TypeBeatEditorOperations.SetBackingVocalText(EditorBeatmap, lineAt(0), "one two"));
            AddUntilStep("one track to begin with", () => strip().BackingTrackCount == 1);

            // "one" 3000..3600, "two" 3800..4400: "two" is dragged a second earlier, over and past "one".
            AddStep("settle on the second block", () => InputManager.MoveMouseTo(pressAt = strip().BackingBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start the drag", () => InputManager.MoveMouseTo(pressAt - new Vector2(10, 0)));
            AddStep("drag it a second earlier", () => InputManager.MoveMouseTo(pressAt + new Vector2(screenDistance(-1000), 0)));
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            AddAssert("the two swapped places", () => lineAt(0).Line.BackingVocals.Select(w => w.Text).SequenceEqual(new[] { "two", "one" }));
            AddAssert("and overlap", () => lineAt(0).Line.BackingVocals[0].EndTime > lineAt(0).Line.BackingVocals[1].StartTime);
            AddAssert("the line list spells them in the new order", () => TypeBeatEditorOperations.BackingSuffix(lineAt(0).Line) == " (two one)");
            AddAssert("the selection followed the dragged word", () => state().SelectedBackingIndex.Value == 0 && state().SelectedBackingIndices.SetEquals(new[] { 0 }));
            AddUntilStep("the lane holds two tracks", () => strip().BackingTrackCount == 2);
            AddAssert("the later word is on the second", () => strip().BackingTrackOf(lineAt(0), 0) == 0 && strip().BackingTrackOf(lineAt(0), 1) == 1);
            AddAssert("and the lane stays put, the dragged word in view", () => strip().BackingScrollTarget == 0);
            AddUntilStep("the upper block sits flush on the lower one", () =>
            {
                var upper = strip().BackingBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad;
                var lower = strip().BackingBlockOf(lineAt(0), 0).ScreenSpaceDrawQuad;
                return Math.Abs(upper.BottomLeft.Y - lower.TopLeft.Y) < 0.5f && upper.Height > 0;
            });

            AddStep("remember the zoom", () => window = windowLength());
            AddStep("wheel up a notch", () => InputManager.ScrollVerticalBy(1));
            AddAssert("the lane scrolled part of the way up, not a whole track", () => strip().BackingScrollTarget > 0 && strip().BackingScrollTarget < strip().BackingMaxScroll);
            AddAssert("without zooming", () => Math.Abs(windowLength() - window) < 1);
            AddStep("wheel up a lot", () => InputManager.ScrollVerticalBy(10));
            AddAssert("it stops with the top track where track 0 sat", () => strip().BackingScrollTarget == strip().BackingMaxScroll);
            AddUntilStep("both words are still drawn, stacked", () => strip().BackingBlockOf(lineAt(0), 1).Alpha > 0 && strip().BackingBlockOf(lineAt(0), 0).Alpha > 0);

            AddStep("Ctrl+wheel", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.ScrollVerticalBy(1);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddAssert("zooms as before", () => windowLength() < window - 1);
            AddAssert("and leaves the lane where it was", () => strip().BackingScrollTarget == strip().BackingMaxScroll);
        }
    }
}
