// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The BACKING VOCAL edits (backlog 445): the text field, the lane's move / resize / anchor drags,
    /// and the line edits that have to carry backing words with them. Every one keeps the words inside
    /// their line's window and in start order, never touches a typed word, and reloads exactly as the
    /// editor held it (<see cref="assertReloadStable"/> compares the backing words too).
    /// </summary>
    public partial class TypeBeatEditorOperationsTest
    {
        private static EditorBeatmap createBeatmapWithBacking()
        {
            var editorBeatmap = createBeatmap();

            // Line 1 is [3000..6000], sung to 5500: "gamma" 3000-4200, "delta" 4300-5500.
            Assert.That(TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, lineAt(editorBeatmap, 1), "ooh yeah"), Is.True);
            return editorBeatmap;
        }

        [Test]
        public void BackingTextSpreadsNewWordsAcrossTheSungSpan()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var line = lineAt(editorBeatmap, 1).Line;

            Assert.That(line.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "ooh", "yeah" }));
            Assert.That(line.BackingVocals[0].StartTime, Is.EqualTo(3000), "the first word starts with the line");
            Assert.That(line.BackingVocals[^1].EndTime, Is.EqualTo(5500), "and the last ends with its sung end");
            Assert.That(line.BackingVocals.All(w => w.Anchor == null), "a new word sits on its default place");

            // The typed line is untouched.
            Assert.That(line.RawText, Is.EqualTo("gamma delta"));
            Assert.That(line.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (3000.0, 4200.0), (4300.0, 5500.0) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void RetypingBackingTextKeepsTheTimingOfTheWordsItReplaces()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);

            TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, hitObject, 0, 3600);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 0, 0.1);
            var moved = hitObject.Line.BackingVocals[0];

            Assert.That(TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "  aah   yeah  woo "), Is.True);

            var words = hitObject.Line.BackingVocals;
            Assert.That(words.Select(w => w.Text), Is.EqualTo(new[] { "aah", "yeah", "woo" }));
            Assert.That(words[0], Is.EqualTo(moved with { Text = "aah" }), "the first word keeps its time and its anchor");
            Assert.That(words[2].StartTime, Is.GreaterThanOrEqualTo(words[1].EndTime), "a new word goes after the last kept one");
            Assert.That(TypeBeatEditorOperations.BackingVocalText(hitObject.Line), Is.EqualTo("aah yeah woo"));

            // The same text again changes nothing, and an empty text removes them all.
            Assert.That(TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "aah yeah woo"), Is.False);
            Assert.That(TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, " "), Is.True);
            Assert.That(hitObject.Line.BackingVocals, Is.Empty);

            assertReloadStable(editorBeatmap);
        }

        /// <summary>Line 1 ([3000..6000]) with the given backing words, each at its own times.</summary>
        private static TypeBeatHitObject lineWithBacking(EditorBeatmap editorBeatmap, params (string Text, double Start, double End)[] words)
        {
            var hitObject = lineAt(editorBeatmap, 1);

            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, string.Join(' ', words.Select(w => w.Text)));

            // From the last one, so none is dragged past one still to be placed.
            for (int i = words.Length - 1; i >= 0; i--)
                TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, i, words[i].Start, words[i].End);

            Assert.That(timesOf(hitObject), Is.EqualTo(words));
            return hitObject;
        }

        private static (string, double, double)[] timesOf(TypeBeatHitObject hitObject) => hitObject.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime)).ToArray();

        [Test]
        public void AWordTypedIntoOrOutOfTheBackingTextLeavesTheOthersWhereTheyAre()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3000, 3400), ("my", 3600, 3900), ("yeah", 4500, 5000));

            // Out of the middle, which leaves a gap.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "ooh yeah");
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 3400d), ("yeah", 4500d, 5000d) }));

            // Into a gap, as long as the word before it at most.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "ooh your yeah");
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 3400d), ("your", 3400d, 3800d), ("yeah", 4500d, 5000d) }));

            // No room before the first word: it gives up its first half.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "hey ooh your yeah");
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("hey", 3000d, 3200d), ("ooh", 3200d, 3400d), ("your", 3400d, 3800d), ("yeah", 4500d, 5000d) }));

            // Two words reworded into one share their time, and the ones around them stay.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "hey la yeah");
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("hey", 3000d, 3200d), ("la", 3200d, 3800d), ("yeah", 4500d, 5000d) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AWordTypedBetweenTwoTouchingBackingWordsHalvesTheFirst()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3000, 3400), ("yeah", 3400, 3800));

            Assert.That(TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3300), Is.True);
            Assert.That(TypeBeatEditorOperations.BackingVocalText(hitObject.Line), Is.EqualTo("oo|h yeah"));

            // The piece in the half that goes hands its letters to the one before it.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "ooh my yeah");
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 3200d), ("my", 3200d, 3400d), ("yeah", 3400d, 3800d) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AWordTypedBetweenTwoOverlappingBackingWordsKeepsBothAsTheyAre()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3000, 4000), ("yeah", 3400, 4400));

            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "ooh my yeah");
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 4000d), ("my", 3200d, 3400d), ("yeah", 3400d, 4400d) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void ABackingWordMovedPastAnotherReordersThemAndStopsAtTheLine()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);
            double secondStart = hitObject.Line.BackingVocals[1].StartTime;
            double oohLength = hitObject.Line.BackingVocals[0].EndTime - hitObject.Line.BackingVocals[0].StartTime;

            // Past the next word's start (backlog 460): the two swap places, the line list spells them
            // in the new order, and the move says where its word went. Its length is kept to the line's end.
            Assert.That(TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, hitObject, 0, 5000), Is.EqualTo(1));
            Assert.That(hitObject.Line.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "yeah", "ooh" }));
            Assert.That(hitObject.Line.BackingVocals[1].StartTime, Is.EqualTo(6000 - oohLength).Within(1e-6));
            Assert.That(hitObject.Line.BackingVocals[1].EndTime, Is.EqualTo(6000).Within(1e-6));
            Assert.That(TypeBeatEditorOperations.BackingSuffix(hitObject.Line), Is.EqualTo(" (yeah ooh)"));

            // A start resized back past it reorders them again; before the line, it stops at its start.
            Assert.That(TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 1, 1000, 3500), Is.EqualTo(0));
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime)).First(), Is.EqualTo(("ooh", 3000d, 3500d)));
            Assert.That(TypeBeatEditorOperations.BackingSuffix(hitObject.Line), Is.EqualTo(" (ooh yeah)"));

            // An end before the start is held a minimum span after it; an end past the line, at its end.
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 1, secondStart, secondStart - 500);
            Assert.That(hitObject.Line.BackingVocals[1].EndTime, Is.EqualTo(secondStart + BackingVocals.MIN_SPAN_MS));
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 1, secondStart, 9999);
            Assert.That(hitObject.Line.BackingVocals[1].EndTime, Is.EqualTo(6000));

            // A rigid move keeps the word's length where the line has room for it.
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 1, 4000, 4400);
            TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, hitObject, 1, 5900);
            Assert.That(hitObject.Line.BackingVocals[1].StartTime, Is.EqualTo(5600));
            Assert.That(hitObject.Line.BackingVocals[1].EndTime, Is.EqualTo(6000));

            // None of it moved a typed word.
            Assert.That(hitObject.Line.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (3000.0, 4200.0), (4300.0, 5500.0) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AnAnchorIsStoredRoundedAndDoubleClickPutsItBack()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);

            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 1, 0.123456);
            Assert.That(hitObject.Line.BackingVocals[1].Anchor, Is.EqualTo(0.1235));
            Assert.That(BackingVocals.AnchorOf(hitObject.Line.BackingVocals, 1), Is.EqualTo(0.1235));
            Assert.That(BackingVocals.AnchorOf(hitObject.Line.BackingVocals, 0), Is.EqualTo(0.25), "the other word keeps its default place");

            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 1, 7);
            Assert.That(hitObject.Line.BackingVocals[1].Anchor, Is.EqualTo(1), "an anchor never leaves the line");

            assertReloadStable(editorBeatmap);

            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 1, null);
            Assert.That(hitObject.Line.BackingVocals[1].Anchor, Is.Null);
            Assert.That(BackingVocals.AnchorOf(hitObject.Line.BackingVocals, 1), Is.EqualTo(0.75));

            TypeBeatEditorOperations.RemoveBackingVocal(editorBeatmap, hitObject, 0);
            Assert.That(hitObject.Line.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "yeah" }));
            Assert.That(BackingVocals.AnchorOf(hitObject.Line.BackingVocals, 0), Is.EqualTo(0.5), "a lone word sits in the middle");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void EachBackingEditIsOneUndoStep()
        {
            using var editorBeatmap = createBeatmapWithBacking();
            using var handler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());
            var before = lineAt(editorBeatmap, 1).Line.BackingVocals.ToArray();

            TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, lineAt(editorBeatmap, 1), 1, 5200);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, lineAt(editorBeatmap, 1), 1, 0.9);
            var after = lineAt(editorBeatmap, 1).Line.BackingVocals.ToArray();
            Assert.That(after, Is.Not.EqualTo(before));

            // Undo goes through the map's own encoding, so this is the save path's round trip too.
            handler.RestoreState(-1);
            handler.RestoreState(-1);
            Assert.That(lineAt(editorBeatmap, 1).Line.BackingVocals, Is.EqualTo(before));

            handler.RestoreState(2);
            Assert.That(lineAt(editorBeatmap, 1).Line.BackingVocals, Is.EqualTo(after));
        }

        [Test]
        public void ABoundaryDragKeepsBothLinesBackingWordsInsideTheirWindows()
        {
            var editorBeatmap = createBeatmapWithBacking();

            // Drag line 1's start past its first backing word: the word is held at the new start.
            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 3500);

            var line = lineAt(editorBeatmap, 1).Line;
            Assert.That(line.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "ooh", "yeah" }));
            Assert.That(line.BackingVocals.All(w => w.StartTime >= 3500 && w.EndTime <= line.EndTime));

            // Then left over line 0's: that line's window ends there now, so its word is held inside it.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, lineAt(editorBeatmap, 0), "hey");
            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 2000);

            var previous = lineAt(editorBeatmap, 0).Line;
            Assert.That(previous.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime)), Is.EqualTo(new[] { ("hey", 1000d, 2000d) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SplittingALineHandsEachHalfTheBackingWordsSungInIt()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);

            // "ooh" at 3000, "yeah" placed in the second half, each at a place of its own on the stage.
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 0, 3100, 3400);
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 1, 4600, 5000);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 0, 0.25);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 1, 0.6);

            TypeBeatEditorOperations.SplitLine(editorBeatmap, hitObject, 1);

            var first = lineAt(editorBeatmap, 1).Line;
            var second = lineAt(editorBeatmap, 2).Line;

            Assert.That(first.RawText, Is.EqualTo("gamma"));
            Assert.That(second.RawText, Is.EqualTo("delta"));
            Assert.That(first.BackingVocals.Select(w => (w.Text, w.StartTime)), Is.EqualTo(new[] { ("ooh", 3100.0) }));
            Assert.That(second.BackingVocals.Select(w => (w.Text, w.StartTime)), Is.EqualTo(new[] { ("yeah", 4600.0) }));

            // Where the mapper put them, whichever half they are in.
            Assert.That(first.BackingVocals[0].Anchor, Is.EqualTo(0.25));
            Assert.That(second.BackingVocals[0].Anchor, Is.EqualTo(0.6));

            assertReloadStable(editorBeatmap);

            // And merging the halves back joins them in order, still there.
            TypeBeatEditorOperations.MergeWithNext(editorBeatmap, lineAt(editorBeatmap, 1));

            var merged = lineAt(editorBeatmap, 1).Line;
            Assert.That(merged.BackingVocals.Select(w => (w.Text, w.StartTime)), Is.EqualTo(new[] { ("ooh", 3100.0), ("yeah", 4600.0) }));
            Assert.That(merged.BackingVocals.Select(w => w.Anchor), Is.EqualTo(new double?[] { 0.25, 0.6 }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void MergingKeepsTheNextLinesBackingWords()
        {
            var editorBeatmap = createBeatmapWithBacking();

            TypeBeatEditorOperations.MergeWithNext(editorBeatmap, lineAt(editorBeatmap, 0));

            var merged = lineAt(editorBeatmap, 0).Line;
            Assert.That(merged.RawText, Is.EqualTo("alpha beta gamma delta"));
            Assert.That(merged.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "ooh", "yeah" }));
            Assert.That(merged.BackingVocals[0].StartTime, Is.EqualTo(3000));

            assertReloadStable(editorBeatmap);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ALineAddedBeforeABackingWordTakesIt(bool pasted)
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);
            var copied = TypeBeatEditorOperations.CopyLineTimings(new[] { hitObject }).Lines.Single();

            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 1, 5600, 5900);
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 0, 3100, 3400);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 1, 0.6);

            var added = pasted
                ? TypeBeatEditorOperations.InsertCopiedLine(editorBeatmap, 5000, copied)
                : TypeBeatEditorOperations.AddLine(editorBeatmap, 5000);

            Assert.That(lineAt(editorBeatmap, 2), Is.SameAs(added));
            Assert.That(spans(lineAt(editorBeatmap, 1)), Is.EqualTo(new[] { ("ooh", 3100.0, 3400.0) }));

            // Sung at its own time in the new line, beside the words a copied line brought.
            Assert.That(spans(added!), Does.Contain(("yeah", 5600.0, 5900.0)));
            Assert.That(added!.Line.BackingVocals.Single(w => w.StartTime == 5600).Anchor, Is.EqualTo(0.6));
            Assert.That(added!.Line.BackingVocals, Has.Count.EqualTo(pasted ? 3 : 1));

            assertReloadStable(editorBeatmap);

            static (string, double, double)[] spans(TypeBeatHitObject o) => o.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime)).ToArray();
        }

        [Test]
        public void AShortLinePastedAtTheEndStillHoldsTheBackingWordItTakes()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var last = lineAt(editorBeatmap, editorBeatmap.HitObjects.Count - 1);
            double end = last.Line.EndTime;

            Assert.That(TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, last, "echo"), Is.True);
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, last, 0, end - 200, end);

            var copied = new LyricTimingClipboard.LineTimings
            {
                Units = { new LyricTimingClipboard.UnitSpan { Start = 0, End = 100, Text = "hi" } },
                SingEndOffset = 100,
                Granularity = TimingGranularity.Word,
            };

            var added = TypeBeatEditorOperations.InsertCopiedLine(editorBeatmap, end - 1000, copied);

            Assert.That(added!.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime)), Is.EqualTo(new[] { ("echo", end - 200, end) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void ShorteningTheLastLinesWordsLeavesItsBackingWordsAlone()
        {
            var editorBeatmap = createBeatmap();
            var last = lineAt(editorBeatmap, 2);

            // "omega" 6000-7000, with an echo after it.
            Assert.That(TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, last, "echo"), Is.True);
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, last, 0, 7500, 7900);

            TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, last, 0, 6000, 6400);
            assertEcho("the word shortened");

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, last, 0, "psi"), Is.True);
            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, last, 1), Is.True);
            assertEcho("a word added and removed");

            void assertEcho(string what)
            {
                Assert.That(last.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime)), Is.EqualTo(new[] { ("echo", 7500d, 7900d) }), what);
                assertReloadStable(editorBeatmap);
            }
        }

        [Test]
        public void ShiftingTheMapMovesTheBackingWordsWithIt()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var before = lineAt(editorBeatmap, 1).Line.BackingVocals.Select(w => (w.StartTime, w.EndTime)).ToArray();

            TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, 100);

            Assert.That(lineAt(editorBeatmap, 1).Line.BackingVocals.Select(w => (w.StartTime, w.EndTime)), Is.EqualTo(before.Select(t => (t.StartTime + 100, t.EndTime + 100))));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void ALinePastedWholeBringsItsBackingWords()
        {
            var editorBeatmap = createBeatmapWithBacking();
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, lineAt(editorBeatmap, 1), 0, 0.2);
            var source = lineAt(editorBeatmap, 1).Line.BackingVocals;

            var payload = TypeBeatEditorOperations.CopyLineTimings(new[] { lineAt(editorBeatmap, 1) });
            var copied = payload.Lines.Single().Backing;

            Assert.That(copied, Is.Not.Null);
            Assert.That(copied!.Select(b => (b.Text, b.Start, b.Anchor)), Is.EqualTo(new[] { ("ooh", 0.0, (double?)0.2), ("yeah", source[1].StartTime - 3000, null) }));

            // Over line 0 ([1000..3000]): the words land at the same offsets from its start, inside its window.
            TypeBeatEditorOperations.PasteLine(editorBeatmap, new[] { lineAt(editorBeatmap, 0) }, payload);

            var pasted = lineAt(editorBeatmap, 0).Line;
            Assert.That(pasted.RawText, Is.EqualTo("gamma delta"));
            Assert.That(pasted.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "ooh", "yeah" }));
            Assert.That(pasted.BackingVocals[0].StartTime, Is.EqualTo(1000));
            Assert.That(pasted.BackingVocals[0].Anchor, Is.EqualTo(0.2));
            Assert.That(pasted.BackingVocals.All(w => w.StartTime >= pasted.StartTime && w.EndTime <= pasted.EndTime));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddWordOnTheBackingTrackAddsABackingWordAtThePlayhead()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);
            string typed = hitObject.Line.RawText;

            int at = TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, hitObject, 3500);

            Assert.That(hitObject.Line.BackingVocals[at], Is.EqualTo(new BackingVocal(TypeBeatEditorOperations.NEW_WORD_TEXT, 3500, 3500 + TypeBeatEditorOperations.NEW_BACKING_WORD_MS)));
            Assert.That(hitObject.Line.BackingVocals.Select(w => w.StartTime), Is.Ordered);
            Assert.That(hitObject.Line.RawText, Is.EqualTo(typed));

            // A playhead outside the line puts it after the last one, held inside the window.
            double lastEnd = hitObject.Line.BackingVocals[^1].EndTime;
            at = TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, hitObject, 100);
            Assert.That(at, Is.EqualTo(hitObject.Line.BackingVocals.Count - 1));
            Assert.That(hitObject.Line.BackingVocals[at].StartTime, Is.EqualTo(Math.Min(lastEnd, 6000 - BackingVocals.MIN_SPAN_MS)));
            Assert.That(hitObject.Line.BackingVocals[at].EndTime, Is.LessThanOrEqualTo(6000));

            Assert.That(TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, hitObject, 3500, "two words"), Is.EqualTo(-1));

            assertReloadStable(editorBeatmap);
        }

        [TestCase("hello (oh oh)", "hello", false, "hello", "oh oh")]
        [TestCase("hello (oh  (yeah))", "hello", false, "hello", "oh  (yeah)")]
        [TestCase("hello", "hello", true, "hello", "")]
        [TestCase("hello there", "hello", true, "hello there", "")]
        [TestCase("hello there", "hello", false, "hello there", null)]
        [TestCase("(whole line)", "x", false, "(whole line)", null)]
        [TestCase("hey (you) (yeah)", "hey (you)", true, "hey (you)", "yeah")]
        [TestCase("hey (you)", "hey (you)", false, "hey (you)", null)]
        [TestCase("hey (they) said", "hey", false, "hey (they) said", null)]
        [TestCase("hello (ooh yeah) there", "hello", true, "hello there", "ooh yeah")]
        [TestCase("hello (ooh yeah), there", "hello", true, "hello, there", "ooh yeah")]
        [TestCase("hey (they) said (ooh) so", "hey (they) said", true, "hey (they) said so", "ooh")]
        [TestCase("hey (they) say", "hey (they) said", true, "hey (they) say", "")]
        [TestCase("hello \uFF08oh oh\uFF09", "hello", false, "hello", "oh oh")]
        [TestCase("hello \uFF08oh oh\uFF09 there", "hello", true, "hello there", "oh oh")]
        public void TheLineListSplitsATrailingBracketIntoBackingVocals(string text, string lineText, bool hadBacking, string main, string? backing)
            => Assert.That(TypeBeatEditorOperations.SplitBackingSuffix(text, lineText, hadBacking), Is.EqualTo((main, backing)));

        [Test]
        public void AWordAddedBehindTheClosingBracketLeavesTheBackingWordsAlone()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);
            var backing = hitObject.Line.BackingVocals;

            Assert.That(TypeBeatEditorOperations.SetLineBoxText(editorBeatmap, hitObject, "gamma delta (ooh yeah) there", original: false), Is.True);
            Assert.That(hitObject.Line.RawText, Is.EqualTo("gamma delta there"));
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(backing));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TheLineListShowsBackingVocalsInBracketsOnlyWhenThereAreAny()
        {
            var editorBeatmap = createBeatmapWithBacking();

            Assert.That(TypeBeatEditorOperations.BackingSuffix(lineAt(editorBeatmap, 1).Line), Is.EqualTo(" (ooh yeah)"));
            Assert.That(TypeBeatEditorOperations.BackingSuffix(lineAt(editorBeatmap, 0).Line), Is.Empty);
        }

        [Test]
        public void SeveralBackingWordsGoAsOneStep()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);
            TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, hitObject, 5800, "hey");
            var handler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());

            TypeBeatEditorOperations.RemoveBackingVocals(editorBeatmap, hitObject, new[] { 0, 2, 9 });

            Assert.That(hitObject.Line.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "yeah" }));
            assertReloadStable(editorBeatmap);

            handler.RestoreState(-1);
            Assert.That(lineAt(editorBeatmap, 1).Line.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "ooh", "yeah", "hey" }), "one undo");
        }

        [Test]
        public void AGroupMovesRigidlyAndPassesTheWordsOutsideIt()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var hitObject = lineAt(editorBeatmap, 1);

            // ooh 3000.., a word outside the group at 3100, yeah ..5500.
            TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, hitObject, 3100, "hey");
            var before = hitObject.Line.BackingVocals.ToArray();
            Assert.That(before.Select(w => w.Text), Is.EqualTo(new[] { "ooh", "hey", "yeah" }));
            int[] group = { 0, 2 };
            BackingVocal word(string text) => hitObject.Line.BackingVocals.Single(w => w.Text == text);

            // "ooh" passes "hey" (backlog 460): the order changes, and the move says where its words went.
            int[] at = TypeBeatEditorOperations.MoveBackingVocals(editorBeatmap, hitObject, before, group, 200);
            Assert.That(hitObject.Line.BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { "hey", "ooh", "yeah" }));
            Assert.That(at, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(at.Select(i => (hitObject.Line.BackingVocals[i].StartTime, hitObject.Line.BackingVocals[i].EndTime)),
                Is.EqualTo(group.Select(i => (before[i].StartTime + 200, Math.Min(6000, before[i].EndTime + 200)))));
            Assert.That(word("hey"), Is.EqualTo(before[1]), "the word outside the group never moves");

            // Always measured from where the drag began, so dragging back puts the order back.
            at = TypeBeatEditorOperations.MoveBackingVocals(editorBeatmap, hitObject, before, group, 0);
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(before));
            Assert.That(at, Is.EqualTo(group));

            // Far later: held where the group's last word, keeping its length, meets the line's end;
            // far earlier: held at the line's start.
            TypeBeatEditorOperations.MoveBackingVocals(editorBeatmap, hitObject, before, group, 9000);
            Assert.That(word("yeah").EndTime, Is.EqualTo(6000).Within(1e-6));
            Assert.That(word("yeah").StartTime - word("ooh").StartTime, Is.EqualTo(before[2].StartTime - before[0].StartTime).Within(1e-6), "rigid");

            TypeBeatEditorOperations.MoveBackingVocals(editorBeatmap, hitObject, before, group, -9000);
            Assert.That(word("ooh").StartTime, Is.EqualTo(3000));
            Assert.That(word("hey"), Is.EqualTo(before[1]));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AGroupsEdgeResizesEveryWordOfItByTheSameDistance()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3100, 3500), ("hey", 3600, 3800), ("yeah", 4500, 5000));
            var before = hitObject.Line.BackingVocals.ToArray();
            int[] group = { 0, 2 };

            Assert.That(TypeBeatEditorOperations.ResizeBackingVocals(editorBeatmap, hitObject, before, group, 200, end: true), Is.EqualTo(group));
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3100d, 3700d), ("hey", 3600d, 3800d), ("yeah", 4500d, 5200d) }));

            // Held back where the first of them can go no further: the line's end, the shortest a word may be, the line's start.
            TypeBeatEditorOperations.ResizeBackingVocals(editorBeatmap, hitObject, before, group, 9000, end: true);
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3100d, 4500d), ("hey", 3600d, 3800d), ("yeah", 4500d, 6000d) }));

            TypeBeatEditorOperations.ResizeBackingVocals(editorBeatmap, hitObject, before, group, -9000, end: true);
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3100d, 3130d), ("hey", 3600d, 3800d), ("yeah", 4500d, 4630d) }));

            TypeBeatEditorOperations.ResizeBackingVocals(editorBeatmap, hitObject, before, group, -9000, end: false);
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 3500d), ("hey", 3600d, 3800d), ("yeah", 4400d, 5000d) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AResizedSubdividedWordKeepsItsDividers()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3100, 3500), ("yeah", 4500, 5000));
            TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3400);

            TypeBeatEditorOperations.ResizeBackingVocals(editorBeatmap, hitObject, hitObject.Line.BackingVocals.ToArray(), new[] { 0, 1, 2 }, -9000, end: true);
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.StartTime, w.EndTime)), Is.EqualTo(new[] { (3100d, 3400d), (3400d, 3430d), (4500d, 4930d) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void ASharedEdgeMovesBothBackingWords()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3000, 3500), ("yeah", 3500, 4000));

            Assert.That(TypeBeatEditorOperations.SetSharedBackingBoundary(editorBeatmap, hitObject, 0, 1, 3700), Is.EqualTo((0, 1)));
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 3700d), ("yeah", 3700d, 4000d) }));

            TypeBeatEditorOperations.SetSharedBackingBoundary(editorBeatmap, hitObject, 0, 1, 9000);
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 3970d), ("yeah", 3970d, 4000d) }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TwoBackingWordsJoinIntoOneSubdividedWord()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3000, 3500), ("hey", 3200, 4200), ("yeah", 4000, 4400));
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 2, 0.1);

            // The first still sounds when the second begins.
            Assert.That(TypeBeatEditorOperations.MergeBackingVocals(editorBeatmap, hitObject, 0, 1), Is.EqualTo(-1));

            // The first is held until the second begins, and the word sung over both comes after them.
            Assert.That(TypeBeatEditorOperations.MergeBackingVocals(editorBeatmap, hitObject, 0, 2), Is.EqualTo(0));
            Assert.That(TypeBeatEditorOperations.BackingVocalText(hitObject.Line), Is.EqualTo("ooh|yeah hey"));
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3000d, 4000d), ("yeah", 4000d, 4400d), ("hey", 3200d, 4200d) }));
            Assert.That(hitObject.Line.BackingVocals[1].Anchor, Is.EqualTo(0.1));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void CopiedBackingWordsPasteIntoAnotherLine()
        {
            var editorBeatmap = createBeatmapWithBacking();
            var source = lineAt(editorBeatmap, 1);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, source, 1, 0.9);
            var copied = source.Line.BackingVocals;

            var payload = TypeBeatEditorOperations.CopyBackingVocals(source, new[] { 1, 0 })!;
            Assert.That(payload.LineOffset, Is.EqualTo(copied[0].StartTime - 3000));

            // Through the clipboard's own text, as the editor carries it; the line parse does not take it.
            string text = LyricTimingClipboard.Serialize(payload);
            payload = LyricTimingClipboard.TryParseBacking(text)!;
            Assert.That(LyricTimingClipboard.TryParse(text), Is.EqualTo(((LyricTimingClipboard.LineTimingsPayload?)null, (LyricTimingClipboard.UnitTimingsPayload?)null)));

            // Line 0 is [1000..3000]: with the playhead outside it the run sits where it sat in its own line.
            var target = lineAt(editorBeatmap, 0);
            int[] pasted = TypeBeatEditorOperations.PasteBackingVocals(editorBeatmap, target, 99999, payload)!;

            Assert.That(pasted, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(target.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.Anchor)), Is.EqualTo(new[]
            {
                ("ooh", 1000 + copied[0].StartTime - 3000, (double?)null), ("yeah", 1000 + copied[1].StartTime - 3000, (double?)0.9),
            }));
            Assert.That(target.Line.BackingVocals.All(w => w.EndTime <= 3000), "fitted into the line");
            Assert.That(target.Line.RawText, Is.EqualTo("alpha beta"));

            // At the playhead, beside the words already there.
            pasted = TypeBeatEditorOperations.PasteBackingVocals(editorBeatmap, target, 1500, payload)!;
            Assert.That(target.Line.BackingVocals, Has.Count.EqualTo(4));
            Assert.That(pasted.Select(i => target.Line.BackingVocals[i].Text), Is.EqualTo(new[] { "ooh", "yeah" }));
            Assert.That(target.Line.BackingVocals[pasted[0]].StartTime, Is.EqualTo(1500));

            // A run whose words would start past the line pastes nothing.
            int before = target.Line.BackingVocals.Count;
            Assert.That(TypeBeatEditorOperations.PasteBackingVocals(editorBeatmap, target, 2990, payload), Is.Null);
            Assert.That(target.Line.BackingVocals, Has.Count.EqualTo(before));

            assertReloadStable(editorBeatmap);
        }

        // Backlog 452: "ha" on line 1 ([3000..6000]), sung 3000..4000.
        private static EditorBeatmap beatmapWithHa(out TypeBeatHitObject hitObject)
        {
            var editorBeatmap = createBeatmapWithBacking();
            hitObject = lineAt(editorBeatmap, 1);
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "ha");
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 0, 3000, 4000);
            return editorBeatmap;
        }

        [Test]
        public void StampingABackingWordMovesItsStartOrPastItsEndAllOfIt()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);

            Assert.That(TypeBeatEditorOperations.StampBackingVocalStart(editorBeatmap, hitObject, 0, 3300), Is.Zero);
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("ha", 3300, 4000) }), "the end stays");

            TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3600);
            TypeBeatEditorOperations.StampBackingVocalStart(editorBeatmap, hitObject, 1, 4100);
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.StartTime, w.EndTime, w.Joined)), Is.EqualTo(new[] { (4100.0, 4400.0, false), (4400.0, 4800.0, true) }));

            Assert.That(hitObject.Line.RawText, Is.EqualTo("gamma delta"), "the typed line is untouched");
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void QuantizingBackingWordsSnapsEdgesAndDividers()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            double snap(double time) => Math.Round(time / 250) * 250;

            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "ha ooh");
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 0, 3210, 4030);
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 1, 4410, 4700);
            TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3480);

            Assert.That(TypeBeatEditorOperations.QuantizeBackingVocals(editorBeatmap, hitObject, new[] { 0 }, snap), Is.EqualTo(new[] { 0 }));
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.StartTime, w.EndTime, w.Joined)),
                Is.EqualTo(new[] { (3250.0, 3500.0, false), (3500.0, 4000.0, true), (4410.0, 4700.0, false) }), "only the selected word");

            Assert.That(hitObject.Line.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (3000.0, 4200.0), (4300.0, 5500.0) }), "the typed words are untouched");
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void QuantizingALineSnapsItsBackingWordsToo()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineWithBacking(editorBeatmap, ("ooh", 3210, 4030), ("yeah", 4410, 4700));
            double snap(double time) => Math.Round(time / 250) * 250;

            Assert.That(TypeBeatEditorOperations.QuantizeLines(editorBeatmap, new[] { hitObject }, snap), Is.True);
            Assert.That(hitObject.Line.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (3000d, 4250d), (4250d, 5500d) }));
            Assert.That(timesOf(hitObject), Is.EqualTo(new[] { ("ooh", 3250d, 4000d), ("yeah", 4500d, 4750d) }));

            // Backing words alone off the grid count as a change as well.
            Assert.That(TypeBeatEditorOperations.QuantizeLines(editorBeatmap, new[] { hitObject }, snap), Is.False);
            TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, hitObject, 0, 3300);
            Assert.That(TypeBeatEditorOperations.QuantizeLines(editorBeatmap, new[] { hitObject }, snap), Is.True);

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SubdividingCutsTheWordAtTheCaret()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 0, 0.2);

            Assert.That(TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3300), Is.True);

            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[]
            {
                new BackingVocal("h", 3000, 3300, 0.2),
                new BackingVocal("a", 3300, 4000, null, true),
            }));
            Assert.That(TypeBeatEditorOperations.BackingSuffix(hitObject.Line), Is.EqualTo(" (h|a)"));
            Assert.That(hitObject.Line.RawText, Is.EqualTo("gamma delta"), "the typed line is untouched");
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SubdividingWithoutACaretBisectsTheWidestPiece()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "abcd");

            Assert.That(TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, null), Is.True);
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.Text, w.StartTime)), Is.EqualTo(new[] { ("ab", 3000d), ("cd", 3500d) }));

            // The divider moved early, so the widest piece is the second one.
            TypeBeatEditorOperations.SetBackingSubdivision(editorBeatmap, hitObject, 1, 3300);

            Assert.That(TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, null), Is.True);
            Assert.That(TypeBeatEditorOperations.BackingVocalText(hitObject.Line), Is.EqualTo("ab|c|d"));
        }

        [Test]
        public void AOneLetterPieceCannotBeCut()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "h|a");
            var before = hitObject.Line.BackingVocals;

            Assert.That(TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3200), Is.False);
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(before));
        }

        [Test]
        public void ACutMayFallUnderAWordSungOverIt()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "ha yo");
            TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, hitObject, 1, 3200);

            // "yo" is sung over "ha" from 3200 (backlog 460), so the caret past its start still cuts "ha"
            // there: the words are ordered by where each word starts, and "yo" stays after both pieces.
            Assert.That(TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3800), Is.True);
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.Joined)),
                Is.EqualTo(new[] { ("h", 3000d, false), ("a", 3800d, true), ("yo", 3200d, false) }));
            Assert.That(BackingVocals.Tracks(hitObject.Line.BackingVocals), Is.EqualTo(new[] { 0, 0, 1 }), "and it is drawn on a track of its own");
            Assert.That(TypeBeatEditorOperations.BackingSuffix(hitObject.Line), Is.EqualTo(" (h|a yo)"));
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TheWholeWordMovesResizesAndGoesTogether()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3300);

            // Either piece addresses the word.
            TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, hitObject, 1, 3500);
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.StartTime, w.EndTime, w.Joined)),
                Is.EqualTo(new[] { (3500d, 3800d, false), (3800d, 4500d, true) }));

            // An edge stops short of the divider, which stays put.
            TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, hitObject, 0, 3790, 3810);
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.StartTime, w.EndTime)),
                Is.EqualTo(new[] { (3800d - BackingVocals.MIN_SPAN_MS, 3800d), (3800d, 3800d + BackingVocals.MIN_SPAN_MS) }));

            var payload = TypeBeatEditorOperations.CopyBackingVocals(hitObject, new[] { 1 })!;
            Assert.That(payload.Words.Select(w => (w.Text, w.Joined)), Is.EqualTo(new[] { ("h", false), ("a", true) }), "copying one piece copies the word");

            TypeBeatEditorOperations.RemoveBackingVocals(editorBeatmap, hitObject, new[] { 1 });
            Assert.That(hitObject.Line.BackingVocals, Is.Empty);
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void CopiedPiecesPasteAsOneWord()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3300);

            string text = LyricTimingClipboard.Serialize(TypeBeatEditorOperations.CopyBackingVocals(hitObject, new[] { 0 })!);
            var target = lineAt(editorBeatmap, 0);
            TypeBeatEditorOperations.PasteBackingVocals(editorBeatmap, target, 1200, LyricTimingClipboard.TryParseBacking(text)!);

            Assert.That(target.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.Joined)), Is.EqualTo(new[] { ("h", 1200d, false), ("a", 1500d, true) }));
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TheDividerMovesAndComesBackOut()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3300);

            TypeBeatEditorOperations.SetBackingSubdivision(editorBeatmap, hitObject, 1, 3600);
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.StartTime, w.EndTime)), Is.EqualTo(new[] { (3000d, 3600d), (3600d, 4000d) }));

            TypeBeatEditorOperations.SetBackingSubdivision(editorBeatmap, hitObject, 1, 99999);
            Assert.That(hitObject.Line.BackingVocals[1].StartTime, Is.EqualTo(4000 - BackingVocals.MIN_SPAN_MS));

            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 0, 0.1);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 1, 0.9);
            TypeBeatEditorOperations.RemoveBackingSubdivision(editorBeatmap, hitObject, 1);
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("ha", 3000, 4000, 0.1) }));
        }

        [Test]
        public void UnsubdividingMergesTheNarrowestPair()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "a|b|c");
            TypeBeatEditorOperations.SetBackingSubdivision(editorBeatmap, hitObject, 2, 3900);
            TypeBeatEditorOperations.SetBackingSubdivision(editorBeatmap, hitObject, 1, 3800);

            Assert.That(TypeBeatEditorOperations.UnsubdivideBackingVocal(editorBeatmap, hitObject, 2), Is.True);
            Assert.That(TypeBeatEditorOperations.BackingVocalText(hitObject.Line), Is.EqualTo("a|bc"));
            Assert.That(TypeBeatEditorOperations.UnsubdivideBackingVocal(editorBeatmap, hitObject, 0), Is.True);
            Assert.That(TypeBeatEditorOperations.UnsubdivideBackingVocal(editorBeatmap, hitObject, 0), Is.False);
            Assert.That(TypeBeatEditorOperations.BackingVocalText(hitObject.Line), Is.EqualTo("abc"));
        }

        [Test]
        public void ThePipeInTheLineListCutsAndJoins()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);

            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "h|a");
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("h", 3000, 3500), new BackingVocal("a", 3500, 4000, null, true) }));

            TypeBeatEditorOperations.SetBackingSubdivision(editorBeatmap, hitObject, 1, 3200);
            TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, hitObject, 1, 0.8);

            // Respelled piece for piece, the timing and the placement stay.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "o|h");
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("o", 3000, 3200), new BackingVocal("h", 3200, 4000, 0.8, true) }));

            // Without the pipe it is one word again over the whole span.
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "oh");
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("oh", 3000, 4000) }));
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void ANewWordInsideASubdividedOneIsAWordOfItsOwn()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, hitObject, 0, 3300);

            // At the playhead, sung over the subdivided word (backlog 460): listed after both of its
            // pieces, which stay one word, and drawn on a track of its own.
            Assert.That(TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, hitObject, 3100, "yo"), Is.EqualTo(2));
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.Joined)),
                Is.EqualTo(new[] { ("h", 3000d, false), ("a", 3300d, true), ("yo", 3100d, false) }));
            Assert.That(BackingVocals.Tracks(hitObject.Line.BackingVocals), Is.EqualTo(new[] { 0, 0, 1 }));
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void DraggingASubdividedWordPastAnotherKeepsItsPiecesTogether()
        {
            var editorBeatmap = beatmapWithHa(out var hitObject);
            TypeBeatEditorOperations.SetBackingVocalText(editorBeatmap, hitObject, "h|a yo");

            // "h|a" 3000..4000, "yo" 4000..5500. Moved past "yo"'s start, the whole word goes behind it.
            Assert.That(TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, hitObject, 1, 4100), Is.EqualTo(1));
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.Text, w.Joined)), Is.EqualTo(new[] { ("yo", false), ("h", false), ("a", true) }));
            Assert.That(TypeBeatEditorOperations.BackingSuffix(hitObject.Line), Is.EqualTo(" (yo h|a)"));
            assertReloadStable(editorBeatmap);
        }
    }
}
