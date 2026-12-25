// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input;
using osu.Framework.Testing;
using osu.Framework.Utils;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Screens.Edit.GameplayTest;
using typebeat.Game.Screens.Edit.Components.Timelines.Summary;
using typebeat.Game.Screens.Edit.Compose;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Tests.Visual;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The type!beat compose screen in the editor, on a two-line map: selecting, editing, timing,
    /// saving and test play.
    /// </summary>
    public partial class TestSceneTypeBeatEditor : EditorTestScene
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
            beatmap.BeatmapInfo.Metadata.Title = "Smoke";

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
        public void TestAddOriginalScriptCreatesEmptyWordFields()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("choose Japanese and two words", () =>
            {
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, firstLine(), "aiu shika");
                state().SelectedLine.Value = firstLine();
            });
            RoundedButton addOriginal() => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<RoundedButton>()
                .Single(b => b.Text.ToString() == "Add original script");
            RoundedButton toggle() => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<RoundedButton>()
                .Single(b => b.Text.ToString().StartsWith("Lyrics:", StringComparison.Ordinal));
            AddUntilStep("add button available", () => addOriginal().IsPresent && addOriginal().Enabled.Value);
            AddAssert("button left of lyric toggle", () => addOriginal().ScreenSpaceDrawQuad.TopRight.X <= toggle().ScreenSpaceDrawQuad.TopLeft.X);
            AddStep("click add original", () =>
            {
                InputManager.MoveMouseTo(addOriginal());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("empty per-word fields shown", () => state().ShowOriginalLyrics.Value
                && Editor.ChildrenOfType<WordScriptEditor>().Single().WordColumnCount == 2
                && firstLine().Line.Units.All(u => u.Original == ""));
            AddStep("switch to English", () => EditorBeatmap.Metadata.Language = BeatmapLanguage.English);
            AddUntilStep("add button hidden", () => !addOriginal().IsPresent);
        }

        [Test]
        public void TestJapaneseOriginalWordEditKeepsTheEditorResponsive()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("prepare Japanese originals", () =>
            {
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, firstLine(), "空");
                state().SelectedLine.Value = firstLine();
            });
            AddUntilStep("original word editor shown", () =>
                Editor.ChildrenOfType<WordScriptEditor>().Single().WordColumnCount == 1);

            typebeat.Game.Graphics.UserInterface.OsuTextBox originalBox() => Editor.ChildrenOfType<WordScriptEditor>().Single()
                .ChildrenOfType<typebeat.Game.Graphics.UserInterface.OsuTextBox>().Single(b => b.PlaceholderText.ToString() == "original");

            AddStep("focus original word", () =>
            {
                InputManager.MoveMouseTo(originalBox());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("original focused", () => originalBox().HasFocus);
            AddStep("enter pasted kanji", () => originalBox().Text = "天");
            AddStep("commit original", () => InputManager.Key(Key.Enter));
            AddUntilStep("kanji kept and romanisation updated", () => firstLine().Line.RawText == "ten"
                && firstLine().Line.Units.Single().Original == "天");
            AddAssert("original span preserved", () => firstLine().Line.Units.Single().StartTime == 1000
                && firstLine().Line.Units.Single().EndTime == 3000);
            AddAssert("Polyglot keeps the original glyph", () =>
                Rulesets.TypeBeat.Gameplay.PolyglotLine.Derive(firstLine().Line, "japanese").Line.RawText == "天");
        }

        [Test]
        public void TestJapaneseKanjiAndPunctuationCorrectionsKeepTheAuthoredReading()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("prepare kana originals", () =>
            {
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, firstLine(), "hitori de");
                TypeBeatEditorOperations.SetLineOriginal(EditorBeatmap, firstLine(), "ひとりで");
                state().SelectedLine.Value = firstLine();
                state().ShowOriginalLyrics.Value = true;
            });
            OsuTextBox box(string placeholder) => Editor.ChildrenOfType<WordScriptEditor>().Single()
                .ChildrenOfType<OsuTextBox>().First(b => b.PlaceholderText.ToString() == placeholder);
            AddUntilStep("word originals shown", () => box("original").Text == "ひとり");
            AddStep("correct hitori to kanji", () =>
            {
                InputManager.MoveMouseTo(box("original"));
                InputManager.Click(MouseButton.Left);
                box("original").Text = "一人";
                InputManager.Key(Key.Enter);
            });
            AddUntilStep("caption and reading agree", () => firstLine().Line.Original == "一人で"
                && firstLine().Line.RawText == "hitori de");
            AddStep("add Japanese punctuation to line", () =>
            {
                InputManager.MoveMouseTo(box("line original"));
                InputManager.Click(MouseButton.Left);
                box("line original").Text = "「一人」で。";
                InputManager.Key(Key.Enter);
            });
            AddUntilStep("punctuation reaches gameplay", () => Rulesets.TypeBeat.Gameplay.TypingLine.ForMods(firstLine().Line,
                literate: true, polyglot: true, language: "japanese").DisplayText == "「一人」で。");
            AddAssert("romaji retains hitori", () => firstLine().Line.RawText == "hitori de");
        }

        [Test]
        public void TestOriginalSubdivisionMarkersEditBothScriptsAndSpreadTimelineLabels()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("prepare subdivided original", () =>
            {
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, firstLine(), "あいう");
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, firstLine(), "a|iu");
                state().SelectedLine.Value = firstLine();
                state().ShowOriginalLyrics.Value = true;
            });

            OsuTextBox wordBox(string placeholder) => Editor.ChildrenOfType<WordScriptEditor>().Single()
                .ChildrenOfType<OsuTextBox>().Single(b => b.PlaceholderText.ToString() == placeholder);
            AddUntilStep("both script rows show cuts", () => wordBox("original").Text == "あ|いう" && wordBox("romanised").Text == "a|iu");
            AddAssert("original timeline labels straddle subdivision", () =>
            {
                var labels = Editor.ChildrenOfType<LyricTimeline>().Single().ChildrenOfType<OsuSpriteText>().ToArray();
                var left = labels.FirstOrDefault(l => l.Text.ToString() == "あ");
                var right = labels.FirstOrDefault(l => l.Text.ToString() == "いう");
                return left != null && right != null && left.X < right.X;
            });
            AddStep("move original marker", () =>
            {
                InputManager.MoveMouseTo(wordBox("original"));
                InputManager.Click(MouseButton.Left);
                wordBox("original").Text = "あい|う";
                InputManager.Key(Key.Enter);
            });
            AddUntilStep("romanized marker follows", () => TypeBeatEditorOperations.PipeDisplayText(firstLine().Line, "japanese") == "ai|u");
            AddStep("undo marker edit", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.Z);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddUntilStep("both markers restored", () => TypeBeatEditorOperations.OriginalPipeDisplayText(firstLine().Line, "japanese") == "あ|いう"
                && TypeBeatEditorOperations.PipeDisplayText(firstLine().Line, "japanese") == "a|iu");
        }

        [TestCase(Key.ControlLeft, 0)]
        [TestCase(Key.LWin, 0)]
        [TestCase(Key.ControlLeft, 200)]
        [TestCase(Key.LWin, 200)]
        public void TestModifierClickMergesWordsAndOriginals(Key modifier, double gap)
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("prepare adjacent words with originals", () =>
            {
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, firstLine(), "こんにち せかい");
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, firstLine(), 0, 1000, 1800);
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, firstLine(), 1, 1800 + gap, 3000);
                state().ShowOriginalLyrics.Value = modifier == Key.LWin;
                state().SelectedLine.Value = firstLine();
                EditorClock.Stop();
                EditorClock.Seek(1000);
                state().RequestViewSnap(2000);
            });
            AddUntilStep("two original word columns", () =>
                Editor.ChildrenOfType<WordScriptEditor>().Single().WordColumnCount == 2);
            double caret = 0;
            AddStep("plain click on gap", () =>
            {
                InputManager.MoveMouseTo(stripPointAt(1800 + gap / 2));
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("plain click keeps words separate", () => firstLine().Line.Units.Count == 2);
            AddStep("hold modifier over the gap", () =>
            {
                caret = EditorClock.CurrentTime;
                InputManager.MoveMouseTo(stripPointAt(1800 + gap / 2));
                InputManager.PressKey(modifier);
            });
            AddStep("click to join", () => InputManager.Click(MouseButton.Left));
            AddStep("release modifier", () => InputManager.ReleaseKey(modifier));
            AddUntilStep("one joined word", () => firstLine().Line.RawText == "konnichisekai" && firstLine().Line.Units.Count == 1);
            AddAssert("originals joined too", () => firstLine().Line.Units.Single().Original == "こんにちせかい"
                && firstLine().Line.Original == "こんにちせかい");
            AddUntilStep("original word columns refreshed", () =>
                Editor.ChildrenOfType<WordScriptEditor>().Single().WordColumnCount == 1);
            AddAssert("merged word selected", () => state().SelectedUnitIndices.SetEquals(new[] { 0 }));
            AddAssert("merge did not seek", () => Math.Abs(EditorClock.CurrentTime - caret) < 1);
            AddStep("undo merge", () => Editor.Undo());
            AddUntilStep("both words and originals restored", () => firstLine().Line.Units.Count == 2
                && firstLine().Line.Units[0].Original == "こんにち" && firstLine().Line.Units[1].Original == "せかい");
            AddAssert("gap timing restored", () => firstLine().Line.Units[0].EndTime == 1800
                && firstLine().Line.Units[1].StartTime == 1800 + gap);
            AddStep("redo merge", () => Editor.Redo());
            AddUntilStep("join restored", () => firstLine().Line.Units.Count == 1 && firstLine().Line.Units.Single().Original == "こんにちせかい");
        }

        [Test]
        public void TestPlaybackFollowsPlayheadOverSelection()
        {
            AddUntilStep("compose screen shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            // Select line 1 while paused. The active line should pin to it even when the playhead
            // is parked over a different line; a selection is a manual override while paused.
            // (The continuous timeline shows every line, so "which line is active" is the state
            // under test, not which words are visible.)
            AddStep("select first line", () =>
                composeScreen().EditState.SelectedLine.Value = EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().First());
            AddStep("park playhead over line 2", () => EditorClock.Seek(3500));
            AddUntilStep("still pinned to line 1", () => activeLineIs("hello world"));

            // Start playback: it must override the selection and follow the playhead onto line 2.
            AddStep("start playback", () => EditorClock.Start());
            AddUntilStep("follows to line 2", () => activeLineIs("second line"));

            // The stale selection is dropped, so pausing keeps the line we heard (no snap back).
            AddStep("stop playback", () => EditorClock.Stop());
            AddUntilStep("selection cleared by follow", () => composeScreen().EditState.SelectedLine.Value == null);
            AddAssert("stays on line 2 after pause", () => activeLineIs("second line"));

            LyricComposeScreen composeScreen() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

            bool activeLineIs(string text) => composeScreen().EditState.ActiveLine.Value?.Line.RawText == text;
        }

        [Test]
        public void TestUndoRedoRestoresRemovedLine()
        {
            TypeBeatHitObject removed = null!;

            AddAssert("2 lines", () => EditorBeatmap.HitObjects.Count == 2);

            AddStep("remove last line", () =>
            {
                removed = EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Last();
                EditorBeatmap.Remove(removed);
            });

            AddAssert("1 line", () => EditorBeatmap.HitObjects.Count == 1);

            AddStep("undo", () => Editor.Undo());
            AddAssert("2 lines restored", () => EditorBeatmap.HitObjects.Count == 2);
            AddAssert("restored line text matches", () =>
                EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Last().Line.RawText == removed.Line.RawText);

            AddStep("redo", () => Editor.Redo());
            AddAssert("back to 1 line", () => EditorBeatmap.HitObjects.Count == 1);
        }

        [Test]
        public void TestSaveLeavesNoUnsavedChanges()
        {
            AddStep("remove a line then save", () =>
            {
                EditorBeatmap.Remove(EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Last());
                Assert.That(Editor.Save(), Is.True);
            });

            AddAssert("no unsaved changes after save", () => !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestMetadataEditIsUndone()
        {
            string original = null!;

            AddStep("record + change title", () =>
            {
                original = EditorBeatmap.Metadata.Title;
                EditorBeatmap.Metadata.Title = "Changed Title";
                EditorBeatmap.SaveState();
            });

            AddAssert("title changed", () => EditorBeatmap.Metadata.Title == "Changed Title");
            AddAssert("has unsaved changes", () => Editor.HasUnsavedChanges);

            AddStep("undo", () => Editor.Undo());

            // Before the fix, ApplyStateChange restored only hit objects, leaving the title (and
            // HasUnsavedChanges) stale.
            AddUntilStep("title reverted by undo", () => EditorBeatmap.Metadata.Title == original);
            AddAssert("no unsaved changes after full revert", () => !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestGlobalOffsetShiftIsUndoable()
        {
            double firstStart = 0;

            AddStep("record first start", () => firstStart = EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().First().Line.StartTime);

            AddStep("shift +250ms", () => TypeBeatEditorOperations.ShiftAllTimes(EditorBeatmap, 250));
            AddAssert("the first line moved +250", () =>
                EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().First().Line.StartTime == firstStart + 250);
            AddAssert("units moved too", () =>
                EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().First().Line.Units[0].StartTime == firstStart + 250);

            AddStep("undo", () => Editor.Undo());
            AddAssert("shift reverted", () =>
                EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().First().Line.StartTime == firstStart);
        }

        [Test]
        public void TestClickEmptyTimelineSeeks()
        {
            LyricTimeline timeline = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("pause with playhead over the last line", () =>
            {
                timeline = Editor.ChildrenOfType<LyricTimeline>().Single();
                EditorClock.Stop();
                EditorClock.Seek(4500);
            });
            AddUntilStep("timeline present + sized", () => timeline.IsLoaded && timeline.DrawWidth > 0);

            double before = 0;

            AddStep("click empty grey space past the final line", () =>
            {
                before = EditorClock.CurrentTime;
                var q = timeline.ScreenSpaceDrawQuad;
                // 0.9 across (right of the centred playhead) is a time past the last line (5000ms),
                // so this lands on empty background, not a word/line block.
                InputManager.MoveMouseTo(q.TopLeft + new Vector2(q.Width * 0.9f, q.Height * 0.5f));
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("empty-space click moved the playhead", () => EditorClock.CurrentTime > before + 1);
        }

        [Test]
        public void TestDoubleClickEmptyStripAddsLine()
        {
            LyricTimeline timeline = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("pause with playhead over the last line", () =>
            {
                timeline = Editor.ChildrenOfType<LyricTimeline>().Single();
                EditorClock.Stop();
                EditorClock.Seek(4500);
            });
            AddUntilStep("timeline present + sized", () => timeline.IsLoaded && timeline.DrawWidth > 0);

            // The gap-double-click affordance lives on the panel-hosted word strip AND on the
            // minimal boundaries band under the waveform (covered separately below).
            AddStep("double-click empty space past the final line", () =>
            {
                var q = timeline.ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(q.TopLeft + new Vector2(q.Width * 0.9f, q.Height * 0.5f));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("a third line was added", () => EditorBeatmap.HitObjects.Count == 3);
        }

        /// <summary>
        /// Backlog 336, the visual check: the grey map zone is the run of line bands, so it ends where
        /// the LAST line ends, and the last line has no wall of its own. Dragging its last word's end
        /// past the old end carries the zone out with it, where it used to stop dead at 5000.
        /// </summary>
        [Test]
        public void TestDraggingTheLastWordGrowsTheMapZone()
        {
            LyricTimeline timeline = null!;
            TypeBeatHitObject last = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("park the playhead on the last line's end", () =>
            {
                timeline = Editor.ChildrenOfType<LyricTimeline>().Single();
                last = TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[^1];

                // This scene's fixture gives each Line-granularity line ONE unit carrying the whole
                // text. The first edit re-interpolates it into one block per word, and the strip then
                // rebuilds its blocks and drops a drag in flight, so settle that up front: a no-op
                // re-spread over the line's own sung end.
                TypeBeatEditorOperations.SetSingEnd(EditorBeatmap, last, last.Line.SingEndTime);

                EditorClock.Stop();
                EditorClock.Seek(5000);
            });
            AddUntilStep("timeline present + sized", () => timeline.IsLoaded && timeline.DrawWidth > 0);
            AddUntilStep("the zone ends at the last line's end", () => timeline.DrawnBandEndTime(last) is double end && Math.Abs(end - 5000) < 1);

            // The strip's zoom is its own, so every target is taken as a fraction of its width:
            // 0.9 across is past the old end (the playhead, and the old end, sit at 0.5).
            double grownTo = 0, shrunkTo = 0;

            AddStep("grab the last word's end", () =>
            {
                InputManager.MoveMouseTo(stripPoint(timeline, 5000, -2));
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag it right", () => InputManager.MoveMouseTo(stripFraction(timeline, 0.7f)));
            AddStep("drag it further right", () =>
            {
                grownTo = timeline.TimeAt(timeline.DrawWidth * 0.9f);
                InputManager.MoveMouseTo(stripFraction(timeline, 0.9f));
            });
            AddUntilStep("the zone follows the word while it is dragged", () => timeline.DrawnBandEndTime(last) is double end && Math.Abs(end - grownTo) < 5);
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            AddAssert("it went past the old wall", () => last.Line.EndTime > 5000 + 1);
            AddAssert("and the line ends where its last word does", () => Math.Abs(last.Line.EndTime - last.Line.Units[^1].EndTime) < 1e-6);

            AddStep("grab it again", () =>
            {
                InputManager.MoveMouseTo(stripPoint(timeline, last.Line.Units[^1].EndTime, -2));
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag it left", () => InputManager.MoveMouseTo(stripFraction(timeline, 0.6f)));
            AddStep("drag it back inside the old end", () =>
            {
                shrunkTo = timeline.TimeAt(timeline.DrawWidth * 0.4f);
                InputManager.MoveMouseTo(stripFraction(timeline, 0.4f));
            });
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("and the zone shrinks with it", () => timeline.DrawnBandEndTime(last) is double end && Math.Abs(end - shrunkTo) < 5 && end < 5000);

            static Vector2 stripPoint(LyricTimeline strip, double time, float nudge = 0)
                => strip.ToScreenSpace(new Vector2(strip.PositionOf(time) + nudge, strip.DrawHeight / 2));

            static Vector2 stripFraction(LyricTimeline strip, float fraction)
                => strip.ToScreenSpace(new Vector2(strip.DrawWidth * fraction, strip.DrawHeight / 2));
        }

        [Test]
        public void TestDoubleClickEmptyBandAddsLine()
        {
            LineBoundariesBand band = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("pause with playhead over the last line", () =>
            {
                band = Editor.ChildrenOfType<LineBoundariesBand>().Single();
                EditorClock.Stop();
                EditorClock.Seek(4500);
            });
            AddUntilStep("band present + sized", () => band.IsLoaded && band.DrawWidth > 0);

            // The band mirrors the waveform's window (centred on the playhead), so 0.9 across is
            // a time well past the last line (5000ms), empty space.
            AddStep("double-click empty band space past the final line", () =>
            {
                var q = band.ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(q.TopLeft + new Vector2(q.Width * 0.9f, q.Height * 0.5f));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("a third line was added", () => EditorBeatmap.HitObjects.Count == 3);
        }

        /// <summary>The first click moves the playhead, and the band scrolls with it before the second one.</summary>
        [Test]
        public void TestDoubleClickOnTheBandAddsTheLineWhereItWasClicked()
        {
            LineBoundariesBand band = null!;
            var clicks = new List<double>();
            double before = 0;
            int waited = 0;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("pause with playhead over the last line", () =>
            {
                band = Editor.ChildrenOfType<LineBoundariesBand>().Single();
                EditorClock.Stop();
                EditorClock.Seek(4500);
            });
            AddUntilStep("band present + sized", () => band.IsLoaded && band.DrawWidth > 0 && Math.Abs(band.TimeAt(band.DrawWidth / 2) - 4500) < 20);
            AddStep("note the time to click at", () => before = timeThere());

            // One step, since the clicks have to follow each other quickly. Where they did not, it starts over.
            AddUntilStep("double click, with the band scrolling in between", () =>
            {
                if (EditorBeatmap.HitObjects.Count == 3)
                    return true;

                if (clicks.Count % 2 == 1 ? timeThere() - clicks[^1] > 500 : clicks.Count == 0 || (++waited > 30 && Math.Abs(timeThere() - before) < 20))
                {
                    waited = 0;
                    clicks.Add(timeThere());
                    InputManager.MoveMouseTo(band.ToScreenSpace(new Vector2(band.DrawWidth * 0.9f, band.DrawHeight / 2)));
                    InputManager.Click(MouseButton.Left);
                }
                else if (waited == 20)
                    EditorClock.Seek(4500);

                return false;
            });

            AddAssert("the line starts at the time first clicked", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[2].Line.StartTime, () => Is.EqualTo(clicks[^2]).Within(1));

            double timeThere() => band.TimeAt(band.DrawWidth * 0.9f);
        }

        [Test]
        public void TestDoubleClickOnALineOfTheBandAddsNone()
        {
            LineBoundariesBand band = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("pause with playhead over the last line", () =>
            {
                band = Editor.ChildrenOfType<LineBoundariesBand>().Single();
                EditorClock.Stop();
                EditorClock.Seek(4500);
            });
            AddUntilStep("line 1 is on the band", () => band.IsLoaded && band.DrawWidth > 0 && band.PositionOf(2000) > 0 && band.PositionOf(4500) < band.DrawWidth * 0.6f);
            AddStep("double click it", () =>
            {
                InputManager.MoveMouseTo(band.ToScreenSpace(new Vector2(band.PositionOf(2000), band.DrawHeight / 2)));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it is selected, the playhead at its start", () => state().SelectedLine.Value == firstLine() && EditorClock.CurrentTime == 1000);
            AddAssert("and as it was", () => (EditorBeatmap.HitObjects.Count, firstLine().Line.EndTime), () => Is.EqualTo((2, 3000d)));
        }

        [Test]
        public void TestClickBandSelectsLineAndSeeks()
        {
            LineBoundariesBand band = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("pause with playhead over the last line", () =>
            {
                band = Editor.ChildrenOfType<LineBoundariesBand>().Single();
                EditorClock.Stop();
                EditorClock.Seek(4500);
            });
            AddUntilStep("band present + sized", () => band.IsLoaded && band.DrawWidth > 0);

            // Window is playhead-centred: [1500, 7500] at the default 6000ms zoom. A click at
            // ~0.083 across lands on ~2000ms, inside line 1 ("hello world", 1000..3000).
            AddStep("click band over line 1", () =>
            {
                var q = band.ScreenSpaceDrawQuad;
                float fraction = (float)((2000 - (EditorClock.CurrentTime - 3000)) / 6000);
                InputManager.MoveMouseTo(q.TopLeft + new Vector2(q.Width * fraction, q.Height * 0.5f));
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("line 1 selected", () =>
                Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SelectedLine.Value?.Line.RawText == "hello world");
            AddUntilStep("seeked to line 1 start", () => Math.Abs(EditorClock.CurrentTime - 1000) < 50);
        }

        [Test]
        public void TestLineListCtrlAndShiftClickBuildASection()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            // A third line gives a range with an interior member, so a shift+click run is
            // distinguishable from "both endpoints".
            AddStep("add a third line", () => TypeBeatEditorOperations.AddLine(EditorBeatmap, 5500, "third line"));
            AddUntilStep("three rows", () => rows().Count == 3);

            AddStep("click row 1", () => clickRow(0));
            AddUntilStep("row 1 is the single selection", () =>
                state().SelectedLine.Value == rows()[0].HitObject && state().MultiSelectedLines.Count == 0);

            AddStep("shift+click row 3", () => clickRow(2, shift: true));
            AddUntilStep("whole run selected", () => state().MultiSelectedLines.Count == 3);
            AddAssert("clicked line is primary", () => state().SelectedLine.Value == rows()[2].HitObject);

            // Shift+click again ranges from the SAME anchor (row 1), so the run shrinks.
            AddStep("shift+click row 2", () => clickRow(1, shift: true));
            AddUntilStep("run shrank to rows 1-2", () =>
                state().MultiSelectedLines.Count == 2 && !state().MultiSelectedLines.Contains(rows()[2].HitObject));

            AddStep("ctrl+click row 3", () => clickRow(2, ctrl: true));
            AddUntilStep("ctrl added row 3 back", () => state().MultiSelectedLines.Count == 3);

            AddStep("ctrl+click row 1", () => clickRow(0, ctrl: true));
            AddUntilStep("ctrl removed row 1", () =>
                state().MultiSelectedLines.Count == 2 && !state().MultiSelectedLines.Contains(rows()[0].HitObject));

            AddStep("plain click row 2", () => clickRow(1));
            AddUntilStep("section collapsed", () => state().MultiSelectedLines.Count == 0);
        }

        /// <summary>A row is the whole line: after a click on it no single word is left for Copy and Delete to take.</summary>
        [Test]
        public void TestAClickOnTheRowOfTheLineLetsGoOfItsWord()
        {
            AddUntilStep("two rows", () => rows().Count == 2);

            AddStep("click row 1", () => clickRow(0));
            AddUntilStep("its line is the active one", () => state().ActiveLine.Value == rows()[0].HitObject);
            AddStep("pick a word in it", () => state().SelectUnit(0));

            AddStep("click row 1 again", () => clickRow(0));
            AddAssert("no word is picked", () => state().SelectedUnitIndices, () => Is.Empty);
            AddAssert("the line is", () => state().SelectedLine.Value == rows()[0].HitObject);
        }

        [Test]
        public void TestMultiSelectionCornerNotch()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("add a third line", () => TypeBeatEditorOperations.AddLine(EditorBeatmap, 5500, "third line"));
            AddUntilStep("three rows", () => rows().Count == 3);

            // A plain single selection is carried by the active tint alone, so no notch anywhere.
            AddStep("click row 1", () => clickRow(0));
            AddUntilStep("row 1 active", () => state().ActiveLine.Value == rows()[0].HitObject);
            AddAssert("single selection shows no notch", () => noNotches());

            // Ctrl+click the rest: rows 1, 2 and 3 are all in the set, the active one included.
            AddStep("ctrl+click row 2", () => clickRow(1, ctrl: true));
            AddStep("ctrl+click row 3", () => clickRow(2, ctrl: true));
            AddUntilStep("three rows multi-selected", () => state().MultiSelectedLines.Count == 3);
            AddAssert("every selected row shows the notch", () =>
                rows().All(r => r.SelectionNotch.Alpha == 1));

            // The active row carries BOTH its brighter tint and the notch (the active tint is
            // Lighten(0.5), distinct from a plain multi-selected row's Lighten(0.25)).
            AddAssert("active row is in the set and keeps both marks", () =>
                state().MultiSelectedLines.Contains(rows()[2].HitObject)
                && rows()[2].SelectionNotch.Alpha == 1
                && singleColour(rows()[2].Background) == TypeBeatStyle.PanelBackground.Lighten(0.5f));
            AddAssert("a non-active member shows the multi-select tint", () =>
                singleColour(rows()[0].Background) == TypeBeatStyle.PanelBackground.Lighten(0.25f));

            // The notch is a real, drawn shape in the row's top-left, inside the masked row.
            AddAssert("notch is a drawn wedge in the top-left corner", () =>
            {
                var notch = rows()[2].SelectionNotch.ScreenSpaceDrawQuad;
                var row = rows()[2].ScreenSpaceDrawQuad;
                return notch.Width > 0 && notch.Height > 0
                       && notch.TopLeft.X >= row.TopLeft.X - 0.5f && notch.TopLeft.Y >= row.TopLeft.Y - 0.5f
                       && notch.BottomRight.X <= row.BottomRight.X + 0.5f && notch.BottomRight.Y <= row.BottomRight.Y + 0.5f
                       && notch.TopLeft.X < row.Centre.X && notch.Width < row.Width / 2;
            });

            // Ctrl+click row 2 again removes it: its notch clears, the other two stay lit.
            AddStep("ctrl+click row 2 again", () => clickRow(1, ctrl: true));
            AddUntilStep("row 2 left the set", () => !state().MultiSelectedLines.Contains(rows()[1].HitObject));
            AddAssert("deselected row's notch cleared", () => rows()[1].SelectionNotch.Alpha == 0);
            AddAssert("remaining members keep the notch", () =>
                rows()[0].SelectionNotch.Alpha == 1 && rows()[2].SelectionNotch.Alpha == 1);

            // A plain click collapses the whole section: every notch goes out.
            AddStep("plain click row 2", () => clickRow(1));
            AddUntilStep("section collapsed", () => state().MultiSelectedLines.Count == 0);
            AddAssert("all notches cleared", () => noNotches());
        }

        [Test]
        public void TestSectionSurvivesPlayback()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("select both lines", () =>
            {
                clickRow(0);
                clickRow(1, shift: true);
            });
            AddUntilStep("two lines sectioned", () => state().MultiSelectedLines.Count == 2);

            // A section is a deliberate mark; playback moving the active line must not erase it
            // (the mapper listens to the section before timing it).
            AddStep("play from the top", () =>
            {
                EditorClock.Seek(0);
                EditorClock.Start();
            });
            AddUntilStep("playhead reached line 2", () => EditorClock.CurrentTime > 3200);
            AddStep("stop", () => EditorClock.Stop());
            AddAssert("section still marked", () => state().MultiSelectedLines.Count == 2);
        }

        [Test]
        public void TestASingleMarkedLineIsDroppedWhenPlaybackMovesOn()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("mark the first line", () =>
            {
                EditorClock.Seek(1000);
                clickRow(0, ctrl: true);
            });
            AddUntilStep("one line marked", () => state().MultiSelectedLines.Count == 1 && state().ActiveLine.Value == rows()[0].HitObject);

            AddStep("play", () => EditorClock.Start());
            AddUntilStep("playhead reached line 2", () => EditorClock.CurrentTime > 3200);
            AddStep("stop", () => EditorClock.Stop());
            AddAssert("no line is marked or selected", () => state().MultiSelectedLines.Count == 0 && state().SelectedLine.Value == null);
            AddUntilStep("line 2 is active", () => state().ActiveLine.Value == rows()[1].HitObject);
        }

        [Test]
        public void TestTimeButtonSitsLeftOfTest()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddUntilStep("Time button published", () =>
                Editor.ChildrenOfType<RulesetActionButton>().SingleOrDefault() is RulesetActionButton b
                && b.Alpha == 1 && b.Text.ToString() == "Time");

            AddAssert("it sits left of Test", () =>
                Editor.ChildrenOfType<RulesetActionButton>().Single().ScreenSpaceDrawQuad.TopLeft.X
                < Editor.ChildrenOfType<TestGameplayButton>().Single().ScreenSpaceDrawQuad.TopLeft.X);

            // Pin the DRAWN text, not just the model string: a real text drawable with non-zero size,
            // sitting inside the bottom bar's own row. This regressed once when the button's Height
            // carried over OsuButton's absolute Height = 40 as a 4000% relative fraction instead of
            // resetting it to 100%, ballooning the button to 40x the bar's height and pushing the
            // centred label thousands of pixels below the visible, masked strip: the model string
            // and Alpha were both still correct, nothing was ever actually seen on screen.
            AddAssert("Time button is the same height as Test (not blown out by a bad relative size)", () =>
            {
                float timeHeight = Editor.ChildrenOfType<RulesetActionButton>().Single().ScreenSpaceDrawQuad.Height;
                float testHeight = Editor.ChildrenOfType<TestGameplayButton>().Single().ScreenSpaceDrawQuad.Height;
                return Precision.AlmostEquals(timeHeight, testHeight, 1f);
            });

            AddAssert("Time label is drawn, sized, and inside the bottom bar row", () => labelIsVisibleWithText("Time"));

            AddStep("start a tap-timing pass", () => compose().ToggleTapTiming());
            AddUntilStep("armed", () => compose().TapTiming.Active);
            AddAssert("Finish label is drawn, sized, and inside the bottom bar row", () => labelIsVisibleWithText("Finish"));

            AddStep("cancel the pass", () => InputManager.Key(Key.Escape));
            AddUntilStep("idle again", () => !compose().TapTiming.Active);
            AddAssert("Time label is drawn again after cancelling", () => labelIsVisibleWithText("Time"));

            bool labelIsVisibleWithText(string expected)
            {
                var label = Editor.ChildrenOfType<RulesetActionButton>().Single().ChildrenOfType<OsuSpriteText>().Single();
                var barRow = Editor.ChildrenOfType<TestGameplayButton>().Single().ScreenSpaceDrawQuad;

                return label.Text.ToString() == expected
                       && label.DrawWidth > 0
                       && label.DrawHeight > 0
                       && label.Alpha > 0
                       && label.ScreenSpaceDrawQuad.TopLeft.Y >= barRow.TopLeft.Y - 1
                       && label.ScreenSpaceDrawQuad.BottomLeft.Y <= barRow.BottomLeft.Y + 1;
            }
        }

        [Test]
        public void TestTapTimingRecordsThenCommitsAsOneUndoStep()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("start a pass over the whole sheet of someone else's map", () =>
            {
                EditorBeatmap.KeepsReviewEdits = true;
                state().SelectedLine.Value = null;
                state().ClearMultiLineSelection();
                compose().ToggleTapTiming();
            });

            AddUntilStep("recording", () => compose().TapTiming.Active);
            AddAssert("entering tap mode mutated nothing", () => firstLine().Line.StartTime == 1000);
            AddUntilStep("song running", () => EditorClock.IsRunning);

            tapAfterTheClockAdvances();
            AddUntilStep("first word timed", () => compose().TapTiming.Session?.TappedCount == 1);

            // The overlay holds focus, so Space is a tap, NOT the bottom bar's play/pause.
            AddAssert("space did not toggle playback", () => EditorClock.IsRunning);
            AddAssert("still nothing committed", () => firstLine().Line.StartTime == 1000);

            tapAfterTheClockAdvances();
            AddUntilStep("second word timed", () => compose().TapTiming.Session?.TappedCount == 2);
            AddUntilStep("queue complete stops the song", () => !EditorClock.IsRunning);

            double[] recorded = null!;

            AddStep("finish (commit)", () =>
            {
                recorded = compose().TapTiming.Session!.Taps.ToArray();
                compose().ToggleTapTiming();
            });
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);
            AddAssert("both lines landed on their taps", () =>
                lineAt(0).Line.StartTime == recorded[0] && lineAt(1).Line.StartTime == recorded[1]);
            AddAssert("still two lines, ordered", () =>
                EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Count() == 2
                && lineAt(0).Line.EndTime == lineAt(1).Line.StartTime);
            AddAssert("noted for a review as the whole map's timing", () => ReviewEditLog.Read(EditorBeatmap.ReviewEdits).Single() is ReviewRetime { Sheet.On: null });

            // Record-then-commit means the whole pass is a SINGLE undo step.
            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("one undo restored the original timing", () => firstLine().Line.StartTime == 1000);
            AddAssert("and took the note back", () => EditorBeatmap.ReviewEdits, () => Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestTheLastTapOfAPassCanBeAHold(bool touch)
        {
            Touch finger() => new Touch(TouchSource.Touch2, compose().TapTiming.ScreenSpaceDrawQuad.Centre);

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("select only line 2", () => clickRow(1));
            AddUntilStep("line 2 selected", () => state().SelectedLine.Value == rows()[1].HitObject);

            AddStep("start a pass", () => compose().ToggleTapTiming());
            AddUntilStep("recording", () => compose().TapTiming.Active && EditorClock.IsRunning);
            AddAssert("one word to time", () => compose().TapTiming.Session!.Queue.Count == 1);

            AddStep(touch ? "touch the panel" : "press space", () =>
            {
                if (touch)
                    InputManager.BeginTouch(finger());
                else
                    InputManager.PressKey(Key.Space);
            });
            AddUntilStep("tapped", () => compose().TapTiming.Session!.QueueComplete);
            AddUntilStep("the hold is shown growing", () => state().TapHoldStart != null
                && EditorClock.CurrentTime > compose().TapTiming.Session!.Taps[0] + TapTimingSession.HOLD_THRESHOLD_MS * 2);

            AddStep("let go", () =>
            {
                if (touch)
                    InputManager.EndTouch(finger());
                else
                    InputManager.ReleaseKey(Key.Space);
            });
            AddUntilStep("the song stops", () => !EditorClock.IsRunning);
            AddAssert("one tap with its hold was recorded", () => compose().TapTiming.Session!.TappedCount == 1
                                                                  && compose().TapTiming.Session!.Releases.Single() > compose().TapTiming.Session!.Taps[0] + TapTimingSession.HOLD_THRESHOLD_MS * 2);

            AddStep("cancel", () => compose().TapTiming.Cancel());
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);
        }

        [Test]
        public void TestResumingAtTheEndOfTheSongKeepsTheTaps()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("start a pass over the whole sheet", () =>
            {
                state().SelectedLine.Value = null;
                state().ClearMultiLineSelection();
                compose().ToggleTapTiming();
            });
            AddUntilStep("recording", () => compose().TapTiming.Active);

            tapAfterTheClockAdvances();
            AddUntilStep("a tap was recorded", () => compose().TapTiming.Session?.TappedCount == 1);

            AddStep("go to the end", () => EditorClock.Seek(EditorClock.TrackLength));
            AddUntilStep("the song has ended", () => !EditorClock.IsRunning && EditorClock.CurrentTime >= EditorClock.TrackLength);
            AddWaitStep("settle", 2);

            AddStep("press P", () => InputManager.Key(Key.P));
            AddWaitStep("settle", 5);
            AddAssert("the tap is still there", () => compose().TapTiming.Session?.TappedCount == 1);

            AddStep("cancel", () => compose().TapTiming.Cancel());
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);
        }

        [Test]
        public void TestFinishingWithTheKeyDownKeepsTheHold()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("select only line 2", () => clickRow(1));
            AddUntilStep("line 2 selected", () => state().SelectedLine.Value == rows()[1].HitObject);

            AddStep("start a pass", () => compose().ToggleTapTiming());
            AddUntilStep("recording", () => compose().TapTiming.Active && EditorClock.IsRunning);
            AddStep("press space", () => InputManager.PressKey(Key.Space));
            AddUntilStep("the hold is shown growing", () => state().TapHoldStart != null);

            AddStep("finish", () => compose().ToggleTapTiming());
            AddStep("let go", () => InputManager.ReleaseKey(Key.Space));
            AddAssert("the word has the hold", () => HeldWord.UsableHolds(TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[1].Line.Units[0]).Count, () => Is.EqualTo(1));
        }

        [Test]
        public void TestTapTimingCancelLeavesNoTrace()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("start a pass", () =>
            {
                state().SelectedLine.Value = null;
                state().ClearMultiLineSelection();
                compose().ToggleTapTiming();
            });
            AddUntilStep("recording", () => compose().TapTiming.Active);

            tapAfterTheClockAdvances();
            AddUntilStep("a tap was recorded", () => compose().TapTiming.Session?.TappedCount == 1);

            AddStep("escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);

            AddAssert("the beatmap never moved", () =>
                EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Count() == 2
                && lineAt(0).Line.StartTime == 1000
                && lineAt(1).Line.StartTime == 3000);
        }

        [Test]
        public void TestTapTimingScopesToTheSelectedSection()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("select only line 2", () => clickRow(1));
            AddUntilStep("line 2 selected", () => state().SelectedLine.Value == rows()[1].HitObject);

            AddStep("start a pass", () => compose().ToggleTapTiming());
            AddUntilStep("recording", () => compose().TapTiming.Active);

            AddAssert("queue covers only the selected line", () =>
                compose().TapTiming.Session!.Queue.All(t => t.LineIndex == 1));

            AddStep("cancel", () => compose().TapTiming.Cancel());
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestTapTimingTakesTheWordsPickedOnThePlayheadLine(bool backing)
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("two words on line 2, main and backing", () =>
            {
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(1), "two words");
                TypeBeatEditorOperations.SetBackingVocalText(EditorBeatmap, lineAt(1), "ooh aah");
            });
            AddAssert("they are there", () => lineAt(1).Line.Units.Count == 2 && lineAt(1).Line.BackingVocals.Count == 2);

            AddStep("put the playhead on line 2, nothing selected", () =>
            {
                state().ClearMultiLineSelection();
                state().SelectedLine.Value = null;
                EditorClock.Seek(3500);
            });
            AddUntilStep("line 2 is active", () => state().ActiveLine.Value == lineAt(1));

            AddStep("pick its second word", () =>
            {
                if (backing)
                    state().SelectBackingWord(1);
                else
                    state().SelectUnit(1);
            });

            AddStep("start a pass", () => compose().ToggleTapTiming());
            AddUntilStep("recording", () => compose().TapTiming.Active);
            AddAssert("only that word is timed", () => compose().TapTiming.Session!.Queue, () => Is.EqualTo(new[] { new TapTarget(1, 1, Backing: backing) }));

            AddStep("cancel", () => compose().TapTiming.Cancel());
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);
        }

        /// <summary>
        /// A pass shows ONLY the section it is recording: the lyric surfaces hide everything outside
        /// the scope for its duration, so the mapper is not reading past lines they are not timing,
        /// and the sheet comes back whole the moment the pass ends.
        /// </summary>
        [Test]
        public void TestTapTimingHidesLyricsOutsideTheScope()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("select only line 2", () => clickRow(1));
            AddUntilStep("line 2 selected", () => state().SelectedLine.Value == rows()[1].HitObject);

            AddStep("start a pass", () => compose().ToggleTapTiming());
            AddUntilStep("recording", () => compose().TapTiming.Active);
            AddAssert("the scope is not the whole sheet", () => state().TapScope?.CoversEverything == false);

            // Alpha 0 makes the row non-present, so the list collapses to the scope instead of
            // leaving a hole: hidden outright, never merely dimmed.
            AddUntilStep("line 1's row is gone", () => !rows()[0].IsPresent);
            AddAssert("line 2's row is still there", () => rows()[1].IsPresent);

            AddStep("cancel", () => compose().TapTiming.Cancel());
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);

            // Cancel is the harshest exit path (no commit, no undo entry); the sheet still returns.
            AddUntilStep("every row is back", () => rows().All(r => r.IsPresent));
            AddAssert("the scope is cleared", () => state().TapScope == null);
        }

        [Test]
        public void TestWholeSheetTapPassHidesNothing()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            // Nothing selected is the fresh-paste case: the pass covers the whole sheet, which is
            // exactly when hiding would be wrong.
            AddStep("clear any selection", () =>
            {
                state().ClearMultiLineSelection();
                state().SelectedLine.Value = null;
            });

            AddStep("start a pass", () => compose().ToggleTapTiming());
            AddUntilStep("recording", () => compose().TapTiming.Active);

            AddAssert("the scope covers everything", () => state().TapScope?.CoversEverything == true);
            AddAssert("every row is still visible", () => rows().All(r => r.IsPresent));

            AddStep("cancel", () => compose().TapTiming.Cancel());
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);
        }

        /// <summary>
        /// Taps Space once the clock has moved far enough that the tap cannot be mistaken for a
        /// double fire (the session refuses taps closer than MIN_TAP_GAP_MS apart).
        /// </summary>
        private void tapAfterTheClockAdvances()
        {
            double from = 0;

            AddStep("note the clock", () => from = EditorClock.CurrentTime);
            AddUntilStep("clock advanced past the double-fire guard", () =>
                EditorClock.CurrentTime > from + TapTimingSession.MIN_TAP_GAP_MS * 3);
            AddStep("tap space", () => InputManager.Key(Key.Space));
        }

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        /// <summary>
        /// Slides the line list sidebar away, as a mapper would to reach word blocks it overlays: the
        /// open sidebar covers the left of the word view and (correctly) takes clicks there.
        /// </summary>
        private void collapseLineList()
        {
            AddStep("collapse the line list", () => compose().LineListSidebar.Expanded.Value = false);
            AddUntilStep("line list out of the way", () => compose().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 0.5f);
        }

        private TypeBeatHitObject firstLine() => lineAt(0);

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private LyricEditState state() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;

        private List<LineListPanel.LineRow> rows()
            => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<LineListPanel.LineRow>()
                     .OrderBy(r => r.HitObject.LineIndex).ToList();

        /// <summary>True when no row currently draws the multi-selection corner notch (backlog 391).</summary>
        private bool noNotches() => rows().All(r => r.SelectionNotch.Alpha == 0);

        /// <summary>The single colour a drawable's box is painted with (the rows use one flat colour).</summary>
        private static Color4 singleColour(Box box)
            => box.Colour.TryExtractSingleColour(out SRGBColour c) ? c.SRGB : default;

        /// <summary>Clicks a row on its index column (the text box owns the rest of the row).</summary>
        private void clickRow(int index, bool ctrl = false, bool shift = false)
        {
            var q = rows()[index].ScreenSpaceDrawQuad;
            InputManager.MoveMouseTo(q.TopLeft + new Vector2(17, q.Height * 0.5f));

            if (ctrl)
                InputManager.PressKey(Key.ControlLeft);
            if (shift)
                InputManager.PressKey(Key.ShiftLeft);

            InputManager.Click(MouseButton.Left);

            if (shift)
                InputManager.ReleaseKey(Key.ShiftLeft);
            if (ctrl)
                InputManager.ReleaseKey(Key.ControlLeft);
        }

        /// <summary>
        /// The word row of the detail panel: "add word" and "remove word" sit immediately left of
        /// "subdivide" (which is itself immediately left of its inverse, "unsubdivide"), act on the
        /// active line's word selection, grey out when their action is impossible, and land a
        /// multi-word removal as a SINGLE undo step.
        /// </summary>
        [Test]
        public void TestAddAndRemoveWordButtons()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("word buttons present", () =>
                Editor.ChildrenOfType<ActiveLineDetailPanel>().Any()
                && panelButton("add word").DrawWidth > 0);

            AddAssert("add word, then remove word, then subdivide, then its inverse", () =>
                left("add word") < left("remove word") && left("remove word") < left("subdivide (D)")
                && left("subdivide (D)") < left("unsubdivide"));

            AddAssert("same size as subdivide (one family)", () =>
                Precision.AlmostEquals(size("add word"), size("subdivide (D)"), 0.5f)
                && Precision.AlmostEquals(size("remove word"), size("subdivide (D)"), 0.5f)
                && Precision.AlmostEquals(size("unsubdivide"), size("subdivide (D)"), 0.5f));

            AddStep("select line 1", () => clickRow(0));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(0));
            AddAssert("add word is live on a live line", () => panelButton("add word").Enabled.Value);
            AddAssert("remove word is greyed with nothing selected", () => !panelButton("remove word").Enabled.Value);

            // Nothing focused: the word is appended at the end of the line.
            AddStep("click add word", () => clickPanelButton("add word"));
            AddUntilStep("a word was appended", () => lineAt(0).Line.RawText == "hello world word");
            AddAssert("one unit per token", () => lineAt(0).Line.Units.Count == 3);

            AddStep("select the last two words", () => state().SelectUnitRange(1, 2));
            AddStep("click remove word", () => clickPanelButton("remove word"));
            AddUntilStep("both selected words went", () => lineAt(0).Line.RawText == "hello");

            AddAssert("remove is greyed out on a one-word line", () => !panelButton("remove word").Enabled.Value);
            AddAssert("add is still available", () => panelButton("add word").Enabled.Value);

            // The two removals were one transaction, so ONE undo brings both words back.
            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("both words restored by a single undo", () => lineAt(0).Line.RawText == "hello world word");

            AddStep("undo again", () => Editor.Undo());
            AddUntilStep("the insertion is undone too", () => lineAt(0).Line.RawText == "hello world");
        }

        private RoundedButton panelButton(string text)
            => Editor.ChildrenOfType<ActiveLineDetailPanel>().Single()
                     .ChildrenOfType<RoundedButton>().Single(b => b.Text.ToString() == text);

        /// <summary>The click sample carrier of a button (see <c>OsuButton</c>'s <c>HoverClickSounds</c>).</summary>
        private HoverClickSounds clickSounds(RoundedButton button) => button.ChildrenOfType<HoverClickSounds>().Single();

        /// <summary>
        /// The four word-edit buttons that act on the WORD SELECTION ("remove word", "subdivide", its
        /// inverse "unsubdivide", and "insert pause (P)") are greyed out AND inert until a word is
        /// selected (backlog 390), so a stray press with nothing selected can neither edit the map nor
        /// make a click sound. "add word" is exempt: it appends to the line's end with nothing
        /// selected, so it needs only a live editable line.
        /// </summary>
        [Test]
        public void TestWordEditButtonsAreGreyedOutAndInertUntilAWordIsSelected()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("subdivide present", () => panelButton("subdivide (D)").DrawWidth > 0);

            // A live line is active (playhead-follow) but no word is selected: the four word-edit
            // buttons are greyed AND refuse positional input, so a click at their centre is a no-op.
            AddStep("select line 1 and clear any word selection", () =>
            {
                state().SelectedLine.Value = lineAt(0);
                state().ClearUnitSelection();
            });
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(0));
            AddAssert("no word selected", () => state().SelectedUnitIndex.Value == -1 && state().SelectedUnitIndices.Count == 0);

            AddAssert("subdivide greyed out", () => !panelButton("subdivide (D)").Enabled.Value);
            AddAssert("unsubdivide greyed out", () => !panelButton("unsubdivide").Enabled.Value);
            AddAssert("insert pause greyed out", () => !panelButton("insert pause (P)").Enabled.Value);
            AddAssert("remove word greyed out", () => !panelButton("remove word").Enabled.Value);

            // Non-clickable: the button does not even hit-test, so the press cannot reach it.
            AddAssert("subdivide refuses positional input", () => !panelButton("subdivide (D)").ReceivePositionalInputAt(panelButton("subdivide (D)").ScreenSpaceDrawQuad.Centre));
            AddAssert("unsubdivide refuses positional input", () => !panelButton("unsubdivide").ReceivePositionalInputAt(panelButton("unsubdivide").ScreenSpaceDrawQuad.Centre));
            AddAssert("insert pause refuses positional input", () => !panelButton("insert pause (P)").ReceivePositionalInputAt(panelButton("insert pause (P)").ScreenSpaceDrawQuad.Centre));
            AddAssert("remove word refuses positional input", () => !panelButton("remove word").ReceivePositionalInputAt(panelButton("remove word").ScreenSpaceDrawQuad.Centre));

            // The click/hover SOUND lives on a HoverClickSounds child (see OsuButton), and it fires only
            // when the pointer reaches it, so a disabled button that refuses positional input makes no
            // sample at all (not even the quiet disabled one).
            AddAssert("subdivide plays no click sample", () => !clickSounds(panelButton("subdivide (D)")).ReceivePositionalInputAt(panelButton("subdivide (D)").ScreenSpaceDrawQuad.Centre));
            AddAssert("remove word plays no click sample", () => !clickSounds(panelButton("remove word")).ReceivePositionalInputAt(panelButton("remove word").ScreenSpaceDrawQuad.Centre));

            // A press with nothing selected changes nothing and fires no action.
            string before = null!;
            AddStep("photograph the sheet", () => before = snapshot());
            AddStep("click subdivide with nothing selected", () => clickPanelButton("subdivide (D)"));
            AddStep("click unsubdivide with nothing selected", () => clickPanelButton("unsubdivide"));
            AddStep("click insert pause with nothing selected", () => clickPanelButton("insert pause (P)"));
            AddStep("click remove word with nothing selected", () => clickPanelButton("remove word"));
            AddAssert("nothing was edited", () => snapshot(), () => Is.EqualTo(before));

            // Selecting a word arms them, all but "unsubdivide", which needs a subdivision to take out.
            AddStep("select word 1", () => state().SelectUnit(0));
            AddUntilStep("subdivide enabled", () => panelButton("subdivide (D)").Enabled.Value);
            AddAssert("unsubdivide still greyed", () => !panelButton("unsubdivide").Enabled.Value);
            AddAssert("insert pause enabled", () => panelButton("insert pause (P)").Enabled.Value);
            AddAssert("remove word enabled", () => panelButton("remove word").Enabled.Value);
            AddAssert("subdivide now takes positional input", () => panelButton("subdivide (D)").ReceivePositionalInputAt(panelButton("subdivide (D)").ScreenSpaceDrawQuad.Centre));

            // And a click now lands the edit.
            AddStep("park the caret and subdivide", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(1500);
            });
            AddUntilStep("caret parked", () => Math.Abs(EditorClock.CurrentTime - 1500) < 1);
            AddStep("click subdivide", () => clickPanelButton("subdivide (D)"));
            AddUntilStep("the word took a divider", () => lineAt(0).Line.Units[0].SyllableBoundaries.Count == 1);
            AddUntilStep("unsubdivide enabled", () => panelButton("unsubdivide").Enabled.Value);

            // Clearing the selection greys them out again.
            AddStep("clear the word selection", () => state().ClearUnitSelection());
            AddUntilStep("subdivide greyed again", () => !panelButton("subdivide (D)").Enabled.Value);
            AddAssert("unsubdivide greyed again", () => !panelButton("unsubdivide").Enabled.Value);
            AddAssert("insert pause greyed again", () => !panelButton("insert pause (P)").Enabled.Value);
        }

        /// <summary>
        /// "remove word" needs BOTH a word selection and a removal target: a whole-line selection
        /// would leave the line wordless (the format has no such line), so the button stays greyed
        /// even though a word is selected, while the other selection-driven word-edit buttons are
        /// enabled. Pinned together so the two predicates are visibly independent (backlog 390).
        /// </summary>
        [Test]
        public void TestRemoveWordStillRequiresARemovalTarget()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("remove word present", () => panelButton("remove word").DrawWidth > 0);

            AddStep("select line 1", () => clickRow(0));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(0));

            // One of two words selected: reproducible removal (one word survives).
            AddStep("select just word 1", () => state().SelectUnit(0));
            AddAssert("remove available with a proper subset selected", () => panelButton("remove word").Enabled.Value);

            // The WHOLE line selected: removal would leave it wordless, so remove greys out, while
            // subdivide (which only needs a word selection) stays enabled.
            AddStep("select the whole line's words", () => state().SelectUnitRange(0, 1));
            AddAssert("remove greyed with the whole line selected", () => !panelButton("remove word").Enabled.Value);
            AddAssert("subdivide enabled with a word selected", () => panelButton("subdivide (D)").Enabled.Value);
        }

        /// <summary>
        /// A word can take more than one breath, and the strip draws one greyed region per breath: the
        /// button adds a second rest where the playhead is, both are drawn, and taking one back out leaves
        /// the other exactly where it was.
        /// </summary>
        [Test]
        public void TestASecondPauseCanBeAddedAndOneTakenBackOut()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            collapseLineList();
            AddUntilStep("insert pause button present", () => panelButton("insert pause (P)").DrawWidth > 0);

            AddStep("park the caret and select the word", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(1200);
                state().SelectedLine.Value = lineAt(0);
                state().SelectUnit(0);
            });

            AddUntilStep("caret parked", () => Math.Abs(EditorClock.CurrentTime - 1200) < 1);
            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            AddStep("insert the first breath", () => clickPanelButton("insert pause (P)"));
            AddUntilStep("one rest", () => lineAt(0).Line.Units[0].Pauses.Count == 1);
            AddUntilStep("and its region is drawn", () => strip().PauseRegionCount == 1);

            AddStep("park further along and insert a second", () =>
            {
                EditorClock.Seek(2300);
                state().SelectUnit(0);
            });

            AddUntilStep("caret parked again", () => Math.Abs(EditorClock.CurrentTime - 2300) < 1);

            AddStep("insert the second breath", () => clickPanelButton("insert pause (P)"));

            AddUntilStep("two rests", () => lineAt(0).Line.Units[0].Pauses.Count == 2);
            AddUntilStep("and two regions are drawn", () => strip().PauseRegionCount == 2);
            AddAssert("in time order", () => lineAt(0).Line.Units[0].Pauses[0].StartTime < lineAt(0).Line.Units[0].Pauses[1].StartTime);

            AddStep("double-click the first rest's start edge", () =>
                doubleClickStripAtX(strip().PositionOf(lineAt(0).Line.Units[0].Pauses[0].StartTime)));

            AddUntilStep("the word is back to one rest", () => lineAt(0).Line.Units[0].Pauses.Count == 1);
            AddAssert("the one that stayed is the second", () =>
                Math.Abs(lineAt(0).Line.Units[0].Pauses[0].StartTime - 2300) < 5);
            AddUntilStep("and only its region is drawn", () => strip().PauseRegionCount == 1);
        }

        /// <summary>
        /// SHIFT+Dragging a dotted subdivision line PROMOTES it into an authored rest: the divider is
        /// re-timed exactly as a plain drag re-times it, and on release the span it swept becomes the
        /// breath - the divider consumed by it, and the strip drawing the rest's greyed region where the
        /// dotted line was.
        /// </summary>
        [Test]
        public void TestShiftDragPromotesASubdivisionIntoARest()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("subdivide present", () => panelButton("subdivide (D)").DrawWidth > 0);

            AddStep("park the caret in line 1's word and select it", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2000);
                state().SelectedLine.Value = lineAt(0);
                state().SelectUnit(0);
            });

            AddUntilStep("caret parked", () => Math.Abs(EditorClock.CurrentTime - 2000) < 1);
            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            AddStep("subdivide at the caret", () => clickPanelButton("subdivide (D)"));
            AddUntilStep("the word carries one divider", () => lineAt(0).Line.Units[0].SyllableBoundaries.Count == 1);

            float sweptPixels = 0;

            dragStripHandle(() => strip().PositionOf(lineAt(0).Line.Units[0].SyllableBoundaries[0]),
                () => strip().PositionOf(2400), shift: true, midDrag: () =>
                {
                    // Mid-sweep, and before anything is authored: the rest the release would make is
                    // already drawn, growing under the cursor - the span it covers IS the span the drag
                    // has covered so far.
                    AddStep("measure the sweep", () => sweptPixels = strip().PositionOf(2400) - strip().PositionOf(2000));

                    AddAssert("the rest preview is showing", () => strip().PromotionPreviewAlpha > 0);
                    AddAssert("as wide as the sweep", () => Math.Abs(strip().PromotionPreviewWidth - sweptPixels) < 2);
                    AddAssert("and nothing is authored yet", () => lineAt(0).Line.Units[0].Pauses.Count == 0);
                });

            AddUntilStep("the divider became a rest", () => lineAt(0).Line.Units[0].Pauses.Count > 0);
            AddAssert("spanning the drag", () => Math.Abs(lineAt(0).Line.Units[0].Pauses[0].StartTime - 2000) < 5
                                                && Math.Abs(lineAt(0).Line.Units[0].Pauses[0].EndTime - 2400) < 5);
            AddAssert("with the divider consumed by it", () => lineAt(0).Line.Units[0].SyllableBoundaries.Count == 0);
            AddUntilStep("and the strip draws the rest", () => strip().PauseRegionCount == 1);
        }

        /// <summary>
        /// The rest's TWO edges drag independently, which is the whole point of drawing it as a band
        /// rather than as one marker: the far edge says how long the breath lasts, the near edge says
        /// when it starts, and each is clamped by the word's own bounds rather than by the other's
        /// handle. The rest is widened FIRST, because the gesture authors it at its shortest - one
        /// character boundary - and at that width the two grab zones overlap.
        /// </summary>
        [Test]
        public void TestPauseEdgesDragIndependently()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("insert pause button present", () => panelButton("insert pause (P)").DrawWidth > 0);

            AddStep("select line 1's word with the caret early in it", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(1100);
                state().SelectedLine.Value = lineAt(0);
                state().SelectUnit(0);
            });

            AddUntilStep("caret parked", () => Math.Abs(EditorClock.CurrentTime - 1100) < 1);
            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            AddStep("click insert pause", () => clickPanelButton("insert pause (P)"));
            AddUntilStep("the word carries a rest", () => lineAt(0).Line.Units[0].Pauses.Count > 0);

            // Whatever edge this press lands on, it IS one of them, and pulling it out makes room to
            // address the two separately.
            dragStripHandle(() => strip().PositionOf(1200), () => strip().PositionOf(2000));

            AddUntilStep("the rest got longer", () => lineAt(0).Line.Units[0].Pauses[0].EndTime > 1500);

            AddAssert("and its two edges now sit clear of each other", () =>
                strip().PositionOf(lineAt(0).Line.Units[0].Pauses[0].StartTime) + 16
                < strip().PositionOf(lineAt(0).Line.Units[0].Pauses[0].EndTime) - 16);

            dragStripHandle(() => strip().PositionOf(lineAt(0).Line.Units[0].Pauses[0].StartTime), () => strip().PositionOf(1300));

            AddUntilStep("the rest now starts where it was dragged to", () =>
                Math.Abs(lineAt(0).Line.Units[0].Pauses[0].StartTime - 1300) < 5);
            AddAssert("with the end the first drag left", () => Math.Abs(lineAt(0).Line.Units[0].Pauses[0].EndTime - 2000) < 5);
        }

        /// <summary>
        /// The Insert Pause gesture end to end: with a word selected and the caret parked inside it,
        /// the panel's button authors a rest that starts AT the caret, the strip rebuilds to draw that
        /// rest's greyed region, and double-clicking one of its edges takes the rest back out - the
        /// model and the surface together, since neither is worth much without the other.
        /// </summary>
        [Test]
        public void TestInsertPauseButtonAuthorsARestAndItsEdgeRemovesIt()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("insert pause button present", () => panelButton("insert pause (P)").DrawWidth > 0);

            AddStep("select line 1's word and park the caret inside it", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2000);
                state().SelectedLine.Value = lineAt(0);
                state().SelectUnit(0);
            });

            AddUntilStep("caret parked", () => Math.Abs(EditorClock.CurrentTime - 2000) < 1);
            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            AddStep("click insert pause", () => clickPanelButton("insert pause (P)"));

            AddUntilStep("the word carries a rest", () => lineAt(0).Line.Units[0].Pauses.Count > 0);
            AddAssert("the rest starts at the caret", () => Math.Abs(lineAt(0).Line.Units[0].Pauses[0].StartTime - 2000) < 1);
            AddUntilStep("and the strip draws it", () => strip().PauseRegionCount == 1);

            // The characters part around the rest, exactly as they part around a dotted subdivision
            // line: "hello " in the first half and "world" in the second, so the band lands in the gap
            // between two runs rather than over the letters.
            AddUntilStep("the word's characters parted around the rest", () =>
                labelExists("hello ") && labelExists("world"));

            AddStep("double-click the rest's start edge", () =>
                doubleClickStripAtX(strip().PositionOf(lineAt(0).Line.Units[0].Pauses[0].StartTime)));

            AddUntilStep("the rest is gone", () => lineAt(0).Line.Units[0].Pauses.Count == 0);
            AddUntilStep("and so is its region", () => strip().PauseRegionCount == 0);
            AddUntilStep("and the word's characters run together again", () => labelExists("hello world"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestInsertPauseMergesSelectedWordsAsOneUndo(bool hotkey)
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("prepare three timed words", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2000);
                var hitObject = lineAt(0);
                EditorBeatmap.BeginChange();
                hitObject.Line = new LyricLine
                {
                    RawText = "we sing now", StartTime = 1000, SingEndTime = 2800, EndTime = 3000,
                    Units = new[]
                    {
                        new TimedUnit { Text = "we", StartTime = 1000, EndTime = 1400, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "sing", StartTime = 1600, EndTime = 2200, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "now", StartTime = 2200, EndTime = 2800, Source = TimingSource.Explicit },
                    },
                };
                hitObject.Granularity = TimingGranularity.Word;
                EditorBeatmap.Update(hitObject);
                EditorBeatmap.EndChange();
                state().SelectedLine.Value = hitObject;
            });
            AddUntilStep("prepared line active", () => state().ActiveLine.Value == lineAt(0) && lineAt(0).Line.Units.Count == 3);
            AddStep("select all three words", () => state().SelectAllUnits(3));
            AddUntilStep("insert pause enabled", () => panelButton("insert pause (P)").Enabled.Value);
            AddStep(hotkey ? "press P" : "click insert pause", () =>
            {
                if (hotkey)
                    InputManager.Key(Key.P);
                else
                    clickPanelButton("insert pause (P)");
            });
            AddUntilStep("selected words merged", () => lineAt(0).Line.Units.Count == 1);
            AddAssert("text joined", () => lineAt(0).Line.RawText == "wesingnow");
            AddAssert("gap became a pause", () => lineAt(0).Line.Units[0].Pauses.SequenceEqual(new[] { new WordPause(1400, 1600, 2) }));
            AddAssert("touching seam became a subdivision", () =>
                lineAt(0).Line.Units[0].SyllableBoundaries.SequenceEqual(new[] { 2200d })
                && lineAt(0).Line.Units[0].SyllableSplits.SequenceEqual(new[] { 6 }));
            AddAssert("merged word stays selected", () => state().SelectedUnitIndices.SetEquals(new[] { 0 }) && state().SelectedUnitIndex.Value == 0);
            AddUntilStep("strip draws the gap", () => strip().PauseRegionCount == 1);
            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("all three words restored", () => lineAt(0).Line.Units.Count == 3);
            AddAssert("text and all word windows restored", () => lineAt(0).Line.RawText == "we sing now"
                && lineAt(0).Line.Units.Select(u => (u.StartTime, u.EndTime))
                           .SequenceEqual(new[] { (1000d, 1400d), (1600d, 2200d), (2200d, 2800d) }));
        }

        [Test]
        public void TestPauseShortcutKeepsSingleWordInsertion()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("select line 1", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2000);
                state().SelectedLine.Value = lineAt(0);
            });
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("press P without a word selection", () =>
            {
                state().ClearUnitSelection();
                InputManager.Key(Key.P);
            });
            AddAssert("no pause without selection", () => lineAt(0).Line.Units[0].Pauses.Count == 0);
            AddStep("select word and press P", () =>
            {
                state().SelectUnit(0);
                InputManager.Key(Key.P);
            });
            AddUntilStep("single word received a pause", () => lineAt(0).Line.Units[0].Pauses.Count == 1);
            AddAssert("pause starts at the playhead", () => Math.Abs(lineAt(0).Line.Units[0].Pauses[0].StartTime - 2000) < 1);
        }

        [Test]
        public void TestFocusedTextBoxKeepsPForTyping()
        {
            string before = null!;
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("rows built", () => rows().Count == 2);
            AddStep("select line 1", () => clickRow(0));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("select word and click into its lyric text", () =>
            {
                state().SelectUnit(0);
                InputManager.MoveMouseTo(textBoxOf(0));
                InputManager.Click(MouseButton.Left);
                before = snapshot();
            });
            AddUntilStep("text box focused", () => textBoxOf(0).HasFocus);
            AddStep("press P while editing text", () => InputManager.Key(Key.P));
            AddAssert("text box kept focus", () => textBoxOf(0).HasFocus);
            AddAssert("P did not insert a pause", () => snapshot() == before && lineAt(0).Line.Units[0].Pauses.Count == 0);
        }

        /// <summary>Whether the strip is drawing a word-run label with exactly this text.</summary>
        private bool labelExists(string text)
            => Editor.ChildrenOfType<TruncatingSpriteText>().Any(t => t.Text.ToString() == text);

        [TestCase(false)]
        [TestCase(true)]
        public void TestOriginalLyricsPreviewSelectsPolyglot(bool originalView)
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("author original Japanese lyrics", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(0);
                EditorBeatmap.Metadata.Language = typebeat.Game.Beatmaps.BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(0), "日本");
                state().ShowOriginalLyrics.Value = originalView;
            });
            AddAssert("test selection follows original view", () => Editor.TestGameplayMods.Any(m => m is TypeBeat.Mods.TypeBeatModPolyglot) == originalView);
            AddStep("save original lyrics", () => Assert.That(Editor.Save(), Is.True));
            AddStep("start test play", () => Editor.TestGameplay());
            AddUntilStep("player entered", () => editorPlayer() != null);
            AddAssert("gameplay uses the chosen script", () => editorPlayer()!.GameplayState.Mods.Any(m => m is TypeBeat.Mods.TypeBeatModPolyglot) == originalView);
            AddUntilStep("test play finishes", () => editorPlayer() == null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestQuantizeSelectedWord(bool hotkey)
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("prepare an off-grid selected word", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2000);
                EditorBeatmap.ControlPointInfo.Add(0, new typebeat.Game.Beatmaps.ControlPoints.TimingControlPoint { BeatLength = 500 });
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, lineAt(0), 0, 1050, 2850);
                state().SelectedLine.Value = lineAt(0);
            });
            AddUntilStep("line active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("quantize selected word", () =>
            {
                state().SelectUnit(0);
                if (hotkey)
                    InputManager.Key(Key.Q);
                else
                    Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().QuantizeSelectedWords();
            });
            // The default 1/4 subdivision of a 500 ms beat: a grid line every 125 ms.
            AddAssert("both word edges lie on the grid", () => (lineAt(0).Line.Units[0].StartTime, lineAt(0).Line.Units[0].EndTime), () => Is.EqualTo((1000d, 2875d)));
        }

        [Test]
        public void TestQuantizingLinesIsNotedForAReview()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("someone else's map, off the grid", () =>
            {
                EditorClock.Stop();
                EditorBeatmap.KeepsReviewEdits = true;
                EditorBeatmap.ControlPointInfo.Add(0, new typebeat.Game.Beatmaps.ControlPoints.TimingControlPoint { BeatLength = 500 });
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, lineAt(0), 0, 1050, 2850);
            });

            AddStep("quantize its words", () =>
            {
                state().SelectedLine.Value = lineAt(0);
                state().SelectUnit(0);
                compose().DetailPanel.QuantizeSelectedWords();
            });
            AddAssert("nothing to note", () => EditorBeatmap.ReviewEdits, () => Is.Null);

            AddStep("off the grid again", () => TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, lineAt(0), 0, 1050, 2850));
            AddStep("quantize the line", () => compose().DetailPanel.QuantizeLines(new[] { lineAt(0) }));
            AddAssert("noted on that line", () => ReviewEditLog.Read(EditorBeatmap.ReviewEdits).Single() is ReviewQuantize { Grid: > 0, Sheet.On: [0] });

            AddStep("undo", () => Editor.Undo());
            AddAssert("and the note gone", () => EditorBeatmap.ReviewEdits, () => Is.Null);
        }

        /// <summary>
        /// Testing a map from PARTWAY THROUGH must not charge the player for the part they skipped: the
        /// accuracy the HUD reads on entry is 100%, not the 50% a prefix counted twice leaves (the
        /// skipped cells pre-marked as hits by the editor player AND sealed as misses by the engine
        /// behind them).
        /// </summary>
        [Test]
        public void TestGameplayFromMidMapStartsWithFullAccuracy()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("park the playhead inside the second line", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(4000);
            });

            AddUntilStep("caret parked", () => Math.Abs(EditorClock.CurrentTime - 4000) < 1);

            AddStep("start the test play", () => Editor.TestGameplay());

            AddUntilStep("player entered", () => editorPlayer() != null);

            double accuracy = -1;

            AddStep("read the entry accuracy", () => accuracy = editorPlayer()!.GameplayState.ScoreProcessor.Accuracy.Value);

            AddStep("check it", () => Assert.That(accuracy, Is.EqualTo(1),
                "testing from partway through must not charge the skipped prefix"));

            // The editor test is the ONE play that declares where it began (a normal play never
            // does, see TestSceneTypeBeatPlayStartGate), and what it declares is the playhead.
            AddUntilStep("the engine took the playhead as the play's start", () =>
                Stack.ChildrenOfType<TypeBeat.UI.TypeBeatPlayfield>().SingleOrDefault()?.Engine.PlayStartTime is double start
                && Math.Abs(start - 4000) < 1);

            // And the run still RUNS OUT: the results the editor player used to put straight into the
            // score processor now arrive, granted, from the engine's own seal, so the play reaches the
            // map's full object count and leaves for the results screen exactly as it always did. (The
            // editor player only exits on its own once the score has completed.)
            AddUntilStep("the test play runs to its end and leaves", () => editorPlayer() == null);
        }

        /// <summary>
        /// And from the very start of the map, where nothing is behind the playhead to be either
        /// pre-marked or sealed.
        /// </summary>
        [Test]
        public void TestGameplayFromTheStartStartsWithFullAccuracy()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("park the playhead at the start", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(0);
            });

            AddUntilStep("caret parked", () => Math.Abs(EditorClock.CurrentTime) < 1);

            AddStep("start the test play", () => Editor.TestGameplay());

            AddUntilStep("player entered", () => editorPlayer() != null);

            double accuracy = -1;

            AddStep("read the entry accuracy", () => accuracy = editorPlayer()!.GameplayState.ScoreProcessor.Accuracy.Value);

            AddStep("check it", () => Assert.That(accuracy, Is.EqualTo(1), "nothing is behind the playhead"));
        }

        private EditorPlayer? editorPlayer()
            => Stack.ChildrenOfType<EditorPlayer>().SingleOrDefault();

        private float left(string text) => panelButton(text).ScreenSpaceDrawQuad.TopLeft.X;

        private Vector2 size(string text) => panelButton(text).ScreenSpaceDrawQuad.Size;

        private void clickPanelButton(string text)
        {
            InputManager.MoveMouseTo(panelButton(text));
            InputManager.Click(MouseButton.Left);
        }

        /// <summary>
        /// The gear on the freestyle button changes what the button makes of a word, and neither presses the button nor
        /// needs a word selected.
        /// </summary>
        [Test]
        public void TestFreestyleGearPicksOneCharacterPerSyllable()
        {
            string before = null!;

            AddUntilStep("freestyle button present", () => Editor.ChildrenOfType<LyricComposeScreen>().Any() && panelButton("freestyle").DrawWidth > 0);
            AddStep("select line 1", () => clickRow(0));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("write two words", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(0), "hey you"));
            AddAssert("two words", () => lineAt(0).Line.Units.Count, () => Is.EqualTo(2));
            AddStep("photograph the sheet", () => before = snapshot());
            AddAssert("nothing to convert", () => panelButton("freestyle").Enabled.Value, () => Is.False);

            AddStep("click the gear", () =>
            {
                InputManager.MoveMouseTo(Editor.ChildrenOfType<ActiveLineDetailPanel.FreestyleSettingsButton>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("its option is shown", () => option()?.IsPresent == true);
            AddUntilStep("above the button and on screen", () =>
            {
                var shown = option()!.ScreenSpaceDrawQuad.AABBFloat;
                var screen = Editor.ScreenSpaceDrawQuad.AABBFloat;
                return shown.Bottom < panelButton("freestyle").ScreenSpaceDrawQuad.AABBFloat.Top && shown.Left >= screen.Left && shown.Right <= screen.Right;
            });
            AddAssert("off until picked", () => option()!.Current.Value, () => Is.False);
            AddStep("pick one character per syllable", () =>
            {
                InputManager.MoveMouseTo(option()!);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("picked", () => option()!.Current.Value);
            AddStep("close it", () => InputManager.Key(Key.Escape));
            AddUntilStep("closed", () => option() == null);
            AddAssert("nothing was edited", () => snapshot(), () => Is.EqualTo(before));

            AddStep("select the word", () => state().SelectUnit(0));
            AddUntilStep("freestyle enabled", () => panelButton("freestyle").Enabled.Value);
            AddStep("click the gear with a word selected", () =>
            {
                InputManager.MoveMouseTo(Editor.ChildrenOfType<ActiveLineDetailPanel.FreestyleSettingsButton>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("its option is shown", () => option()?.IsPresent == true);
            AddAssert("the word was not converted", () => snapshot(), () => Is.EqualTo(before));
            AddStep("close it", () => InputManager.Key(Key.Escape));
            AddUntilStep("closed", () => option() == null);

            AddStep("click freestyle", () => clickPanelButton("freestyle"));
            AddAssert("one character is left", () => lineAt(0).Line.RawText, () => Is.EqualTo("& you"));

            FormCheckBox? option() => this.ChildrenOfType<FormCheckBox>().SingleOrDefault(c => c.Caption == "One character per syllable");
        }

        [Test]
        public void TestZoomDoesNotMovePlayhead()
        {
            LyricTimeline timeline = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("pause at 2000ms", () =>
            {
                timeline = Editor.ChildrenOfType<LyricTimeline>().Single();
                EditorClock.Stop();
                EditorClock.Seek(2000);
            });
            AddUntilStep("timeline present + sized", () => timeline.IsLoaded && timeline.DrawWidth > 0);

            double before = 0;
            double rangeBefore = 0;

            AddStep("wheel-zoom over the strip", () =>
            {
                before = EditorClock.CurrentTime;
                rangeBefore = timeline.VisibleRange;
                InputManager.MoveMouseTo(timeline);
                InputManager.ScrollVerticalBy(3);
            });

            AddUntilStep("the strip zoomed", () => timeline.VisibleRange < rangeBefore);
            AddAssert("zoom left the playhead put", () => Math.Abs(EditorClock.CurrentTime - before) < 1);
        }

        #region Caret drag magnet, double-click seeks, view snapping

        /// <summary>
        /// Dragging a WORD EDGE with "snap to caret" armed: inside a few pixels of the caret the
        /// edge lands exactly on it, further out the drag is untouched, and the toggle turns the
        /// whole thing off. A pixel radius, so the assertions are expressed in pixels too.
        /// </summary>
        [Test]
        public void TestWordEdgeDragMagnetsToTheCaret()
        {
            double caret = 0;
            double msPerPixel = 0;
            float caretX = 0;
            float pressX = 0;
            float targetX = 0;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("pause with the caret inside line 1's word", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2000);

                // Both edges of the fixture's only word sit exactly on a line boundary, where the
                // boundary handle (which is above the blocks) owns the press. Pull them inwards so
                // the edges being dragged are the word's own.
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, lineAt(0), 0, 1400, 2600);
            });

            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);
            AddUntilStep("word pulled in", () => lineAt(0).Line.Units[0].StartTime == 1400);
            collapseLineList();

            AddStep("aim 4px short of the caret", () =>
            {
                caret = EditorClock.CurrentTime;
                caretX = strip().PositionOf(caret);
                msPerPixel = strip().TimeAt(1) - strip().TimeAt(0);
                pressX = strip().PositionOf(lineAt(0).Line.Units[0].StartTime) + 3;
                targetX = caretX - 4;
            });

            dragOnStrip(() => pressX, () => targetX);

            AddAssert("the edge landed exactly on the caret", () => Math.Abs(wordStart() - caret) < 0.5 * msPerPixel);

            AddStep("aim 25px short of the caret", () =>
            {
                pressX = strip().PositionOf(wordStart()) + 3;
                targetX = caretX - 25;
            });

            dragOnStrip(() => pressX, () => targetX);

            AddAssert("out of range, the drag is left alone", () => Math.Abs(wordStart() - caret) > 2 * msPerPixel);

            AddStep("disarm snap to caret", () => Editor.TimingToggle(TimingMenuItems.SNAP_TO_CARET).Press());
            AddAssert("magnet is off", () => !state().SnapToCaret.Value);

            AddStep("aim 4px short of the caret again", () =>
            {
                pressX = strip().PositionOf(wordStart()) + 3;
                targetX = caretX - 4;
            });

            dragOnStrip(() => pressX, () => targetX);

            AddAssert("with the toggle off nothing snaps", () => Math.Abs(wordStart() - caret) > 2 * msPerPixel);
        }

        /// <summary>
        /// A drag on the strip takes the keys from a line's text as a click there does: Space plays the song again instead of typing
        /// into the lyric. What was typed before it is kept.
        /// </summary>
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void TestADragOnTheStripTakesTheKeysFromTheLyric(bool pan, bool typed)
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("rows built", () => rows().Count == 2);
            AddStep("a word clear of the line's ends and of the line list", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(0);
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, lineAt(0), 0, 1400, 2600);
            });
            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);
            AddUntilStep("word pulled in", () => wordStart() == 1400);

            AddStep("click into the line's text", () =>
            {
                InputManager.MoveMouseTo(textBoxOf(0));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it has the keys", () => textBoxOf(0).HasFocus);

            if (typed)
                AddStep("type", () => textBoxOf(0).Text = "hallo world");

            dragOnStrip(() => strip().PositionOf(pan ? 1200 : 1400) + 3, () => strip().PositionOf(1700));

            AddUntilStep("the box let go of them", () => !textBoxOf(0).HasFocus);

            if (typed)
                AddUntilStep("the typed text is kept", () => lineAt(0).Line.RawText, () => Is.EqualTo("hallo world"));
            else
                AddAssert("the word is where it was dragged to", () => wordStart(), () => Is.GreaterThan(1600));

            AddStep("press Space", () => InputManager.Key(Key.Space));
            AddUntilStep("the song plays", () => EditorClock.IsRunning);
        }

        /// <summary>
        /// Double-clicking a word block jumps the caret to the clicked position, exactly as the grey
        /// space between blocks does. It no longer pre-rolls and replays the word.
        /// </summary>
        [Test]
        public void TestWordDoubleClickSeeksToTheClickWithoutPlayback()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            collapseLineList();

            AddStep("pause at 4000", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(4000);
            });

            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            AddStep("double-click the middle of line 1's word", () =>
            {
                InputManager.MoveMouseTo(stripPointAt(2000));
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });

            // The old behaviour seeked to unit.StartTime - 300 (700ms) and started the track.
            AddUntilStep("the caret jumped to the click", () => Math.Abs(EditorClock.CurrentTime - 2000) < 30);
            AddAssert("nothing started playing", () => !EditorClock.IsRunning);
            AddAssert("no auto-pause was armed", () => state().ReplayStopTime == null);
        }

        /// <summary>
        /// The yellow line boundary swallows the press (it is a drag target), which used to make
        /// both clicks on it inert. A double click now jumps the caret to the handle's OWN time,
        /// and never authors a line under it.
        ///
        /// <para>The blue sung-end flag was the other handle this pinned. Backlog 246 removed it
        /// outright (a line's end_ms is derived from its last word now), so there is no second
        /// handle to seek to and that half of the pin is gone rather than repointed: the last word
        /// BLOCK is what sits at the sung end today, and its double click is pinned by
        /// <see cref="TestWordDoubleClickSeeksToTheClickWithoutPlayback"/>.</para>
        /// </summary>
        [Test]
        public void TestBoundaryDoubleClickSeeksToItsOwnTime()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            collapseLineList();

            AddStep("pause at 4000", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(4000);
            });

            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            // 8px to the RIGHT of the boundary: still inside the handle's grab box, but a full 8
            // pixels of song time away from it, so a caret that landed on the CLICK rather than on
            // the handle would miss.
            AddStep("double-click just right of the line 2 boundary", () => doubleClickStripAtX(strip().PositionOf(3000) + 8));

            AddUntilStep("the caret sits on the boundary itself", () => Math.Abs(EditorClock.CurrentTime - 3000) < 10);
            AddAssert("no line was authored", () => EditorBeatmap.HitObjects.Count == 2);
        }

        /// <summary>
        /// Backlog 246 removed the sung-end flag, so the 20px grab box that used to straddle a
        /// line's SingEndTime and swallow every press there is gone: a double click on that spot is
        /// now the ordinary empty-strip gesture (author a line) rather than an inert one.
        /// </summary>
        [Test]
        public void TestNoSungEndFlagSwallowsTheGestureAnyMore()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("pause at 4000", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(4000);
            });

            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            // Line 2's sung end (5000) is also where its flag used to sit. 6px to the right of it is
            // inside the old 20px grab box, so before the removal both clicks died on the flag.
            AddStep("double-click just right of line 2's old flag position", () => doubleClickStripAtX(strip().PositionOf(5000) + 6));

            AddUntilStep("the gesture reached the strip and authored a line", () => EditorBeatmap.HitObjects.Count == 3);
        }

        /// <summary>
        /// Picking a line in the left list ALWAYS brings the strip view to it. Pinned after a manual
        /// strip click, which is what disarms the strip's own playhead follow for good and used to
        /// leave list clicks seeking a caret the mapper could not see.
        /// </summary>
        [Test]
        public void TestLineListClickPansTheStripView()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("rows built", () => rows().Count == 2);

            AddStep("pause at 4500", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(4500);
            });

            AddUntilStep("strip sized", () => strip().IsLoaded && strip().DrawWidth > 0);

            AddStep("click empty strip space (disarms follow)", () =>
            {
                var q = strip().ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(q.TopLeft + new Vector2(q.Width * 0.9f, q.Height * 0.5f));
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("the view is nowhere near line 1", () => Math.Abs(viewCentre() - 1000) > 1500);

            AddStep("click row 1 in the list", () => clickRow(0));

            AddUntilStep("the strip view snapped to line 1", () => Math.Abs(viewCentre() - 1000) < 200);
            AddUntilStep("and the caret went there too", () => Math.Abs(EditorClock.CurrentTime - 1000) < 50);
        }

        private static bool isGreen(Color4 colour) => colour.G > colour.R && colour.G > colour.B;

        private static bool isRed(Color4 colour) => colour.R > colour.G && colour.R > colour.B;

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        /// <summary>The song time at the centre of the strip's view window.</summary>
        private double viewCentre() => strip().TimeAt(strip().DrawWidth / 2);

        private double wordStart() => lineAt(0).Line.Units[0].StartTime;

        private Vector2 stripPointAtX(float localX)
        {
            var q = strip().ScreenSpaceDrawQuad;
            return q.TopLeft + new Vector2(q.Width * (localX / strip().DrawWidth), q.Height * 0.5f);
        }

        private Vector2 stripPointAt(double time) => stripPointAtX(strip().PositionOf(time));

        private void doubleClickStripAtX(float localX)
        {
            InputManager.MoveMouseTo(stripPointAtX(localX));
            InputManager.Click(MouseButton.Left);
            InputManager.Click(MouseButton.Left);
        }

        /// <summary>
        /// <see cref="dragOnStrip"/> with the move and the press in SEPARATE steps, for targets only a
        /// few pixels wide. The shared helper presses in the same step it moves, which is enough for a
        /// word block (wide enough that the press still lands on it from wherever the cursor was), but
        /// a rest's edge handles (and a dotted line's) are a couple of pixels across: the press has to
        /// arrive on a frame the pointer has already settled on them, which is exactly how a real user's
        /// hand does it. <paramref name="shift"/> holds the promotion modifier down for the whole
        /// gesture, which is what the strip latches at drag start.
        /// </summary>
        private void dragStripHandle(Func<float> fromX, Func<float> toX, bool shift = false, Action? midDrag = null)
        {
            if (shift)
                AddStep("hold shift", () => InputManager.PressKey(Key.ShiftLeft));

            AddStep("settle the pointer on the edge", () => InputManager.MoveMouseTo(stripPointAtX(fromX())));
            AddStep("press the edge", () => InputManager.PressButton(MouseButton.Left));
            AddStep("travel far enough to start the drag", () => InputManager.MoveMouseTo(stripPointAtX(fromX() - 40)));
            AddStep("drag to the target", () => InputManager.MoveMouseTo(stripPointAtX(toX())));
            midDrag?.Invoke();
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            if (shift)
                AddStep("let shift go", () => InputManager.ReleaseKey(Key.ShiftLeft));
        }

        /// <summary>
        /// Press at one local X of the strip and release at another, a step (and therefore a frame)
        /// per stage. The detour past the press point is the framework's drag-start distance: the
        /// drag only begins once the mouse has travelled far enough, and only the final position
        /// decides where it lands.
        /// </summary>
        private void dragOnStrip(Func<float> fromX, Func<float> toX)
        {
            AddStep("press on the strip", () =>
            {
                InputManager.MoveMouseTo(stripPointAtX(fromX()));
                InputManager.PressButton(MouseButton.Left);
            });

            AddStep("travel far enough to start the drag", () => InputManager.MoveMouseTo(stripPointAtX(fromX() - 40)));
            AddStep("drag to the target", () => InputManager.MoveMouseTo(stripPointAtX(toX())));
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
        }

        #endregion

        #region The Delete key

        /// <summary>
        /// Delete over a WORD selection is the "remove word" button: the same op over the same
        /// selection, so the two land byte-identical maps, as one undo step each.
        /// </summary>
        [Test]
        public void TestDeleteKeyRemovesTheSelectedWordsAsTheButtonDoes()
        {
            string afterButton = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            settleTheFixtureThroughOneUndo();
            selectWordTwoOfLineOne();

            AddStep("click remove word", () => clickPanelButton("remove word"));
            AddUntilStep("the button removed it", () => lineAt(0).Line.RawText == "hello");
            AddStep("photograph the button's result", () => afterButton = snapshot());

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("the word came back", () => lineAt(0).Line.RawText == "hello world");

            selectWordTwoOfLineOne();

            pressDelete();
            AddUntilStep("the key removed it too", () => lineAt(0).Line.RawText == "hello");
            AddAssert("and left exactly the same map", () => snapshot(), () => Is.EqualTo(afterButton));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("one undo restored the word", () => lineAt(0).Line.RawText == "hello world");
        }

        /// <summary>
        /// Delete over a LINE selection is the "delete line" button, down to the predecessor
        /// inheriting the freed window.
        /// </summary>
        [Test]
        public void TestDeleteKeyDeletesTheSelectedLineAsTheButtonDoes()
        {
            string afterButton = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            settleTheFixtureThroughOneUndo();

            AddStep("select line 2", () => clickRow(1));
            AddUntilStep("line 2 active", () => state().ActiveLine.Value == lineAt(1));

            AddStep("click delete line", () => clickPanelButton("delete line"));
            AddUntilStep("the button deleted it", () => EditorBeatmap.HitObjects.Count == 1);
            AddStep("photograph the button's result", () => afterButton = snapshot());

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("the line came back", () => EditorBeatmap.HitObjects.Count == 2);

            AddStep("select line 2 again", () => clickRow(1));
            AddUntilStep("line 2 active", () => state().ActiveLine.Value == lineAt(1));
            AddAssert("no word is focused", () => state().SelectedUnitIndex.Value < 0 && state().SelectedUnitIndices.Count == 0);

            pressDelete();
            AddUntilStep("the key deleted it too", () => EditorBeatmap.HitObjects.Count == 1);
            AddAssert("and left exactly the same map", () => snapshot(), () => Is.EqualTo(afterButton));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("one undo restored the line", () => EditorBeatmap.HitObjects.Count == 2);
        }

        /// <summary>A whole multi-line section goes at once, and comes back on a SINGLE undo.</summary>
        [Test]
        public void TestDeleteKeyDeletesAWholeLineSelectionAsOneUndo()
        {
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("select line 1", () => clickRow(0));
            AddStep("ctrl+click line 2", () => clickRow(1, ctrl: true));
            AddUntilStep("both lines selected", () => state().MultiSelectedLines.Count == 2);

            pressDelete();
            AddUntilStep("the sheet is empty", () => EditorBeatmap.HitObjects.Count == 0);
            AddAssert("selection dropped with it", () =>
                state().SelectedLine.Value == null && state().MultiSelectedLines.Count == 0);

            AddStep("undo once", () => Editor.Undo());
            AddUntilStep("one undo restored both lines", () =>
                EditorBeatmap.HitObjects.Count == 2
                && lineAt(0).Line.RawText == "hello world" && lineAt(1).Line.RawText == "second line");
        }

        /// <summary>
        /// With NOTHING explicitly selected the active line is merely the one the playhead is
        /// passing through, so Delete must not eat it (or anything else).
        /// </summary>
        [Test]
        public void TestDeleteKeyWithNothingSelectedDeletesNothing()
        {
            string before = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("drop every selection", () =>
            {
                state().SelectedLine.Value = null;
                state().ClearMultiLineSelection();
                state().ClearUnitSelection();
            });

            // There IS a line under the playhead, which is exactly what must survive the press.
            AddUntilStep("following the playhead, nothing selected", () =>
                state().SelectedLine.Value == null && state().MultiSelectedLines.Count == 0
                && state().SelectedUnitIndex.Value < 0 && state().ActiveLine.Value != null);

            AddStep("photograph the map", () => before = snapshot());

            pressDelete();
            AddAssert("nothing was deleted", () => snapshot() == before && EditorBeatmap.HitObjects.Count == 2);
        }

        /// <summary>
        /// A focused line text box keeps its OWN forward delete: the box is where the key press
        /// lands, so the character goes and the selected line stays.
        /// </summary>
        [Test]
        public void TestFocusedTextBoxKeepsItsOwnDelete()
        {
            string before = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddUntilStep("rows built", () => rows().Count == 2);

            AddStep("select line 1", () => clickRow(0));
            AddUntilStep("line 1 selected", () => state().SelectedLine.Value == rows()[0].HitObject);

            AddStep("click into line 1's text box", () =>
            {
                InputManager.MoveMouseTo(textBoxOf(0));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("box focused", () => textBoxOf(0).HasFocus);

            AddStep("type a trailing character", () => textBoxOf(0).Text = "hello worldx");
            AddStep("photograph the map", () => before = snapshot());
            AddStep("step the caret back over it", () => InputManager.Key(Key.Left));

            pressDelete();
            AddUntilStep("the box lost the character", () => textBoxOf(0).Text == "hello world");
            AddAssert("the box kept focus", () => textBoxOf(0).HasFocus);
            AddAssert("the selected line survived", () =>
                snapshot() == before && EditorBeatmap.HitObjects.Count == 2 && state().SelectedLine.Value != null);
        }

        /// <summary>
        /// Record-then-commit: a tap-timing pass refuses Delete along with every other mutating
        /// action, so the sheet it is timing cannot change under it.
        /// </summary>
        [Test]
        public void TestDeleteKeyIsRefusedDuringATapPass()
        {
            string before = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());

            AddStep("select line 1", () => clickRow(0));
            AddUntilStep("line 1 selected", () => state().SelectedLine.Value == rows()[0].HitObject);

            AddStep("start a pass", () => compose().ToggleTapTiming());
            AddUntilStep("recording", () => compose().TapTiming.Active);

            // A pass starts playback, and playback hands the active line to the playhead: pause it
            // so the selection the press must NOT delete is still there to be deleted.
            AddStep("pause the pass", () => EditorClock.Stop());
            AddAssert("line 1 still selected", () => state().SelectedLine.Value == rows()[0].HitObject);
            AddStep("photograph the map", () => before = snapshot());

            pressDelete();
            AddAssert("still recording", () => compose().TapTiming.Active);
            AddAssert("mid-pass delete mutated nothing", () => snapshot() == before && EditorBeatmap.HitObjects.Count == 2);

            AddStep("cancel the pass", () => compose().TapTiming.Cancel());
            AddUntilStep("no longer recording", () => !compose().TapTiming.Active);
            AddStep("keep the clock paused", () => EditorClock.Stop());
            AddAssert("still the same selection", () => state().SelectedLine.Value == rows()[0].HitObject);

            pressDelete();
            AddUntilStep("delete works again once the pass ended", () => EditorBeatmap.HitObjects.Count == 1);
        }

        private void pressDelete() => AddStep("press delete", () => InputManager.Key(Key.Delete));

        /// <summary>
        /// Round-trips the map through one undo before a measurement. This fixture hand-builds each
        /// line with ONE unit spanning its whole text, and a restore re-interpolates those into one
        /// unit per word (exactly as a reload does), so a run made before the first undo and one
        /// made after it would start from different maps and could not be compared.
        /// </summary>
        private void settleTheFixtureThroughOneUndo()
        {
            AddStep("add a scratch line", () => TypeBeatEditorOperations.AddLine(EditorBeatmap, 6000, "scratch line"));
            AddUntilStep("three lines", () => EditorBeatmap.HitObjects.Count == 3);
            AddStep("undo it", () => Editor.Undo());
            AddUntilStep("back to two lines", () => EditorBeatmap.HitObjects.Count == 2);
        }

        /// <summary>
        /// Selects line 1 and focuses its second word, in that order and each confirmed: the word
        /// selection is dropped whenever the ACTIVE LINE changes, so focusing a word before the
        /// line has settled would leave nothing selected.
        /// </summary>
        private void selectWordTwoOfLineOne()
        {
            AddStep("select line 1", () => clickRow(0));
            AddUntilStep("line 1 active", () => state().ActiveLine.Value == lineAt(0));
            AddStep("focus word 2", () => state().SelectUnit(1));
            AddAssert("word 2 focused", () => state().SelectedUnitIndex.Value == 1);
        }

        /// <summary>Every persisted field of the whole sheet, for comparing two edits' outcomes.</summary>
        private string snapshot() => string.Join("\n", TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(o =>
            $"{o.LineIndex}|{o.Granularity}|{o.Line.RawText}|{o.Line.StartTime}|{o.Line.SingEndTime}|{o.Line.EndTime}|{o.Line.SealGraceMs}|"
            + string.Join(";", o.Line.Units.Select(u => $"{u.Text}@{u.StartTime}-{u.EndTime}[{string.Join(',', u.SyllableBoundaries)}]"))));

        private typebeat.Game.Graphics.UserInterface.OsuTextBox textBoxOf(int index)
            => rows()[index].ChildrenOfType<typebeat.Game.Graphics.UserInterface.OsuTextBox>().Single();

        #endregion
    }
}
