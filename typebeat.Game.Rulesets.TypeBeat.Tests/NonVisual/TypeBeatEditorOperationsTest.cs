// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The editor mutation core: every operation must (a) respect the immutable-model rebuild
    /// pattern, (b) maintain the boundary invariant EndTime_i == StartTime_(i+1), and (c) be
    /// RELOAD-STABLE: encoding the edited beatmap and decoding it back reproduces exactly the
    /// state the editor showed (the format derives line EndTimes, so any drift here would make
    /// saved edits silently change on reopen).
    /// </summary>
    [TestFixture]
    public partial class TypeBeatEditorOperationsTest
    {
        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        /// <summary>
        /// Three word-timed lines: [1000..3000], [3000..6000], [6000..8000 (singEnd 7000, tail-capped)].
        /// </summary>
        private static EditorBeatmap createBeatmap()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";

            addLine(beatmap, 0, "alpha beta", 1000, 3000, 2800, (1000, 1800), (1900, 2800));
            addLine(beatmap, 1, "gamma delta", 3000, 6000, 5500, (3000, 4200), (4300, 5500));
            addLine(beatmap, 2, "omega", 6000, 8000, 7000, (6000, 7000));

            return new EditorBeatmap(beatmap);
        }

        private static void addLine(Beatmap beatmap, int index, string text, double start, double end, double singEnd, params (double s, double e)[] words)
        {
            string[] tokens = text.Split(' ');

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = singEnd,
                    Units = words.Select((w, i) => new TimedUnit
                    {
                        Text = tokens[i],
                        StartTime = w.s,
                        EndTime = w.e,
                        Source = TimingSource.Explicit,
                    }).ToArray(),
                },
                Granularity = TimingGranularity.Word,
            });
        }

        private static TypeBeatHitObject lineAt(EditorBeatmap editorBeatmap, int index)
            => TypeBeatEditorOperations.OrderedLines(editorBeatmap)[index];

        /// <summary>The map exactly as it would be SAVED.</summary>
        private static string encode(EditorBeatmap editorBeatmap)
        {
            var sb = new StringBuilder();
            using (var sw = new StringWriter(sb))
                TypeBeatBeatmapEncoder.Encode(editorBeatmap, sw);

            return sb.ToString();
        }

        /// <summary>Encode → decode → compare every persisted field against the in-memory state.</summary>
        private static void assertReloadStable(EditorBeatmap editorBeatmap)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(encode(editorBeatmap)));
            using var reader = new typebeat.Game.IO.LineBufferedReader(stream);
            var decoded = typebeat.Game.Beatmaps.Formats.Decoder.GetDecoder<Beatmap>(reader).Decode(reader);

            var expected = TypeBeatEditorOperations.OrderedLines(editorBeatmap);
            var actual = decoded.HitObjects.OfType<TypeBeatHitObject>().OrderBy(o => o.LineIndex).ToList();

            Assert.That(actual.Count, Is.EqualTo(expected.Count), "line count drifted on reload");

            for (int i = 0; i < expected.Count; i++)
            {
                var e = expected[i].Line;
                var a = actual[i].Line;

                Assert.That(a.RawText, Is.EqualTo(e.RawText), $"line {i} text");
                Assert.That(a.StartTime, Is.EqualTo(e.StartTime).Within(1e-6), $"line {i} start");
                Assert.That(a.EndTime, Is.EqualTo(e.EndTime).Within(1e-6), $"line {i} end");
                Assert.That(a.SingEndTime, Is.EqualTo(e.SingEndTime).Within(1e-6), $"line {i} singEnd");
                Assert.That(a.SealGraceMs, Is.EqualTo(e.SealGraceMs).Within(1e-6), $"line {i} sealGrace");
                Assert.That(a.Units.Count, Is.EqualTo(e.Units.Count), $"line {i} unit count");

                for (int u = 0; u < e.Units.Count; u++)
                {
                    Assert.That(a.Units[u].Text, Is.EqualTo(e.Units[u].Text), $"line {i} unit {u} text");
                    Assert.That(a.Units[u].StartTime, Is.EqualTo(e.Units[u].StartTime).Within(1e-6), $"line {i} unit {u} start");
                    Assert.That(a.Units[u].EndTime, Is.EqualTo(e.Units[u].EndTime).Within(1e-6), $"line {i} unit {u} end");
                }

                // The backing vocals (backlog 445) reload as the editor held them, anchors included.
                Assert.That(a.BackingVocals, Is.EqualTo(e.BackingVocals), $"line {i} backing vocals");
            }
        }

        [Test]
        public void BoundaryDragMovesBothNeighbours()
        {
            var editorBeatmap = createBeatmap();

            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 3400);

            Assert.That(lineAt(editorBeatmap, 0).Line.EndTime, Is.EqualTo(3400));
            Assert.That(lineAt(editorBeatmap, 1).Line.StartTime, Is.EqualTo(3400));
            Assert.That(lineAt(editorBeatmap, 1).StartTime, Is.EqualTo(3400)); // hit object mirror

            // Units of line 1 that started before the new boundary were clamped up.
            Assert.That(lineAt(editorBeatmap, 1).Line.Units[0].StartTime, Is.EqualTo(3400));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void BoundaryDragClampsAgainstNeighbourSpans()
        {
            var editorBeatmap = createBeatmap();

            // Try to drag line 1's start before line 0's start; clamps to min span after it.
            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 500);
            Assert.That(lineAt(editorBeatmap, 1).Line.StartTime, Is.EqualTo(1000 + TypeBeatEditorOperations.MIN_SPAN_MS));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SingEndOnLastLineKeepsWindowReloadStable()
        {
            var editorBeatmap = createBeatmap();

            // Pull the last line's sung end far earlier: since backlog 336 the last line's window
            // is DERIVED, so it follows the sung end with the 1000 ms tail it carried (8000 - 7000).
            TypeBeatEditorOperations.SetSingEnd(editorBeatmap, lineAt(editorBeatmap, 2), 6200);

            Assert.That(lineAt(editorBeatmap, 2).Line.SingEndTime, Is.EqualTo(6200));
            Assert.That(lineAt(editorBeatmap, 2).Line.EndTime, Is.EqualTo(7200));

            TypeBeatEditorOperations.SetSingEnd(editorBeatmap, lineAt(editorBeatmap, 2), 6050);
            Assert.That(lineAt(editorBeatmap, 2).Line.EndTime, Is.EqualTo(7050));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void UnitRetimeClampsAgainstNeighboursAndBecomesExplicit()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);
            // "beta" starts as an interpolated word, so the retime is what makes it explicit.
            line.Line = new LyricLine
            {
                RawText = line.Line.RawText, StartTime = 1000, EndTime = 3000, SingEndTime = 2800,
                Units = new[] { line.Line.Units[0], new TimedUnit { Text = "beta", StartTime = 1900, EndTime = 2800, Source = TimingSource.Interpolated } },
            };

            // Drag "beta" (unit 1) to overlap "alpha" (ends 1800): clamps to alpha's end.
            TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, line, 1, 1500, 2600);

            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(1800));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(2600));
            Assert.That(line.Line.Units[1].Source, Is.EqualTo(TimingSource.Explicit));
            Assert.That(line.Line.Units[1].Confidence, Is.EqualTo(1));
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(1000)); // untouched neighbour

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void MoveUnitPreservesWidthAndStopsAtNeighbour()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // "gamma delta": gamma [3000,4200], delta [4300,5500]

            double gammaWidth = line.Line.Units[0].EndTime - line.Line.Units[0].StartTime; // 1200

            // Try to shove gamma far right into delta. It must keep its width and stop against
            // delta's start (4300), NOT get squashed.
            TypeBeatEditorOperations.MoveUnit(editorBeatmap, line, 0, 9000);

            var gamma = line.Line.Units[0];
            Assert.That(gamma.EndTime - gamma.StartTime, Is.EqualTo(gammaWidth).Within(1e-9), "width preserved");
            Assert.That(gamma.EndTime, Is.EqualTo(4300), "stopped at the next word's start");
            Assert.That(gamma.StartTime, Is.EqualTo(4300 - gammaWidth), "start moved with it");

            // And leftward into the line start.
            TypeBeatEditorOperations.MoveUnit(editorBeatmap, line, 0, -1000);
            gamma = line.Line.Units[0];
            Assert.That(gamma.EndTime - gamma.StartTime, Is.EqualTo(gammaWidth).Within(1e-9), "width preserved");
            Assert.That(gamma.StartTime, Is.EqualTo(line.Line.StartTime), "stopped at the line start");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void EditUnitGroupMovesAllByUniformDeltaAndStopsTogether()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // gamma [3000,4200], delta [4300,5500]; line [3000,6000]

            int[] idx = { 0, 1 };
            double[] os = { 3000, 4300 };
            double[] oe = { 4200, 5500 };

            // Small move: both words shift by exactly +200 (widths and the gap between them preserved).
            TypeBeatEditorOperations.EditUnitGroup(editorBeatmap, line, idx, os, oe, 200, TypeBeatEditorOperations.UnitGroupEdit.Move);
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(3200));
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(4400));
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(4500));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(5700));

            // Excessive move: the whole group stops together when the trailing word hits the line
            // end (6000). Delta is clamped ONCE to +500 and applied uniformly; nothing squashes.
            TypeBeatEditorOperations.EditUnitGroup(editorBeatmap, line, idx, os, oe, 2000, TypeBeatEditorOperations.UnitGroupEdit.Move);
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(3500));
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(4700));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(6000), "trailing word stopped at line end");
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(4800), "leading gap preserved (uniform +500)");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void EditUnitGroupResizeEndMovesEdgesByUniformDelta()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // gamma [3000,4200], delta [4300,5500]

            int[] idx = { 0, 1 };
            double[] os = { 3000, 4300 };
            double[] oe = { 4200, 5500 };

            // Drag the end edge far right. gamma's end is blocked by delta's (fixed) start at 4300,
            // so the shared uniform delta is clamped to +100 and BOTH ends move by exactly that;
            // the amount is the (clamped) mouse distance, not each edge clipped to the cursor.
            TypeBeatEditorOperations.EditUnitGroup(editorBeatmap, line, idx, os, oe, 2000, TypeBeatEditorOperations.UnitGroupEdit.ResizeEnd);

            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(3000), "starts untouched by ResizeEnd");
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(4300), "gamma end stopped at delta start (+100)");
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(4300), "starts untouched by ResizeEnd");
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(5600), "delta end moved by the same +100");

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// Gives one word of a line the SUB-WORD timing the fixture cannot express: subdivision
        /// boundaries, an authored char split, authored rests. Written straight onto the model,
        /// since the syllable ops have their own fixture.
        /// </summary>
        private static void subdivide(EditorBeatmap editorBeatmap, int lineIndex, int unitIndex,
                                      double[]? boundaries = null, int[]? splits = null, WordPause[]? rests = null)
        {
            var hitObject = lineAt(editorBeatmap, lineIndex);
            var lyric = hitObject.Line;
            var units = lyric.Units.ToArray();
            var unit = units[unitIndex];

            units[unitIndex] = new TimedUnit
            {
                Text = unit.Text,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = TimingSource.Explicit,
                Confidence = 1,
                SyllableBoundaries = boundaries ?? Array.Empty<double>(),
                SyllableSplits = splits ?? Array.Empty<int>(),
                Pauses = rests ?? Array.Empty<WordPause>(),
            };

            hitObject.Line = new LyricLine
            {
                RawText = lyric.RawText,
                StartTime = lyric.StartTime,
                EndTime = lyric.EndTime,
                SingEndTime = lyric.SingEndTime,
                Units = units,
            };
        }

        /// <summary>
        /// The rigid word move carries the word's interior with it: boundaries, the authored split
        /// and rests all arrive at the SAME OFFSETS into the new span, in both directions, with
        /// nothing dropped and nothing left behind at its old absolute time (which is what the old
        /// clamp regime did: a moved word's dividers stayed anchored in the song).
        /// </summary>
        [Test]
        public void MoveUnitCarriesSubdivisionAndRestsAtTheSameOffsets()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // "gamma delta", delta [4300, 5500]

            subdivide(editorBeatmap, 1, 1,
                boundaries: new[] { 4700d, 5100 },
                splits: new[] { 2, 4 },
                rests: new[] { new WordPause(4850, 4950, 3) });

            // A map carrying a subdivision is Syllable by definition (InferGranularity), and the
            // encoder only persists sub-word timing there, so the reload check runs at Syllable.
            foreach (var o in TypeBeatEditorOperations.OrderedLines(editorBeatmap))
                o.Granularity = TimingGranularity.Syllable;

            TypeBeatEditorOperations.MoveUnit(editorBeatmap, line, 1, 4700); // +400, room to spare

            var delta = line.Line.Units[1];

            Assert.Multiple(() =>
            {
                Assert.That((delta.StartTime, delta.EndTime), Is.EqualTo((4700d, 5900d)));
                Assert.That(delta.SyllableBoundaries, Is.EqualTo(new[] { 5100d, 5500 }), "boundaries rode the move");
                Assert.That(delta.SyllableSplits, Is.EqualTo(new[] { 2, 4 }), "the authored split still names the same segments");
                Assert.That(delta.Pauses, Is.EqualTo(new[] { new WordPause(5250, 5350, 3) }), "the rest rode the move");
                Assert.That(line.Line.SingEndTime, Is.EqualTo(5900), "the last word's end still carries end_ms");
            });

            // And back left to exactly where it started: a move is lossless in both directions.
            TypeBeatEditorOperations.MoveUnit(editorBeatmap, line, 1, 4300);
            delta = line.Line.Units[1];

            Assert.Multiple(() =>
            {
                Assert.That((delta.StartTime, delta.EndTime), Is.EqualTo((4300d, 5500d)));
                Assert.That(delta.SyllableBoundaries, Is.EqualTo(new[] { 4700d, 5100 }));
                Assert.That(delta.SyllableSplits, Is.EqualTo(new[] { 2, 4 }));
                Assert.That(delta.Pauses, Is.EqualTo(new[] { new WordPause(4850, 4950, 3) }));
            });

            assertReloadStable(editorBeatmap);
        }

        /// <summary>The multi-select drag's Move mode is MoveUnit's group face: every selected word translates rigidly, interior included.</summary>
        [Test]
        public void EditUnitGroupMoveCarriesEachWordsSubdivision()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // gamma [3000,4200], delta [4300,5500]; line [3000,6000]

            subdivide(editorBeatmap, 1, 0,
                boundaries: new[] { 3400d, 3800 },
                splits: new[] { 2, 4 },
                rests: new[] { new WordPause(3550, 3650, 3) });
            subdivide(editorBeatmap, 1, 1,
                boundaries: new[] { 4700d },
                splits: new[] { 2 },
                rests: new[] { new WordPause(4900, 5000, 3) });

            foreach (var o in TypeBeatEditorOperations.OrderedLines(editorBeatmap))
                o.Granularity = TimingGranularity.Syllable;

            int[] idx = { 0, 1 };
            double[] os = { 3000, 4300 };
            double[] oe = { 4200, 5500 };

            TypeBeatEditorOperations.EditUnitGroup(editorBeatmap, line, idx, os, oe, 200, TypeBeatEditorOperations.UnitGroupEdit.Move);

            var gamma = line.Line.Units[0];
            var delta = line.Line.Units[1];

            Assert.Multiple(() =>
            {
                Assert.That((gamma.StartTime, gamma.EndTime), Is.EqualTo((3200d, 4400d)));
                Assert.That(gamma.SyllableBoundaries, Is.EqualTo(new[] { 3600d, 4000 }));
                Assert.That(gamma.SyllableSplits, Is.EqualTo(new[] { 2, 4 }));
                Assert.That(gamma.Pauses, Is.EqualTo(new[] { new WordPause(3750, 3850, 3) }));

                Assert.That((delta.StartTime, delta.EndTime), Is.EqualTo((4500d, 5700d)));
                Assert.That(delta.SyllableBoundaries, Is.EqualTo(new[] { 4900d }));
                Assert.That(delta.SyllableSplits, Is.EqualTo(new[] { 2 }));
                Assert.That(delta.Pauses, Is.EqualTo(new[] { new WordPause(5100, 5200, 3) }));
            });

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// The RESIZE regime is deliberately different and stays: dragging one edge re-times the
        /// word AROUND its dividers, because the vocal events they mark did not move with the
        /// mapper's hand. A divider the new span still holds keeps its own time; one it cannot
        /// hold is dropped (and a dropped boundary takes the authored split down to derived).
        /// </summary>
        [Test]
        public void ResizingAWordKeepsItsDividersAtTheirOwnTimes()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // gamma [3000,4200]

            subdivide(editorBeatmap, 1, 0,
                boundaries: new[] { 3400d },
                splits: new[] { 2 },
                rests: new[] { new WordPause(3600, 3700, 3) });

            // Pull the end down to 3500: the boundary (3400) still fits and stays AT 3400; the
            // rest (3600..3700) no longer fits and is dropped, not dragged along with the edge.
            TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, line, 0, 3000, 3500);

            var gamma = line.Line.Units[0];

            Assert.Multiple(() =>
            {
                Assert.That((gamma.StartTime, gamma.EndTime), Is.EqualTo((3000d, 3500d)));
                Assert.That(gamma.SyllableBoundaries, Is.EqualTo(new[] { 3400d }), "kept, at its own time");
                Assert.That(gamma.SyllableSplits, Is.EqualTo(new[] { 2 }), "boundary count unchanged, split kept");
                Assert.That(gamma.Pauses, Is.Empty, "a rest the span cannot hold is dropped");
            });

            // Push the start past the boundary: it is dropped and the split falls back to derived.
            TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, line, 0, 3450, 4200);
            gamma = line.Line.Units[0];

            Assert.Multiple(() =>
            {
                Assert.That(gamma.SyllableBoundaries, Is.Empty);
                Assert.That(gamma.SyllableSplits, Is.Empty);
            });
        }

        /// <summary>
        /// Undo and redo through the real editor change handler (states are the map through this
        /// ruleset's own encoder): a moved word's subdivision comes back where it was on undo, and
        /// the redo decoding the moved state back is the save round trip of the move itself.
        /// </summary>
        [Test]
        public void UndoRestoresAMovedWordsSubdivision()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1);

            subdivide(editorBeatmap, 1, 1,
                boundaries: new[] { 4700d, 5100 },
                splits: new[] { 2, 4 },
                rests: new[] { new WordPause(4850, 4950, 3) });

            // Sub-word timing only survives the encoder round trip above Line granularity; a map
            // that already carries a subdivision is Syllable by definition.
            foreach (var o in TypeBeatEditorOperations.OrderedLines(editorBeatmap))
                o.Granularity = TimingGranularity.Syllable;

            var changeHandler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());

            TypeBeatEditorOperations.MoveUnit(editorBeatmap, line, 1, 4700);

            Assert.That(lineAt(editorBeatmap, 1).Line.Units[1].SyllableBoundaries, Is.EqualTo(new[] { 5100d, 5500 }), "moved");
            Assert.That(changeHandler.CanUndo.Value, Is.True);

            changeHandler.RestoreState(-1);

            var restored = lineAt(editorBeatmap, 1).Line.Units[1];

            Assert.Multiple(() =>
            {
                Assert.That((restored.StartTime, restored.EndTime), Is.EqualTo((4300d, 5500d)));
                Assert.That(restored.SyllableBoundaries, Is.EqualTo(new[] { 4700d, 5100 }));
                Assert.That(restored.SyllableSplits, Is.EqualTo(new[] { 2, 4 }));
                Assert.That(restored.Pauses, Is.EqualTo(new[] { new WordPause(4850, 4950, 3) }));
                Assert.That(lineAt(editorBeatmap, 1).Line.SingEndTime, Is.EqualTo(5500), "end_ms undone with it");
            });

            changeHandler.RestoreState(1);

            var redone = lineAt(editorBeatmap, 1).Line.Units[1];

            Assert.Multiple(() =>
            {
                Assert.That((redone.StartTime, redone.EndTime), Is.EqualTo((4700d, 5900d)));
                Assert.That(redone.SyllableBoundaries, Is.EqualTo(new[] { 5100d, 5500 }));
                Assert.That(redone.SyllableSplits, Is.EqualTo(new[] { 2, 4 }));
                Assert.That(redone.Pauses, Is.EqualTo(new[] { new WordPause(5250, 5350, 3) }));
            });
        }

        [Test]
        public void TextEditSameTokenCountKeepsWordTiming()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "Yeaaaah, Betaaa!"), Is.True);

            // Normalized: case AND supported punctuation preserved (the stored
            // line is the author's form; the marks are derived away from the typed stream, not here).
            Assert.That(line.Line.RawText, Is.EqualTo("Yeaaaah, Betaaa!"));
            Assert.That(line.Line.RawText.Split(' ').Length, Is.EqualTo(2));
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(1000)); // timings preserved
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(1800));
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(1900));
            Assert.That(line.Line.Units[0].Text, Is.EqualTo(line.Line.RawText.Split(' ')[0]));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TextEditDifferentTokenCountRedistributes()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "one two three four"), Is.True);

            Assert.That(line.Line.Units.Count, Is.EqualTo(4)); // token invariant maintained
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(1000));
            Assert.That(line.Line.Units[3].EndTime, Is.EqualTo(2800).Within(1e-6)); // spans the sung window
            Assert.That(line.Line.Units.Select(u => u.StartTime), Is.Ordered);

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TextEditRoundTripsPunctuationThroughSaveAndReload()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            // A hyphenated word is ONE authored token (so the line keeps its two-word timing) but
            // TWO words in the stream the player types without the Literate mod.
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "The bad-cat, sat!"), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("The bad-cat, sat!"));
            Assert.That(line.Line.Units.Count, Is.EqualTo(3));
            Assert.That(Typeability.ToDefaultStream(line.Line.RawText), Is.EqualTo("the bad cat sat"));

            // Encode + decode must give the authored form straight back, marks and case included.
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TextEditNormalizingEmptyIsRejected()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            // Nothing to TYPE, measured on the default stream: a line of nothing but marks (the
            // empty brackets included, since backlog 255 made them ordinary punctuation) gives the
            // player no cell at all, and an empty line cannot exist in the format.
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "()"), Is.False);
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "..."), Is.False);
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "   "), Is.False);
            Assert.That(line.Line.RawText, Is.EqualTo("alpha beta")); // unchanged
        }

        /// <summary>
        /// Backlog 255. The editor no longer runs the backing-vocal strip, so a bracket typed into
        /// the line box is an ordinary lyric mark: it commits verbatim, the box shows it back, and
        /// the text it wraps is typed lyric like any other. "(backing only)" is therefore ACCEPTED
        /// now (its default stream, "backingonly", is non-empty); the rejection above keeps its own
        /// pin with genuinely empty input.
        /// </summary>
        [Test]
        public void BracketsCommitAsLiteralLyricText()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "hello (oh) now"), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("hello (oh) now"));

            // What the line box is pre-filled with on the next edit is the text itself, so the
            // mapper reads back exactly what they typed.
            Assert.That(TypeBeatEditorOperations.PipeDisplayText(line.Line), Is.EqualTo("hello (oh) now"));

            // The bracketed CONTENT is typed lyric; the marks are display-only without Literate.
            Assert.That(Typeability.ToDefaultStream(line.Line.RawText), Is.EqualTo("hello oh now"));

            // A whole-line backing vocal is now just a line, because only a FILE IMPORT reads
            // brackets as backing vocals.
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 1), "(backing only)"), Is.True);
            Assert.That(lineAt(editorBeatmap, 1).Line.RawText, Is.EqualTo("(backing only)"));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// The failure mode that made the old strip so hostile in the editor: an UNPAIRED opener ate
        /// the rest of the line, so a mapper halfway through typing "hello (world)" watched the tail
        /// of their line disappear. Nothing is eaten now.
        /// </summary>
        [Test]
        public void AnUnpairedBracketNoLongerEatsTheRestOfTheLine()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "hello (world"), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("hello (world"));

            // An unpaired closer is just as literal.
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "hello world)"), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("hello world)"));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// Backlog 255's save/load half: a line carrying brackets, an underscore and a tilde
        /// survives the encode/decode round-trip byte for byte (the encoder writes RawText as JSON,
        /// so no mark needs escaping, and the decode no longer strips).
        /// </summary>
        [Test]
        public void NewMarksRoundTripThroughSaveAndReload()
        {
            var editorBeatmap = createBeatmap();

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "slow_down (oh~oh)"), Is.True);
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 1), "[bridge] a_b~c"), Is.True);

            Assert.That(lineAt(editorBeatmap, 0).Line.RawText, Is.EqualTo("slow_down (oh~oh)"));
            Assert.That(lineAt(editorBeatmap, 1).Line.RawText, Is.EqualTo("[bridge] a_b~c"));

            // The default stream deletes every one of the marks, exactly as it always has: this is
            // why no stored statistic anywhere has to be recomputed for '_' and '~'.
            Assert.That(Typeability.ToDefaultStream(lineAt(editorBeatmap, 0).Line.RawText), Is.EqualTo("slowdown ohoh"));
            Assert.That(Typeability.ToDefaultStream(lineAt(editorBeatmap, 1).Line.RawText), Is.EqualTo("bridge abc"));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// A word added through <see cref="TypeBeatEditorOperations.AddWord"/> keeps its brackets
        /// too, and an added LINE does: the three editor write paths dropped the strip together.
        /// </summary>
        [Test]
        public void AddWordAndAddLineKeepTheirBrackets()
        {
            var editorBeatmap = createBeatmap();

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, lineAt(editorBeatmap, 0), 0, "(oh)"), Is.True);
            Assert.That(lineAt(editorBeatmap, 0).Line.RawText, Is.EqualTo("alpha (oh) beta"));

            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 9000, "(new one)");
            Assert.That(added, Is.Not.Null);
            Assert.That(added!.Line.RawText, Is.EqualTo("(new one)"));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SplitThenMergeRestoresLineCount()
        {
            var editorBeatmap = createBeatmap();

            TypeBeatEditorOperations.SplitLine(editorBeatmap, lineAt(editorBeatmap, 1), 1);

            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap), Has.Count.EqualTo(4));
            Assert.That(lineAt(editorBeatmap, 1).Line.RawText, Is.EqualTo("gamma"));
            Assert.That(lineAt(editorBeatmap, 2).Line.RawText, Is.EqualTo("delta"));
            Assert.That(lineAt(editorBeatmap, 1).Line.EndTime, Is.EqualTo(lineAt(editorBeatmap, 2).Line.StartTime)); // boundary invariant
            Assert.That(lineAt(editorBeatmap, 2).Line.StartTime, Is.EqualTo(4300)); // delta's word start
            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap).Select(o => o.LineIndex), Is.EqualTo(new[] { 0, 1, 2, 3 })); // renumbered

            assertReloadStable(editorBeatmap);

            TypeBeatEditorOperations.MergeWithNext(editorBeatmap, lineAt(editorBeatmap, 1));

            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap), Has.Count.EqualTo(3));
            Assert.That(lineAt(editorBeatmap, 1).Line.RawText, Is.EqualTo("gamma delta"));
            Assert.That(lineAt(editorBeatmap, 1).Line.EndTime, Is.EqualTo(6000));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddAndDeleteLineMaintainBoundaries()
        {
            var editorBeatmap = createBeatmap();

            // Insert into the gap-free middle: previous line's window shrinks to the new start.
            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 4500, "inserted words");

            Assert.That(added, Is.Not.Null);
            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap), Has.Count.EqualTo(4));
            Assert.That(lineAt(editorBeatmap, 1).Line.EndTime, Is.EqualTo(4500));
            Assert.That(added!.Line.EndTime, Is.EqualTo(6000)); // runs to the next line's start
            Assert.That(added.Line.Units.Count, Is.EqualTo(2));

            assertReloadStable(editorBeatmap);

            TypeBeatEditorOperations.DeleteLine(editorBeatmap, added);

            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap), Has.Count.EqualTo(3));
            Assert.That(lineAt(editorBeatmap, 1).Line.EndTime, Is.EqualTo(6000)); // window restored

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void DeleteLastLineInheritsTheFreedWindow()
        {
            var editorBeatmap = createBeatmap();

            TypeBeatEditorOperations.DeleteLine(editorBeatmap, lineAt(editorBeatmap, 2));

            // Line 1 (singEnd 5500) inherits the freed span; 8000 <= singEnd + tail = 8500, so kept as-is.
            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap), Has.Count.EqualTo(2));
            Assert.That(lineAt(editorBeatmap, 1).Line.EndTime, Is.EqualTo(8000));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void DeleteLastLineWithLongTailClampsToSingEndPlusTail()
        {
            // A last line far past its predecessor's vocals: the freed span exceeds what the
            // format can represent (reload derives last EndTime = min(song_end, singEnd + tail)).
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";

            addLine(beatmap, 0, "alpha", 1000, 5000, 4000, (1000, 4000));
            addLine(beatmap, 1, "omega", 5000, 30000, 29000, (5000, 29000));

            var editorBeatmap = new EditorBeatmap(beatmap);

            TypeBeatEditorOperations.DeleteLine(editorBeatmap, lineAt(editorBeatmap, 1));

            // Inherited 30000 clamps to singEnd(4000) + tail(3000) = 7000, exactly what reload derives.
            Assert.That(lineAt(editorBeatmap, 0).Line.EndTime, Is.EqualTo(4000 + TypeBeatEditorOperations.LAST_LINE_TAIL_MS));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// The multi-line delete (what the editor's Delete key runs over a line multi-selection) is
        /// exactly its lines deleted one at a time: each freed span is inherited by the line before
        /// it, so the whole run telescopes onto the surviving predecessor, whose window then caps
        /// where a reload would derive it.
        /// </summary>
        [Test]
        public void DeleteLinesEqualsDeletingEachLineBackToFront()
        {
            var batch = createBeatmap();
            var oneByOne = createBeatmap();

            TypeBeatEditorOperations.DeleteLines(batch, new[] { lineAt(batch, 1), lineAt(batch, 2) });

            TypeBeatEditorOperations.DeleteLine(oneByOne, lineAt(oneByOne, 2));
            TypeBeatEditorOperations.DeleteLine(oneByOne, lineAt(oneByOne, 1));

            Assert.That(TypeBeatEditorOperations.OrderedLines(batch), Has.Count.EqualTo(1));
            Assert.That(encode(batch), Is.EqualTo(encode(oneByOne)));

            // The survivor is now the last line, so its window caps at singEnd + tail (2800 + 3000).
            Assert.That(lineAt(batch, 0).Line.EndTime, Is.EqualTo(2800 + TypeBeatEditorOperations.LAST_LINE_TAIL_MS));

            assertReloadStable(batch);
        }

        /// <summary>
        /// The multi-word removal (the "remove word" button and the Delete key both run it) is
        /// exactly its words removed one at a time, highest index first: any other order would
        /// address the wrong words as the list shrinks under it.
        /// </summary>
        [Test]
        public void RemoveWordsEqualsRemovingEachWordHighestFirst()
        {
            var batch = createThreeWordBeatmap();
            var oneByOne = createThreeWordBeatmap();

            Assert.That(TypeBeatEditorOperations.RemoveWords(batch, lineAt(batch, 0), new[] { 0, 1 }), Is.EqualTo(2));

            TypeBeatEditorOperations.RemoveWord(oneByOne, lineAt(oneByOne, 0), 1);
            TypeBeatEditorOperations.RemoveWord(oneByOne, lineAt(oneByOne, 0), 0);

            Assert.That(lineAt(batch, 0).Line.RawText, Is.EqualTo("gamma"));
            Assert.That(encode(batch), Is.EqualTo(encode(oneByOne)));

            assertReloadStable(batch);
        }

        /// <summary>
        /// Indices <see cref="TypeBeatEditorOperations.RemoveWord"/> refuses are skipped rather than
        /// aborting the batch, so a caller may hand over a whole selection unfiltered: the line's
        /// last surviving word stays, and an empty batch leaves the map untouched.
        /// </summary>
        [Test]
        public void RemoveWordsSkipsWhatRemoveWordRefuses()
        {
            var editorBeatmap = createThreeWordBeatmap();
            string before = encode(editorBeatmap);

            Assert.That(TypeBeatEditorOperations.RemoveWords(editorBeatmap, lineAt(editorBeatmap, 1), new[] { 0 }), Is.EqualTo(0));
            Assert.That(TypeBeatEditorOperations.RemoveWords(editorBeatmap, lineAt(editorBeatmap, 0), Array.Empty<int>()), Is.EqualTo(0));
            Assert.That(encode(editorBeatmap), Is.EqualTo(before));

            // Every word of the line at once: all but the last go (an empty line cannot exist).
            Assert.That(TypeBeatEditorOperations.RemoveWords(editorBeatmap, lineAt(editorBeatmap, 0), new[] { 0, 1, 2 }), Is.EqualTo(2));
            Assert.That(lineAt(editorBeatmap, 0).Line.RawText, Is.EqualTo("alpha"));
        }

        /// <summary>A three-word first line (the two-word fixture cannot show removal ordering) plus a one-word second.</summary>
        private static EditorBeatmap createThreeWordBeatmap()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";

            addLine(beatmap, 0, "alpha beta gamma", 1000, 5000, 4500, (1000, 2000), (2100, 3000), (3100, 4500));
            addLine(beatmap, 1, "omega", 5000, 8000, 7000, (5000, 7000));

            return new EditorBeatmap(beatmap);
        }

        /// <summary>Line-granularity fixture: no persisted word data; units are loader interpolations.</summary>
        private static EditorBeatmap createLineGranularityBeatmap()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Line";
            beatmap.Metadata.AudioFile = "audio.mp3";

            // Build exactly what the loader would produce (interpolated units) by round-tripping
            // through TryParse of a words-less timing json.
            const string json = "{\"version\":2,\"song_end_ms\":9000,\"lines\":["
                                + "{\"text\":\"hello world\",\"start_ms\":1000,\"end_ms\":2800},"
                                + "{\"text\":\"second line here\",\"start_ms\":3000,\"end_ms\":5500},"
                                + "{\"text\":\"omega\",\"start_ms\":6000,\"end_ms\":7000}]}";

            Assert.That(TimingJsonLoader.TryParse(json, out var lines), Is.True);

            for (int i = 0; i < lines.Count; i++)
            {
                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = lines[i].StartTime,
                    LineIndex = i,
                    Line = lines[i],
                    Granularity = TimingGranularity.Line,
                });
            }

            return new EditorBeatmap(beatmap);
        }

        [Test]
        public void LineGranularityOpsReDeriveUnitsAndStayReloadStable()
        {
            var editorBeatmap = createLineGranularityBeatmap();

            // Boundary drag: reload re-interpolates units; the editor must too.
            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 3400);
            assertReloadStable(editorBeatmap);

            // Sing end move changes the interpolation domain.
            TypeBeatEditorOperations.SetSingEnd(editorBeatmap, lineAt(editorBeatmap, 1), 5000);
            assertReloadStable(editorBeatmap);

            // Text edit with SAME token count on a Line map must still re-interpolate
            // (interpolation weights are text-dependent).
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "yeaaaaaaaah world"), Is.True);
            assertReloadStable(editorBeatmap);

            TypeBeatEditorOperations.SplitLine(editorBeatmap, lineAt(editorBeatmap, 1), 1);
            assertReloadStable(editorBeatmap);

            TypeBeatEditorOperations.MergeWithNext(editorBeatmap, lineAt(editorBeatmap, 1));
            assertReloadStable(editorBeatmap);

            // None of the above authored word timing; the map must still be Line granularity.
            Assert.That(lineAt(editorBeatmap, 0).Granularity, Is.EqualTo(TimingGranularity.Line));
        }

        [Test]
        public void HandTimingAWordPromotesLineMapToWordGranularity()
        {
            var editorBeatmap = createLineGranularityBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, line, 0, 1100, 1600);

            // Without the promotion the encoder would omit words[] and the edit would vanish on save.
            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap).Select(o => o.Granularity),
                Is.All.EqualTo(TimingGranularity.Word));
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(1100));
            Assert.That(line.Line.Units[0].Source, Is.EqualTo(TimingSource.Explicit));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void StampUnitStartSetsStartAndClearsEstimated()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1);
            line.Line = new LyricLine
            {
                RawText = line.Line.RawText, StartTime = 3000, EndTime = 6000, SingEndTime = 5500,
                Units = line.Line.Units, Estimated = true,
            };

            TypeBeatEditorOperations.StampUnitStart(editorBeatmap, line, 1, 4500);

            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(4500));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(5500)); // kept
            Assert.That(line.Line.Estimated, Is.False);

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void ReplacingTheLinesDropsAHoldNoPlayTakes()
        {
            var editorBeatmap = createBeatmap();
            var lines = TypeBeatEditorOperations.OrderedLines(editorBeatmap).Select(o => o.Line).ToList();
            var line = lines[0];

            // Past the end of its word: the timeline does not show it, and it would keep the map from being submitted.
            var word = line.Units[0].WithObjects(new WordObjects { Holds = new[] { new WordHold(0, line.Units[0].StartTime, line.Units[0].EndTime + 500) } });
            lines[0] = TypeBeatEditorOperations.Timed(line, line.StartTime, line.EndTime, line.SingEndTime, line.Units.Skip(1).Prepend(word).ToArray(), line.BackingVocals);

            TypeBeatEditorOperations.ReplaceLines(editorBeatmap, lines, TypeBeatEditorOperations.InferGranularity(lines));

            Assert.That(WordObjectsSubmission.Refusal(editorBeatmap), Is.Null);
            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap)[0].Line.Units[0].Objects.Holds, Is.Empty);
        }

        [Test]
        public void TapCommitDerivesEveryLineEndFromItsWidenedLastWord()
        {
            var editorBeatmap = createBeatmap();
            var lines = TypeBeatEditorOperations.OrderedLines(editorBeatmap).Select(o => o.Line).ToList();
            var queue = TapTimingBuilder.BuildQueue(lines);

            // Five words, five taps: alpha beta / gamma delta / omega.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 1000d, 1500, 2000, 2500, 2900 });
            TypeBeatEditorOperations.ReplaceLines(editorBeatmap, built, TypeBeatEditorOperations.InferGranularity(built));

            var after = TypeBeatEditorOperations.OrderedLines(editorBeatmap);

            // "alpha" (5 chars) was tapped 500ms wide, so 100ms a character, and the line's last
            // word "beta" (4 chars) is 400ms rather than a sliver or a whole 500ms.
            Assert.That(after[0].Line.Units[1].StartTime, Is.EqualTo(1500));
            Assert.That(after[0].Line.Units[1].EndTime, Is.EqualTo(1900));

            // Backlog 246: end_ms is the last word's end. The tap pass writes whole lines through
            // ReplaceLines, so the derivation has to hold by construction here, not by the
            // syncSingEndToLastUnit guard the single-unit ops go through.
            foreach (var o in after)
                Assert.That(o.Line.SingEndTime, Is.EqualTo(o.Line.Units[^1].EndTime).Within(1e-6), "end_ms follows the last word");

            // And the last line's typeable window is re-derived from that sung end, the way reload
            // computes it, so the map reopens showing what the mapper just tapped.
            Assert.That(after[^1].Line.EndTime,
                Is.EqualTo(after[^1].Line.SingEndTime + TypeBeatEditorOperations.LAST_LINE_TAIL_MS).Within(1e-6));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SubMinSpanWindowsNeverThrow()
        {
            // A map with a line under MIN_SPAN_MS and a word window under MIN_WORD_SPAN_MS: legal aligner
            // output (BuildLines enforces only non-decreasing order). Every retime op must be a
            // safe no-op on a degenerate window, not a Math.Clamp(min>max) crash.
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Tight";
            beatmap.Metadata.AudioFile = "audio.mp3";

            // Line 0 [1000..1020] (20ms, sub-MIN_SPAN), line 1 [1020..2000], last line to 4000.
            addLine(beatmap, 0, "a", 1000, 1020, 1015, (1000, 1015));
            // Middle unit boxed into a <5ms window: alpha ends 1811, gamma starts 1815.
            addLine(beatmap, 1, "alpha beta gamma", 1020, 2000, 1900, (1020, 1811), (1811, 1815), (1815, 1900));
            addLine(beatmap, 2, "omega", 2000, 4000, 3000, (2000, 3000));

            var editorBeatmap = new EditorBeatmap(beatmap);

            Assert.DoesNotThrow(() =>
            {
                // Sung-end on a sub-span (non-last) line.
                TypeBeatEditorOperations.SetSingEnd(editorBeatmap, lineAt(editorBeatmap, 0), 1005);
                // Retime the boxed-in middle unit (window < 5ms); the reported crash path.
                TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, lineAt(editorBeatmap, 1), 1, 1700, 1900);
                // Tap-stamp the same boxed-in unit.
                TypeBeatEditorOperations.StampUnitStart(editorBeatmap, lineAt(editorBeatmap, 1), 1, 1813);
                // Boundary drag onto a sub-span line, last so it does not widen the boxed-in word first.
                TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 1010);
            });

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddLineNearExistingStartIsRejected()
        {
            var editorBeatmap = createBeatmap(); // lines at 1000, 3000, 6000

            // Within MIN_SPAN_MS before an existing start -> rejected (no overlap).
            Assert.That(TypeBeatEditorOperations.AddLine(editorBeatmap, 5990, "x"), Is.Null);
            // Within MIN_SPAN_MS after an existing start -> rejected.
            Assert.That(TypeBeatEditorOperations.AddLine(editorBeatmap, 3010, "x"), Is.Null);
            // Exactly on an existing start -> rejected (no duplicate start_ms / zero-width line).
            Assert.That(TypeBeatEditorOperations.AddLine(editorBeatmap, 3000, "x"), Is.Null);

            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap), Has.Count.EqualTo(3));

            // A genuinely free slot IS accepted, keeps the boundary invariant, and reloads stable.
            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 4500, "inserted");
            Assert.That(added, Is.Not.Null);
            Assert.That(lineAt(editorBeatmap, 1).Line.EndTime, Is.EqualTo(4500));
            Assert.That(added!.Line.EndTime, Is.EqualTo(6000)); // true next line's start
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddLineBeforeTheSongStartsAtZero()
        {
            var editorBeatmap = createBeatmap(); // first line at 1000

            Assert.That(TypeBeatEditorOperations.CanAddLineAt(editorBeatmap, -1500), Is.True);

            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, -1500, "early");

            Assert.That(added!.Line.StartTime, Is.Zero);
            Assert.That(added.Line.Units[0].StartTime, Is.Zero);
            Assert.That(added.Line.EndTime, Is.EqualTo(1000));
            assertReloadStable(editorBeatmap);

            // There is one at 0 now.
            Assert.That(TypeBeatEditorOperations.CanAddLineAt(editorBeatmap, -1500), Is.False);
            Assert.That(TypeBeatEditorOperations.AddLine(editorBeatmap, -1500, "early"), Is.Null);
        }

        #region Word insertion / removal

        [Test]
        public void AddWordTakesTheGapAfterTheSelectedWordAndRemoveGivesItBack()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0); // "alpha beta": alpha [1000,1800], beta [1900,2800]

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, 0), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("alpha word beta"));
            Assert.That(line.Line.Units.Count, Is.EqualTo(3));
            Assert.That(line.Line.Units.Select(u => u.Text), Is.EqualTo(new[] { "alpha", "word", "beta" }));

            // The free gap between alpha and beta, so neither neighbour moved.
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(1800));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(1900));
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(1800));
            Assert.That(line.Line.Units[2].StartTime, Is.EqualTo(1900));
            Assert.That(line.Line.Units[1].Source, Is.EqualTo(TimingSource.Explicit));
            Assert.That(line.Line.Units.Select(u => u.StartTime), Is.Ordered);

            assertReloadStable(editorBeatmap);

            // Removing it again restores the line exactly (the word only ever held free space).
            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, line, 1), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("alpha beta"));
            Assert.That(line.Line.Units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000d, 1900d }));
            Assert.That(line.Line.Units.Select(u => u.EndTime), Is.EqualTo(new[] { 1800d, 2800d }));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddWordAppendsAtTheLineEndWhenNothingIsSelected()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // "gamma delta": delta [4300,5500], line ends 6000

            // -1 == no word focused: the word lands at the end of the line.
            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, -1), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("gamma delta word"));
            Assert.That(line.Line.Units[2].StartTime, Is.EqualTo(5500));
            Assert.That(line.Line.Units[2].EndTime, Is.EqualTo(6000)); // the free tail, 500ms < delta's 1200
            Assert.That(line.Line.Units.Select(u => u.StartTime), Is.Ordered);

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddWordCapsAnAppendAtTheAnchorsOwnDuration()
        {
            // A short last word with a long typeable tail: taking the WHOLE gap would hand the new
            // word a multi-second span, so it is capped at the anchor's own duration.
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Tail";
            beatmap.Metadata.AudioFile = "audio.mp3";

            addLine(beatmap, 0, "alpha", 1000, 5000, 2000, (1000, 1500));

            var editorBeatmap = new EditorBeatmap(beatmap);
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, -1), Is.True);
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(1500));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(2000)); // 500ms == alpha's duration, not the 3500ms tail

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddWordBisectsTheAnchorWhenWordsArePackedEdgeToEdge()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Packed";
            beatmap.Metadata.AudioFile = "audio.mp3";

            addLine(beatmap, 0, "alpha beta", 1000, 3000, 2800, (1000, 1900), (1900, 2800));

            var editorBeatmap = new EditorBeatmap(beatmap);
            var line = lineAt(editorBeatmap, 0);

            // Give alpha a subdivision in its SECOND half, which the bisection carves away.
            Assert.That(TypeBeatEditorOperations.AddSyllableBoundary(editorBeatmap, line, 0), Is.Not.Null);
            TypeBeatEditorOperations.SetSyllableBoundary(editorBeatmap, line, 0, 0, 1700);
            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Syllable));

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, 0), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("alpha word beta"));
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(1450)); // anchor halved
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(1450));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(1900));
            Assert.That(line.Line.Units[2].StartTime, Is.EqualTo(1900)); // beta untouched
            Assert.That(line.Line.Units[0].SyllableBoundaries, Is.Empty, "the boundary fell outside the shortened anchor");
            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Word), "no subdivision left anywhere");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void AddWordRefusesWhenThereIsNoRoom()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Tight";
            beatmap.Metadata.AudioFile = "audio.mp3";

            // Words packed edge to edge AND too short to halve into two MIN_SPAN words. A line
            // follows, so the 4 ms tail really is all the room there is (the LAST line has no such
            // wall since backlog 336, see AddWordAtTheTailOfTheLastLineGrowsTheLine).
            addLine(beatmap, 0, "a b", 1000, 1016, 1012, (1000, 1006), (1006, 1012));
            addLine(beatmap, 1, "c", 1016, 3000, 2000, (1016, 2000));

            var editorBeatmap = new EditorBeatmap(beatmap);
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, 0), Is.False, "no gap and an unsplittable anchor");
            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, -1), Is.False, "4ms of tail is under MIN_WORD_SPAN_MS");
            Assert.That(line.Line.RawText, Is.EqualTo("a b"));
            Assert.That(line.Line.Units.Count, Is.EqualTo(2));
        }

        [Test]
        public void AddWordRejectsTextThatIsNotASingleToken()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, 0, "(backing only)"), Is.False);
            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, 0, "two words"), Is.False);
            Assert.That(line.Line.RawText, Is.EqualTo("alpha beta"));
        }

        [Test]
        public void RemoveWordDropsItsTimingAndSubdivisionsAndLeavesAGap()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // "gamma delta": gamma [3000,4200], delta [4300,5500]

            Assert.That(TypeBeatEditorOperations.AddSyllableBoundary(editorBeatmap, line, 1), Is.Not.Null);
            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Syllable));

            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, line, 1), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("gamma"));
            Assert.That(line.Line.Units.Count, Is.EqualTo(1));
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(3000)); // survivor untouched
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(4200));
            // The TYPEABLE window does not shrink (the freed span stays a gap the player may still
            // be typing in), but the SUNG end is auto-derived from the last word, and removing the
            // tail word made "gamma" the last word: the vocal now stops where it does.
            Assert.That(line.Line.SingEndTime, Is.EqualTo(4200));
            Assert.That(line.Line.EndTime, Is.EqualTo(6000));
            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap).Select(o => o.Granularity),
                Is.All.EqualTo(TimingGranularity.Word), "the map's last subdivision went with the word");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void RemoveFirstWordKeepsTheLineBoundary()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, line, 0), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("beta"));
            Assert.That(line.Line.StartTime, Is.EqualTo(1000), "the line boundary is a separate degree of freedom");
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(1900));
            Assert.That(lineAt(editorBeatmap, 1).Line.StartTime, Is.EqualTo(3000)); // neighbours untouched

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void RemoveWordRefusesTheOnlyWordOfALine()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 2); // "omega", a single word

            // An empty line cannot exist in the format; the line delete is the way out.
            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, line, 0), Is.False);
            Assert.That(line.Line.RawText, Is.EqualTo("omega"));
            Assert.That(TypeBeatEditorOperations.OrderedLines(editorBeatmap), Has.Count.EqualTo(3));

            // Out of range is a no-op too.
            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, lineAt(editorBeatmap, 0), 5), Is.False);
            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, lineAt(editorBeatmap, 0), -1), Is.False);
        }

        [Test]
        public void RemoveWordNeverDemotesAnAuthoredMapBelowWordGranularity()
        {
            // A Word map whose ONLY hand-timed unit is the one being removed. Demoting to Line
            // would make the encoder omit words[] and silently discard the rest of the timing.
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Mixed";
            beatmap.Metadata.AudioFile = "audio.mp3";

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Line = new LyricLine
                {
                    RawText = "alpha beta",
                    StartTime = 1000,
                    EndTime = 4000,
                    SingEndTime = 2800,
                    Units = new[]
                    {
                        new TimedUnit { Text = "alpha", StartTime = 1000, EndTime = 1800, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "beta", StartTime = 1900, EndTime = 2800, Source = TimingSource.Interpolated },
                    },
                },
                Granularity = TimingGranularity.Word,
            });

            var editorBeatmap = new EditorBeatmap(beatmap);
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, line, 0), Is.True);

            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Word));
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(1900), "the surviving word keeps its authored span");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void WordOpsOnALineGranularityMapReInterpolateAndStayReloadStable()
        {
            var editorBeatmap = createLineGranularityBeatmap();
            var line = lineAt(editorBeatmap, 0); // "hello world"

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, 0), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("hello word world"));
            Assert.That(line.Line.Units.Count, Is.EqualTo(3));
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(line.Line.StartTime));
            Assert.That(line.Line.Units[^1].EndTime, Is.EqualTo(line.Line.SingEndTime).Within(1e-6));
            Assert.That(line.Line.Units.Select(u => u.StartTime), Is.Ordered);
            Assert.That(line.Line.Units.Select(u => u.Source), Is.All.EqualTo(TimingSource.Interpolated));
            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Line), "no word timing was authored");

            assertReloadStable(editorBeatmap);

            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, line, 1), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("hello world"));
            Assert.That(line.Line.Units.Count, Is.EqualTo(2));
            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Line));

            assertReloadStable(editorBeatmap);
        }

        #endregion

        #region Shared word boundary (the Shift+drag gesture on a touching edge)

        /// <summary>
        /// Same three lines as <see cref="createBeatmap"/>, except line 0's two words TOUCH
        /// (alpha [1000, 2000], beta [2000, 2800]) and start out Interpolated, so "the drag made
        /// them Explicit" is not vacuous. Line 1 keeps its real gap (gamma ends 4200, delta starts
        /// 4300) and is the non-touching case; line 2 is unchanged so reload derives the same
        /// tail-capped window.
        /// </summary>
        private static EditorBeatmap createTouchingBeatmap(double[]? alphaSyllables = null, double[]? betaSyllables = null)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Line = new LyricLine
                {
                    RawText = "alpha beta",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 2800,
                    Units = new[]
                    {
                        new TimedUnit
                        {
                            Text = "alpha",
                            StartTime = 1000,
                            EndTime = 2000,
                            Source = TimingSource.Interpolated,
                            SyllableBoundaries = alphaSyllables ?? System.Array.Empty<double>(),
                        },
                        new TimedUnit
                        {
                            Text = "beta",
                            StartTime = 2000,
                            EndTime = 2800,
                            Source = TimingSource.Interpolated,
                            SyllableBoundaries = betaSyllables ?? System.Array.Empty<double>(),
                        },
                    },
                },
                Granularity = alphaSyllables != null || betaSyllables != null ? TimingGranularity.Syllable : TimingGranularity.Word,
            });

            addLine(beatmap, 1, "gamma delta", 3000, 6000, 5500, (3000, 4200), (4300, 5500));
            addLine(beatmap, 2, "omega", 6000, 8000, 7000, (6000, 7000));

            return new EditorBeatmap(beatmap);
        }

        [Test]
        public void SharedUnitBoundaryMovesBothWordsAndBecomesExplicit()
        {
            var editorBeatmap = createTouchingBeatmap();
            var line = lineAt(editorBeatmap, 0);

            // The boundary alpha and beta share (2000) is dragged right to 2300: alpha grows and
            // beta shrinks by the same amount, so they stay touching with no gap opened.
            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, 2300);

            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(1000), "the far edges never move");
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(2300));
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(2300));
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(2800), "the far edges never move");
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(line.Line.Units[1].StartTime), "still touching");

            Assert.That(line.Line.Units[0].Source, Is.EqualTo(TimingSource.Explicit));
            Assert.That(line.Line.Units[1].Source, Is.EqualTo(TimingSource.Explicit));
            Assert.That(line.Line.Estimated, Is.False);

            // And leftward, from the same shared edge.
            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, 1400);
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(1400));
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(1400));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SharedUnitBoundaryIsOneUndoStep()
        {
            var editorBeatmap = createTouchingBeatmap();
            var line = lineAt(editorBeatmap, 0);

            int changes = 0;
            editorBeatmap.TransactionEnded += () => changes++;

            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, 2300);

            // Both words are written inside ONE outer transaction: the nested applyUnit calls must
            // not each surface as their own undo step.
            Assert.That(changes, Is.EqualTo(1), "both sides landed in a single transaction");
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(2300));
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(2300));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void RippleTrimCutsTheWordAndPullsTheRestOfTheLineIn()
        {
            var editorBeatmap = createThreeWordBeatmap();
            var line = lineAt(editorBeatmap, 0); // alpha [1000, 2000], beta [2100, 3000], gamma [3100, 4500]
            var next = lineAt(editorBeatmap, 1).Line;

            int changes = 0;
            editorBeatmap.TransactionEnded += () => changes++;

            Assert.That(TypeBeatEditorOperations.RippleTrimWord(editorBeatmap, line, 0, 1600), Is.True);

            Assert.That(changes, Is.EqualTo(1), "one undo step");
            assertWords(line, ("alpha", 1000, 1600, TimingSource.Explicit), ("beta", 1700, 2600, TimingSource.Explicit), ("gamma", 2700, 4100, TimingSource.Explicit));
            Assert.That(line.Line.EndTime, Is.EqualTo(5000), "the line keeps its own bounds");
            Assert.That(line.Line.SingEndTime, Is.EqualTo(4100), "the sung end follows the last word");
            Assert.That(lineAt(editorBeatmap, 1).Line, Is.SameAs(next), "the next line is untouched");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void RippleTrimKeepsTouchingWordsTouchingAndCarriesTheirSubdivisions()
        {
            var editorBeatmap = createTouchingBeatmap(alphaSyllables: new[] { 1200.0, 1700.0 }, betaSyllables: new[] { 2400.0 });
            var line = lineAt(editorBeatmap, 0); // alpha [1000, 2000] touches beta [2000, 2800]

            // A playhead between milliseconds, where adding a delta back on could leave the two a hair apart.
            const double cut = 1500.1;
            Assert.That(TypeBeatEditorOperations.RippleTrimWord(editorBeatmap, line, 0, cut), Is.True);

            var alpha = line.Line.Units[0];
            var beta = line.Line.Units[1];
            Assert.That(alpha.EndTime, Is.EqualTo(cut));
            Assert.That(beta.StartTime, Is.EqualTo(cut));
            Assert.That(beta.EndTime, Is.EqualTo(2300.1).Within(1e-6));
            Assert.That(alpha.SyllableBoundaries, Is.EqualTo(new[] { 1200.0 }), "what the cut took is gone");
            Assert.That(beta.SyllableBoundaries.Single(), Is.EqualTo(1900.1).Within(1e-6), "the moved word keeps its shape");
        }

        /// <summary>
        /// "one two three" touch, "four" stands after a gap and "five" touches it. The edge between one and two takes two
        /// and three along, up to four and no further, and down to one's shortest length.
        /// </summary>
        [TestCase(1500.1, 1500.1)]
        [TestCase(1250, 1250)]
        [TestCase(9000, 1700)]
        [TestCase(0, 1005)]
        public void RippleDragMovesTheTouchingRunUpToTheNextWord(double target, double expected)
        {
            var editorBeatmap = createLocalEditBeatmap("one two three four five", 1000, 3500, (1000, 1400), (1400, 1900), (1900, 2300), (2600, 3000), (3000, 3500));
            var line = lineAt(editorBeatmap, 0);

            int changes = 0;
            editorBeatmap.TransactionEnded += () => changes++;

            TypeBeatEditorOperations.RippleUnitBoundary(editorBeatmap, line, 0, target);

            var units = line.Line.Units;
            Assert.That(changes, Is.EqualTo(1), "one undo step");
            Assert.That((units[0].StartTime, units[0].EndTime), Is.EqualTo((1000d, expected)));
            Assert.That(units[1].StartTime, Is.EqualTo(expected), "still touching");
            Assert.That(units[1].EndTime, Is.EqualTo(expected + 500).Within(1e-6));
            Assert.That(units[2].StartTime, Is.EqualTo(units[1].EndTime), "still touching");
            Assert.That(units[2].EndTime, Is.EqualTo(expected + 900).Within(1e-6));
            Assert.That(units.Skip(3).Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (2600d, 3000d), (3000d, 3500d) }), "past the gap nothing moves");
        }

        /// <summary>A run that reaches the line's last word stops at the next line, and the sung end goes with it.</summary>
        [Test]
        public void RippleDragStopsAtTheEndOfTheLine()
        {
            var editorBeatmap = createTouchingBeatmap();
            var line = lineAt(editorBeatmap, 0); // alpha [1000, 2000], beta [2000, 2800], line end 3000

            TypeBeatEditorOperations.RippleUnitBoundary(editorBeatmap, line, 0, 2900);

            assertWords(line, ("alpha", 1000, 2200, TimingSource.Explicit), ("beta", 2200, 3000, TimingSource.Explicit));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(3000));
            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void RippleDragIgnoresWordsThatDoNotTouch()
        {
            var editorBeatmap = createThreeWordBeatmap();
            var line = lineAt(editorBeatmap, 0);
            var before = line.Line;

            foreach (int left in new[] { -1, 0, 1, 2, 7 })
                TypeBeatEditorOperations.RippleUnitBoundary(editorBeatmap, line, left, 2500);

            Assert.That(line.Line, Is.SameAs(before));
        }

        /// <summary>At or before its start, too close after it, or at or past its end: there is nothing to cut.</summary>
        [TestCase(900)]
        [TestCase(1000)]
        [TestCase(1004)]
        [TestCase(2000)]
        [TestCase(2050)]
        public void RippleTrimOutsideTheWordIsRefused(double time)
        {
            var editorBeatmap = createThreeWordBeatmap();
            var line = lineAt(editorBeatmap, 0);
            var before = line.Line;

            Assert.That(TypeBeatEditorOperations.RippleTrimWord(editorBeatmap, line, 0, time), Is.False);
            Assert.That(line.Line, Is.SameAs(before));
        }

        [Test]
        public void SharedUnitBoundaryClampsToBothMinSpans()
        {
            var editorBeatmap = createTouchingBeatmap();
            var line = lineAt(editorBeatmap, 0);

            // Dragged far left: the boundary stops MIN_SPAN after alpha's start (1005), so alpha
            // keeps a legal span rather than collapsing.
            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, -5000);
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(1000 + TypeBeatEditorOperations.MIN_WORD_SPAN_MS));
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(1000 + TypeBeatEditorOperations.MIN_WORD_SPAN_MS));

            // Dragged far right: MIN_SPAN before beta's end (2795).
            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, 99999);
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(2800 - TypeBeatEditorOperations.MIN_WORD_SPAN_MS));
            Assert.That(line.Line.Units[1].StartTime, Is.EqualTo(2800 - TypeBeatEditorOperations.MIN_WORD_SPAN_MS));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void SharedUnitBoundaryIgnoresWordsThatDoNotTouch()
        {
            var editorBeatmap = createTouchingBeatmap();
            var line = lineAt(editorBeatmap, 1); // gamma [3000, 4200], delta [4300, 5500]: a real gap.
            var before = line.Line;

            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, 4250);

            // A gap is legal data (a breath, an instrumental beat); the gesture must not close it.
            Assert.That(line.Line, Is.SameAs(before));
        }

        [Test]
        public void SharedUnitBoundaryIgnoresOutOfRangeIndices()
        {
            var editorBeatmap = createTouchingBeatmap();
            var line = lineAt(editorBeatmap, 0);
            var before = line.Line;

            // The LAST unit has no unit to its right, so it owns no shared boundary.
            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 1, 2300);
            Assert.That(line.Line, Is.SameAs(before));

            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, -1, 2300);
            Assert.That(line.Line, Is.SameAs(before));

            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 7, 2300);
            Assert.That(line.Line, Is.SameAs(before));
        }

        [Test]
        public void SharedUnitBoundaryIgnoresAPairTooNarrowToSplit()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";

            // Touching, but the pair spans 9ms: less than two MIN_WORD_SPAN_MS words fit, so there is
            // no boundary position that leaves both legal.
            addLine(beatmap, 0, "alpha beta", 1000, 3000, 2800, (1000, 1003), (1003, 1009));

            var editorBeatmap = new EditorBeatmap(beatmap);
            var line = lineAt(editorBeatmap, 0);
            var before = line.Line;

            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, 1035);

            Assert.That(line.Line, Is.SameAs(before));
        }

        [Test]
        public void SharedUnitBoundaryClampsSyllablesIntoBothNewSpans()
        {
            // alpha [1000, 2000] subdivided at 1500; beta [2000, 2800] subdivided at 2400.
            var editorBeatmap = createTouchingBeatmap(new double[] { 1500 }, new double[] { 2400 });
            var line = lineAt(editorBeatmap, 0);

            // Boundary right to 2600: alpha grows over beta's old subdivision, which is now outside
            // beta's [2600, 2800] span and is dropped, while alpha's own 1500 stays inside.
            TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, line, 0, 2600);

            Assert.That(line.Line.Units[0].SyllableBoundaries, Is.EqualTo(new[] { 1500d }), "still inside alpha");
            Assert.That(line.Line.Units[1].SyllableBoundaries, Is.Empty, "beta shrank past its subdivision");

            assertReloadStable(editorBeatmap);
        }

        #endregion

        [Test]
        public void ShiftingBeforeTheSongStopsAtItsStartAndSaysHowFarItWent()
        {
            var editorBeatmap = createBeatmap();

            Assert.That(TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, 50), Is.EqualTo(50));
            Assert.That(TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, -3000), Is.EqualTo(-1050));
            Assert.That(lineAt(editorBeatmap, 0).Line.StartTime, Is.Zero);
            Assert.That(TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, -3000), Is.Zero);
        }

        [Test]
        public void EverySequencedEditRemainsReloadStable()
        {
            var editorBeatmap = createBeatmap();

            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 3600);
            TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, lineAt(editorBeatmap, 1), 0, 3700, 4100);
            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "yeaaaaaaaah beta");
            TypeBeatEditorOperations.SplitLine(editorBeatmap, lineAt(editorBeatmap, 1), 1);
            TypeBeatEditorOperations.SetSingEnd(editorBeatmap, lineAt(editorBeatmap, 3), 6800);
            TypeBeatEditorOperations.AddWord(editorBeatmap, lineAt(editorBeatmap, 0), 0);
            Assert.That(TypeBeatEditorOperations.RemoveWord(editorBeatmap, lineAt(editorBeatmap, 0), 2), Is.True);
            TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, 120);
            TypeBeatEditorOperations.MergeWithNext(editorBeatmap, lineAt(editorBeatmap, 1));

            assertReloadStable(editorBeatmap);
        }

        #region Auto-derived sung end (backlog 246: the sung-end flag is gone)

        /// <summary>
        /// The same sheet as <see cref="createBeatmap"/>, except line 1 carries TRAILING VOCALS: its
        /// stored end_ms (5800) sits 300ms past its last word's end (5500). That is the shape an
        /// aligner estimate, or a flag dragged before backlog 246, leaves in real map data, and it is
        /// exactly the state the auto-derivation must not quietly overwrite.
        /// </summary>
        private static EditorBeatmap createTrailingVocalBeatmap()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";

            addLine(beatmap, 0, "alpha beta", 1000, 3000, 2800, (1000, 1800), (1900, 2800));
            addLine(beatmap, 1, "gamma delta", 3000, 6000, 5800, (3000, 4200), (4300, 5500));
            addLine(beatmap, 2, "omega", 6000, 8000, 7000, (6000, 7000));

            return new EditorBeatmap(beatmap);
        }

        /// <summary>
        /// (a) The sung end IS the last word's end: dragging that word's right edge, the gesture the
        /// removed blue flag used to own, carries end_ms with it, in both directions and through the
        /// rigid-move path too. A non-last line's typeable window does not move with it.
        /// </summary>
        [Test]
        public void RetimingTheLastWordCarriesTheLineSungEnd()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // "gamma delta", delta [4300, 5500], end_ms 5500

            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, line, 1, 4300, 5800);

            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(5800));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5800), "end_ms follows the last word right");
            Assert.That(line.Line.EndTime, Is.EqualTo(6000), "a non-last line's typeable window is not a sung end");

            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, line, 1, 4300, 5000);
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5000), "and left again");

            // Not only the edge drag: a rigid move of the last word moves its end too.
            TypeBeatEditorOperations.MoveUnit(editorBeatmap, line, 1, 4500);
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(5200));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5200));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// The LAST line's typeable window is reload-derived as min(song_end, singEnd + tail), so it
        /// is re-derived alongside an auto-synced sung end, exactly as the old flag drag did.
        /// </summary>
        [Test]
        public void RetimingTheLastLinesLastWordKeepsItsWindowReloadStable()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 2); // "omega" [6000, 7000], window to 8000

            // The window follows the last word with the tail it carried (8000 - 7000), backlog 336.
            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, line, 0, 6000, 6200);
            Assert.That(line.Line.SingEndTime, Is.EqualTo(6200));
            Assert.That(line.Line.EndTime, Is.EqualTo(7200));

            assertReloadStable(editorBeatmap);

            // A last line whose window runs far past its vocals: pulling the last word back must cap
            // the window at singEnd + tail, or reload would derive a shorter one than the editor showed.
            var longTail = new Beatmap();
            longTail.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            longTail.Metadata.Artist = "Op";
            longTail.Metadata.Title = "Test";
            longTail.Metadata.AudioFile = "audio.mp3";
            addLine(longTail, 0, "alpha", 1000, 6000, 2800, (1000, 2800));
            addLine(longTail, 1, "omega tail", 6000, 30000, 20000, (6000, 12000), (13000, 20000));

            var withTail = new EditorBeatmap(longTail);
            var last = lineAt(withTail, 1);

            TypeBeatEditorOperations.SetUnitEnd(withTail, last, 1, 13000, 14000);

            Assert.That(last.Line.SingEndTime, Is.EqualTo(14000));
            Assert.That(last.Line.EndTime, Is.EqualTo(14000 + TypeBeatEditorOperations.LAST_LINE_TAIL_MS));

            assertReloadStable(withTail);
        }

        /// <summary>
        /// (b) The other half of the rule, and the important half. An edit that does NOT move the
        /// last word must leave a trailing-vocal end_ms exactly as the map stores it: end_ms is what
        /// InstrumentalGaps perceives an instrumental stretch from, and the server mirrors those
        /// rules for the play-time anti-cheat gate, so a silent rewrite would re-rank honest plays.
        /// </summary>
        [Test]
        public void AnEditThatMissesTheLastWordLeavesTrailingVocalEndMsAlone()
        {
            var editorBeatmap = createTrailingVocalBeatmap();
            var line = lineAt(editorBeatmap, 1); // end_ms 5800, last word ends 5500

            // (i) retime an INTERIOR word.
            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, line, 0, 3100, 4000);
            Assert.That(line.Line.Units[0].EndTime, Is.EqualTo(4000));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5800), "an interior retime is not a sung-end decision");

            // (ii) retype the line (same word count, so every word keeps its timing).
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "gamma deltas"), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("gamma deltas"));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5800), "a text commit is not a sung-end decision");

            // (iii) drag the line boundary that starts it.
            TypeBeatEditorOperations.SetLineStart(editorBeatmap, line, 3050);
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5800));

            // (iv) bake a global offset: everything moves RIGIDLY, the gap between the last word and
            // the sung end is preserved rather than collapsed.
            TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, 100);
            Assert.That(line.Line.Units[^1].EndTime, Is.EqualTo(5600));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5900));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// (d) The consequence that matters on disk: a map whose last word was never re-timed saves
        /// its end_ms values verbatim, byte for byte, no matter what else the mapper edited.
        /// </summary>
        [Test]
        public void EndMsRoundTripsByteIdenticallyWhenTheLastWordWasNeverTouched()
        {
            var editorBeatmap = createTrailingVocalBeatmap();
            string[] before = lineEndMsFields(encode(editorBeatmap));

            Assert.That(before, Is.EqualTo(new[] { "\"end_ms\":2800", "\"end_ms\":5800", "\"end_ms\":7000" }));

            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, lineAt(editorBeatmap, 1), 0, 3100, 4000);
            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 1), "gamma deltas");
            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 3050);

            Assert.That(lineEndMsFields(encode(editorBeatmap)), Is.EqualTo(before), "no line's end_ms moved");
        }

        /// <summary>
        /// The LINE-level end_ms fields of an encoded map, in order. Word units carry an end_ms of
        /// their own, distinguishable because a word always writes "score" straight after it.
        /// </summary>
        private static string[] lineEndMsFields(string encoded)
            => Regex.Matches(encoded, "\"end_ms\":[0-9.eE+-]+(?:,\"score\")?")
                    .Select(m => m.Value)
                    .Where(v => !v.EndsWith(",\"score\"", StringComparison.Ordinal))
                    .ToArray();

        /// <summary>
        /// (c) The Line-granularity lever. Such a map has no word timing to author, so dragging its
        /// LAST block's end is the whole-line re-spread the flag used to perform, and it must land on
        /// exactly what SetSingEnd produced: same units, same end_ms, and NO promotion to Word.
        /// </summary>
        [Test]
        public void OnALineMapTheLastBlockEndDragIsTheOldSungEndRespread()
        {
            var viaBlock = createLineGranularityBeatmap();
            var viaFlag = createLineGranularityBeatmap();

            var dragged = lineAt(viaBlock, 1); // "second line here", three interpolated units to 5500
            int last = dragged.Line.Units.Count - 1;
            double interiorEndBefore = dragged.Line.Units[0].EndTime;

            TypeBeatEditorOperations.SetUnitEnd(viaBlock, dragged, last, dragged.Line.Units[last].StartTime, 5000);
            TypeBeatEditorOperations.SetSingEnd(viaFlag, lineAt(viaFlag, 1), 5000);

            var a = dragged.Line;
            var b = lineAt(viaFlag, 1).Line;

            Assert.Multiple(() =>
            {
                Assert.That(a.SingEndTime, Is.EqualTo(b.SingEndTime));
                Assert.That(a.EndTime, Is.EqualTo(b.EndTime));
                Assert.That(a.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(b.Units.Select(u => (u.StartTime, u.EndTime))));
                Assert.That(dragged.Granularity, Is.EqualTo(TimingGranularity.Line),
                    "the line lever does not author word timing, so the map is not promoted");
            });

            // The re-spread is real: EVERY unit moved, not just the dragged one.
            Assert.That(a.SingEndTime, Is.EqualTo(5000));
            Assert.That(a.Units[^1].EndTime, Is.EqualTo(5000));
            Assert.That(a.Units[0].EndTime, Is.Not.EqualTo(interiorEndBefore), "the interior words re-interpolated too");

            assertReloadStable(viaBlock);
        }

        #endregion

        #region The last line has no right-hand wall (backlog 336)

        /// <summary>
        /// The two-arm bug. createBeatmap's last line is [6000, 8000]: adding a line 200 ms before
        /// its end used to inherit only what was LEFT of that window (a 200 ms line, 160 ms sung),
        /// while one past 8000 got a full 2000. Now both get a real span, and the predecessor still
        /// ends exactly at the new line's start.
        /// </summary>
        [Test]
        public void AddLineJustBeforeTheLastLinesEndGetsAFullSpan()
        {
            var editorBeatmap = createBeatmap();

            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 7800);

            Assert.That(added, Is.Not.Null);
            // "new line" is two words, so the 2000 ms floor applies: [7800, 9800], sung to 7800 + 1600.
            Assert.That(added!.Line.EndTime - added.Line.StartTime, Is.GreaterThanOrEqualTo(TypeBeatEditorOperations.DEFAULT_APPEND_SPAN_MS));
            Assert.That(added.Line.EndTime, Is.EqualTo(9800));
            Assert.That(added.Line.SingEndTime, Is.EqualTo(9400));
            Assert.That(added.Line.Units[^1].EndTime, Is.EqualTo(9400).Within(1e-6), "the words spread over the sung span, not squashed");

            var predecessor = lineAt(editorBeatmap, 2);
            Assert.That(predecessor.Line.EndTime, Is.EqualTo(7800), "the old last line ends where the new one starts");
            Assert.That(lineAt(editorBeatmap, 3), Is.SameAs(added));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>A line added INSIDE the map is still bounded by the line that follows it.</summary>
        [Test]
        public void AddLineBetweenTwoLinesIsStillBoundedByTheFollowingLine()
        {
            var editorBeatmap = createBeatmap();

            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 5800);

            Assert.That(added!.Line.EndTime, Is.EqualTo(6000), "walled by the next line's start, 200 ms or not");
            Assert.That(lineAt(editorBeatmap, 1).Line.EndTime, Is.EqualTo(5800));
            Assert.That(lineAt(editorBeatmap, 3).Line.StartTime, Is.EqualTo(6000));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>The appended span scales with the text (400 ms a word, 2000 ms floor) and stops at the song's end.</summary>
        [Test]
        public void AppendedSpanScalesWithTheTextAndIsCappedByTheTrack()
        {
            Assert.That(TypeBeatEditorOperations.AppendSpanFor("new line"), Is.EqualTo(2000));
            Assert.That(TypeBeatEditorOperations.AppendSpanFor("one two three four five six seven"), Is.EqualTo(2800));

            var editorBeatmap = createBeatmap();
            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 9000, "one two three four five six seven");
            Assert.That(added!.Line.EndTime, Is.EqualTo(11800));

            var capped = createBeatmap();
            TypeBeatEditorOperations.SetTrackLengthSource(capped, () => 9500);
            var nearTheEnd = TypeBeatEditorOperations.AddLine(capped, 7800);
            Assert.That(nearTheEnd!.Line.EndTime, Is.EqualTo(9500), "never past the song's end");

            assertReloadStable(capped);
        }

        /// <summary>
        /// When the old last line reaches further than the default span, the new line inherits that
        /// reach, with its sung end pulled up so the tail stays inside what reload can derive.
        /// </summary>
        [Test]
        public void AddLineInheritsALongerReachReloadStably()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Long";
            beatmap.Metadata.AudioFile = "audio.mp3";
            addLine(beatmap, 0, "alpha", 1000, 20000, 18000, (1000, 18000));

            var editorBeatmap = new EditorBeatmap(beatmap);
            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 2000);

            Assert.That(added!.Line.EndTime, Is.EqualTo(20000));
            Assert.That(added.Line.EndTime - added.Line.SingEndTime, Is.LessThanOrEqualTo(TypeBeatEditorOperations.LAST_LINE_TAIL_MS));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// The derived-end rule. The last line [6000, 8000] sung to 7000 carries a 1000 ms tail;
        /// its last word moved later carries the window out past 8000 (the old wall), moved earlier
        /// shrinks it, and every step reloads to exactly what the editor showed.
        /// </summary>
        [Test]
        public void TheLastLinesEndFollowsItsLastWordBothWays()
        {
            var editorBeatmap = createBeatmap();
            var last = lineAt(editorBeatmap, 2);

            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, last, 0, 6000, 9500);
            Assert.That(last.Line.Units[0].EndTime, Is.EqualTo(9500), "no wall at the old EndTime");
            Assert.That(last.Line.SingEndTime, Is.EqualTo(9500));
            Assert.That(last.Line.EndTime, Is.EqualTo(10500));
            assertReloadStable(editorBeatmap);

            TypeBeatEditorOperations.MoveUnit(editorBeatmap, last, 0, 9000);
            Assert.That(last.Line.Units[0].EndTime, Is.EqualTo(12500), "a rigid move is not walled either");
            Assert.That(last.Line.EndTime, Is.EqualTo(13500));
            assertReloadStable(editorBeatmap);

            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, last, 0, 9000, 10000);
            Assert.That(last.Line.SingEndTime, Is.EqualTo(10000));
            Assert.That(last.Line.EndTime, Is.EqualTo(11000), "and it shrinks with the word");
            assertReloadStable(editorBeatmap);

            // Tap timing goes through the same ceiling: stamping the start past the word's end
            // pushes the end to start + MIN_WORD_SPAN_MS, and the line follows.
            TypeBeatEditorOperations.StampUnitStart(editorBeatmap, last, 0, 10500);
            Assert.That(last.Line.Units[0].StartTime, Is.EqualTo(10500));
            Assert.That(last.Line.Units[0].EndTime, Is.EqualTo(10505));
            Assert.That(last.Line.EndTime, Is.EqualTo(11505));
            assertReloadStable(editorBeatmap);
        }

        /// <summary>The song's end is the one wall the last line has.</summary>
        [Test]
        public void TheLastLinesWordNeverPassesTheTrackLength()
        {
            var editorBeatmap = createBeatmap();
            TypeBeatEditorOperations.SetTrackLengthSource(editorBeatmap, () => 12000);
            var last = lineAt(editorBeatmap, 2);

            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, last, 0, 6000, 15000);
            Assert.That(last.Line.Units[0].EndTime, Is.EqualTo(12000));
            Assert.That(last.Line.SingEndTime, Is.EqualTo(12000));
            Assert.That(last.Line.EndTime, Is.EqualTo(12000), "the tail is cut by the song's end");

            TypeBeatEditorOperations.MoveUnit(editorBeatmap, last, 0, 20000);
            Assert.That(last.Line.Units[0].EndTime, Is.EqualTo(12000), "a move cannot push it past either");

            assertReloadStable(editorBeatmap);

            // An unknown length (null source) leaves the line uncapped, never capped at zero.
            var unknown = createBeatmap();
            TypeBeatEditorOperations.SetTrackLengthSource(unknown, () => null);
            TypeBeatEditorOperations.SetUnitEnd(unknown, lineAt(unknown, 2), 0, 6000, 15000);
            Assert.That(lineAt(unknown, 2).Line.Units[0].EndTime, Is.EqualTo(15000));
        }

        /// <summary>A group of words on the last line is not walled by the line's EndTime either.</summary>
        [Test]
        public void AGroupMoveOnTheLastLineCarriesItsEnd()
        {
            var editorBeatmap = createBeatmap();
            var last = lineAt(editorBeatmap, 2);

            TypeBeatEditorOperations.EditUnitGroup(editorBeatmap, last, new[] { 0 }, new[] { 6000.0 }, new[] { 7000.0 }, 2500,
                TypeBeatEditorOperations.UnitGroupEdit.Move);

            Assert.That(last.Line.Units[0].EndTime, Is.EqualTo(9500));
            Assert.That(last.Line.EndTime, Is.EqualTo(10500));
            assertReloadStable(editorBeatmap);
        }

        /// <summary>An INTERIOR line keeps its wall: the next line's start.</summary>
        [Test]
        public void AnInteriorLinesWordStillStopsAtTheNextLine()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1); // "gamma delta", delta [4300, 5500], next line at 6000

            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, line, 1, 4300, 7000);
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(6000));
            Assert.That(line.Line.EndTime, Is.EqualTo(6000));

            TypeBeatEditorOperations.MoveUnit(editorBeatmap, line, 1, 9000);
            Assert.That(line.Line.Units[1].EndTime, Is.EqualTo(6000));
            Assert.That(line.Line.EndTime, Is.EqualTo(6000));
            Assert.That(lineAt(editorBeatmap, 2).Line.StartTime, Is.EqualTo(6000));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// Add word at the tail of the LAST line: the old wall (20 ms of tail) refused it, now the
        /// word is placed after the anchor and the line grows to take it.
        /// </summary>
        [Test]
        public void AddWordAtTheTailOfTheLastLineGrowsTheLine()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Tight";
            beatmap.Metadata.AudioFile = "audio.mp3";
            addLine(beatmap, 0, "a b", 1000, 1100, 1080, (1000, 1040), (1040, 1080));

            var editorBeatmap = new EditorBeatmap(beatmap);
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, line, -1), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("a b word"));
            Assert.That(line.Line.Units[2].StartTime, Is.EqualTo(1080));
            Assert.That(line.Line.Units[2].EndTime, Is.EqualTo(1120), "the anchor's own width, not clamped to the old end");
            Assert.That(line.Line.SingEndTime, Is.EqualTo(1120));
            Assert.That(line.Line.EndTime, Is.EqualTo(1140), "the 20 ms tail rides along");

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// Save and reopen an appended (and then edited) last line, then save again: the second save
        /// is byte-identical to the first, so the decoder derives nothing differently for it.
        /// </summary>
        [Test]
        public void AnAppendedLineRoundTripsAsTheIdentity()
        {
            var editorBeatmap = createBeatmap();
            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, 7800);
            TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, added!, 1, added!.Line.Units[1].StartTime, 10200);
            Assert.That(added.Line.EndTime, Is.GreaterThan(9800), "the edited last line grew");

            assertReloadStable(editorBeatmap);

            string first = encode(editorBeatmap);

            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(first));
            using var reader = new typebeat.Game.IO.LineBufferedReader(stream);
            var decoded = typebeat.Game.Beatmaps.Formats.Decoder.GetDecoder<Beatmap>(reader).Decode(reader);

            Assert.That(encode(new EditorBeatmap(decoded)), Is.EqualTo(first));
        }

        #endregion

        #region Line box word count changes are local (backlog 340)

        /// <summary>
        /// One hand-timed line under test at [<paramref name="start"/>, 6000] and a following line
        /// "next" [6000, 8000] (sung end 7000), so the line under test is INTERIOR and its tail wall
        /// is 6000.
        /// </summary>
        private static EditorBeatmap createLocalEditBeatmap(string text, double start, double singEnd, params (double s, double e)[] words)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";

            addLine(beatmap, 0, text, start, 6000, singEnd, words);
            addLine(beatmap, 1, "next", 6000, 8000, 7000, (6000, 7000));

            return new EditorBeatmap(beatmap);
        }

        /// <summary>"i am the walrus": i [1000,1150], am [1400,1600], the [2500,2700], walrus [2750,3900].</summary>
        private static EditorBeatmap createWalrusBeatmap()
            => createLocalEditBeatmap("i am the walrus", 1000, 3900, (1000, 1150), (1400, 1600), (2500, 2700), (2750, 3900));

        private static void assertWords(TypeBeatHitObject hitObject, params (string text, double start, double end, TimingSource source)[] expected)
        {
            var units = hitObject.Line.Units;

            Assert.That(hitObject.Line.RawText, Is.EqualTo(string.Join(' ', expected.Select(w => w.text))));
            Assert.That(units.Count, Is.EqualTo(expected.Length), "unit count");

            Assert.Multiple(() =>
            {
                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.That(units[i].Text, Is.EqualTo(expected[i].text), $"word {i} text");
                    Assert.That(units[i].StartTime, Is.EqualTo(expected[i].start).Within(1e-6), $"word {i} ({expected[i].text}) start");
                    Assert.That(units[i].EndTime, Is.EqualTo(expected[i].end).Within(1e-6), $"word {i} ({expected[i].text}) end");
                    Assert.That(units[i].Source, Is.EqualTo(expected[i].source), $"word {i} ({expected[i].text}) source");
                }
            });
        }

        private const TimingSource explicit_timing = TimingSource.Explicit;

        [Test]
        public void LineBoxAppendPlacesOnlyTheNewWord()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "i am the walrus yeah"), Is.True);

            // The free gap after "walrus", capped at walrus's own 1150.
            assertWords(line,
                ("i", 1000, 1150, explicit_timing), ("am", 1400, 1600, explicit_timing),
                ("the", 2500, 2700, explicit_timing), ("walrus", 2750, 3900, explicit_timing),
                ("yeah", 3900, 5050, explicit_timing));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(5050), "a new last word carries the sung end");
            Assert.That(line.Line.EndTime, Is.EqualTo(6000));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>The line box and the add-word button share one placement rule, so they agree.</summary>
        [Test]
        public void LineBoxAppendMatchesTheAddWordButton()
        {
            var typed = createWalrusBeatmap();
            var clicked = createWalrusBeatmap();

            TypeBeatEditorOperations.SetLineText(typed, lineAt(typed, 0), "i am the walrus yeah");
            TypeBeatEditorOperations.AddWord(clicked, lineAt(clicked, 0), 3, "yeah");

            Assert.That(encode(typed), Is.EqualTo(encode(clicked)));
        }

        [Test]
        public void LineBoxAppendingTwoSharesTheCappedGap()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "i am the walrus yeah yeah");

            // Cap is 2 x 1150 = 2300 but the wall is the line's end at 6000: 2100 split evenly.
            assertWords(line,
                ("i", 1000, 1150, explicit_timing), ("am", 1400, 1600, explicit_timing),
                ("the", 2500, 2700, explicit_timing), ("walrus", 2750, 3900, explicit_timing),
                ("yeah", 3900, 4950, explicit_timing), ("yeah", 4950, 6000, explicit_timing));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void LineBoxInsertionInTheMiddleTakesTheGapAfterItsAnchor()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "i am not the walrus");

            assertWords(line,
                ("i", 1000, 1150, explicit_timing), ("am", 1400, 1600, explicit_timing),
                ("not", 1600, 1800, explicit_timing),
                ("the", 2500, 2700, explicit_timing), ("walrus", 2750, 3900, explicit_timing));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(3900), "the last word did not move");

            assertReloadStable(editorBeatmap);
        }

        /// <summary>At the head there is no word before, and "i" starts on the line's start: it gives up its first half.</summary>
        [Test]
        public void LineBoxPrependHalvesTheFirstWord()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "oh i am the walrus");

            assertWords(line,
                ("oh", 1000, 1075, explicit_timing), ("i", 1075, 1150, explicit_timing),
                ("am", 1400, 1600, explicit_timing), ("the", 2500, 2700, explicit_timing),
                ("walrus", 2750, 3900, explicit_timing));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void LineBoxRewordedRunKeepsTheSpanTheOldWordHeld()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "i am a big walrus");

            // "the" [2500, 2700] becomes "a big", char-weighted (weights 2 and 4) inside it.
            assertWords(line,
                ("i", 1000, 1150, explicit_timing), ("am", 1400, 1600, explicit_timing),
                ("a", 2500, 2500 + 200.0 / 3, explicit_timing), ("big", 2500 + 200.0 / 3, 2700, explicit_timing),
                ("walrus", 2750, 3900, explicit_timing));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void LineBoxDeletionLeavesAGapAndMovesNoNeighbour()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "i am the");

            assertWords(line,
                ("i", 1000, 1150, explicit_timing), ("am", 1400, 1600, explicit_timing),
                ("the", 2500, 2700, explicit_timing));
            Assert.That(line.Line.SingEndTime, Is.EqualTo(2700), "the tail word went, so the sung end follows the new last word");
            Assert.That(line.Line.EndTime, Is.EqualTo(6000), "an interior line keeps its window");
            assertReloadStable(editorBeatmap);

            // And from the middle: the gap stays a gap.
            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "i the");

            assertWords(line, ("i", 1000, 1150, explicit_timing), ("the", 2500, 2700, explicit_timing));
            assertReloadStable(editorBeatmap);
        }

        /// <summary>Nothing in common with the old line: there is nothing to keep, so the whole line is redistributed as before.</summary>
        [Test]
        public void LineBoxWholeLineRewriteRedistributes()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            // Five words over four, so this is a word count change (four would keep every span).
            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "we were all together now");

            var expected = LrcParser.InterpolateUnits("we were all together now", 1000, 3900);

            assertWords(line, expected.Select(u => (u.Text, u.StartTime, u.EndTime, u.Source)).ToArray());
            Assert.That(line.Line.Units.All(u => u.Source != TimingSource.Explicit), Is.True, "nobody hand-timed these");

            assertReloadStable(editorBeatmap);
        }

        /// <summary>A change with no room for its words (no gap, neither neighbour wide enough to halve) also redistributes.</summary>
        [Test]
        public void LineBoxInsertionWithNoRoomRedistributes()
        {
            var editorBeatmap = createLocalEditBeatmap("a b", 1000, 1018, (1000, 1009), (1009, 1018));
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "a new b");

            // Neither 9ms anchor can be halved into two legal words. The full redistribution
            // retains the 5ms floor while fitting all three words into the available 18ms.
            assertWords(line,
                ("a", 1000, 1005, TimingSource.Interpolated),
                ("new", 1005, 1013, TimingSource.Interpolated),
                ("b", 1013, 1018, TimingSource.Interpolated));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// Repeated words: the alignment is a longest common subsequence, not a leftmost walk. A
        /// "na" typed onto "na na na" is read as appended (all three keep their spans), and a "na"
        /// typed in FRONT of "oh na na" keeps all three old words, where the leftmost walk would
        /// pair the new first "na" with the old second one and lose "oh".
        /// </summary>
        [Test]
        public void LineBoxRepeatedWordsKeepEveryOldWord()
        {
            var editorBeatmap = createLocalEditBeatmap("na na na", 1000, 1800, (1000, 1200), (1300, 1500), (1600, 1800));
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "na na na na");

            assertWords(line,
                ("na", 1000, 1200, explicit_timing), ("na", 1300, 1500, explicit_timing),
                ("na", 1600, 1800, explicit_timing), ("na", 1800, 2000, explicit_timing));
            assertReloadStable(editorBeatmap);

            // The line opens 500 ms before "oh": a head insertion takes the END of that gap, next to
            // the word it precedes, capped at that word's own 300.
            editorBeatmap = createLocalEditBeatmap("oh na na", 500, 1800, (1000, 1300), (1300, 1500), (1600, 1800));
            line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "na oh na na");

            assertWords(line,
                ("na", 700, 1000, explicit_timing), ("oh", 1000, 1300, explicit_timing),
                ("na", 1300, 1500, explicit_timing), ("na", 1600, 1800, explicit_timing));
            assertReloadStable(editorBeatmap);
        }

        /// <summary>Packed edge to edge: the word before is bisected and the new words share its second half.</summary>
        [Test]
        public void LineBoxInsertionIntoAPackedLineBisectsTheAnchor()
        {
            var editorBeatmap = createLocalEditBeatmap("alpha beta", 1000, 2800, (1000, 1800), (1800, 2800));
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "alpha x y beta");

            assertWords(line,
                ("alpha", 1000, 1400, explicit_timing),
                ("x", 1400, 1600, explicit_timing), ("y", 1600, 1800, explicit_timing),
                ("beta", 1800, 2800, explicit_timing));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// A bisected anchor is RESIZED, as the add-word button's is: its boundary inside the half it
        /// keeps stays at its own time, the one in the half it gave up goes with that half, and the
        /// new word arrives with no subdivision of its own.
        /// </summary>
        [Test]
        public void LineBoxInsertionAfterASubdividedAnchorDropsTheBoundaryItGaveUp()
        {
            var editorBeatmap = createLocalEditBeatmap("alpha beta", 1000, 2800, (1000, 1800), (1800, 2800));
            var line = lineAt(editorBeatmap, 0);

            subdivide(editorBeatmap, 0, 0, boundaries: new[] { 1200d, 1600 });

            foreach (var o in TypeBeatEditorOperations.OrderedLines(editorBeatmap))
                o.Granularity = TimingGranularity.Syllable;

            // What the box shows, with a word typed in: the mapper commits alpha's pipes as seen.
            string shown = TypeBeatEditorOperations.PipeDisplayText(line.Line);
            Assert.That(shown, Does.EndWith(" beta"));
            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, shown.Replace(" beta", " new beta"));

            assertWords(line,
                ("alpha", 1000, 1400, explicit_timing), ("new", 1400, 1800, explicit_timing), ("beta", 1800, 2800, explicit_timing));

            Assert.Multiple(() =>
            {
                Assert.That(line.Line.Units[0].SyllableBoundaries, Is.EqualTo(new[] { 1200d }), "kept at its own time");
                Assert.That(line.Line.Units[1].SyllableBoundaries, Is.Empty);
                Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Syllable), "alpha is still subdivided");
            });

            assertReloadStable(editorBeatmap);
        }

        /// <summary>A kept word's subdivision is kept verbatim, not rescaled into a redistributed span.</summary>
        [Test]
        public void LineBoxInsertionKeepsAnUntouchedWordsSubdivisionVerbatim()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            subdivide(editorBeatmap, 0, 3, boundaries: new[] { 3100d }, splits: new[] { 2 },
                rests: new[] { new WordPause(3300, 3400, 4) });

            foreach (var o in TypeBeatEditorOperations.OrderedLines(editorBeatmap))
                o.Granularity = TimingGranularity.Syllable;

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "oh " + TypeBeatEditorOperations.PipeDisplayText(line.Line));

            var walrus = line.Line.Units[4];

            Assert.Multiple(() =>
            {
                Assert.That((walrus.StartTime, walrus.EndTime), Is.EqualTo((2750d, 3900d)));
                Assert.That(walrus.SyllableBoundaries, Is.EqualTo(new[] { 3100d }));
                Assert.That(walrus.SyllableSplits, Is.EqualTo(new[] { 2 }));
                Assert.That(walrus.Pauses, Is.EqualTo(new[] { new WordPause(3300, 3400, 4) }));
            });

            assertReloadStable(editorBeatmap);
        }

        /// <summary>A pipe typed on the inserted word subdivides it in the span it was placed in.</summary>
        [Test]
        public void LineBoxPipeOnTheInsertedWordSubdividesIt()
        {
            var editorBeatmap = createWalrusBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "i am the walrus ye|ah");

            assertWords(line,
                ("i", 1000, 1150, explicit_timing), ("am", 1400, 1600, explicit_timing),
                ("the", 2500, 2700, explicit_timing), ("walrus", 2750, 3900, explicit_timing),
                ("yeah", 3900, 5050, explicit_timing));
            Assert.That(line.Line.Units[4].SyllableBoundaries, Is.EqualTo(new[] { 4475d }), "cut into two equal halves");
            Assert.That(TypeBeatEditorOperations.PipeDisplayText(line.Line), Does.EndWith(" ye|ah"));
            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Syllable), "promoted so the encoder keeps it");

            assertReloadStable(editorBeatmap);
        }

        /// <summary>The whole local placement, sung end included, is one transaction and one undo step.</summary>
        [Test]
        public void LineBoxAppendIsOneUndoStep()
        {
            var editorBeatmap = createWalrusBeatmap();
            var changeHandler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());

            int changes = 0;
            editorBeatmap.TransactionEnded += () => changes++;

            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "i am the walrus yeah");

            Assert.That(changes, Is.EqualTo(1), "one transaction");
            Assert.That(lineAt(editorBeatmap, 0).Line.SingEndTime, Is.EqualTo(5050));

            changeHandler.RestoreState(-1);

            assertWords(lineAt(editorBeatmap, 0),
                ("i", 1000, 1150, explicit_timing), ("am", 1400, 1600, explicit_timing),
                ("the", 2500, 2700, explicit_timing), ("walrus", 2750, 3900, explicit_timing));
            Assert.That(lineAt(editorBeatmap, 0).Line.SingEndTime, Is.EqualTo(3900), "the sung end came back with it");
            Assert.That(changeHandler.CanUndo.Value, Is.False, "and that was the only step");
        }

        /// <summary>
        /// A divider times the piece on its right, so retyping the other pieces of a word leaves it where it
        /// was, whether or not the number of pieces changed with them. "fortold" is [1000,2000] and "me"
        /// [2500,3000].
        /// </summary>
        [TestCase("for|told me", "4|told me", new[] { 1200d }, TestName = "RetypedWordKeepsTheCutOfAnUnchangedPiece(first piece)")]
        [TestCase("for|to|ld me", "4|to|ld me", new[] { 1200d, 1600d }, TestName = "RetypedWordKeepsTheCutOfAnUnchangedPiece(first of three)")]
        [TestCase("for|to|ld me", "4|told me", new[] { 1200d }, TestName = "RetypedWordKeepsTheCutOfAnUnchangedPiece(a cut taken out)")]
        [TestCase("for|told me", "4|to|ld me", new[] { 1200d, 1600d }, TestName = "RetypedWordKeepsTheCutOfAnUnchangedPiece(a cut put in)")]
        [TestCase("for|to|ld me", "to|ld me", new[] { 1600d }, TestName = "RetypedWordKeepsTheCutOfAnUnchangedPiece(first piece typed out)")]
        [TestCase("for|told me", "4|told it me", new[] { 1200d }, TestName = "RetypedWordKeepsTheCutOfAnUnchangedPiece(a word added)")]
        public void RetypedWordKeepsTheCutOfAnUnchangedPiece(string before, string after, double[] expected)
        {
            var editorBeatmap = createLocalEditBeatmap(before.Replace("|", string.Empty), 1000, 3000, (1000, 2000), (2500, 3000));
            subdivide(editorBeatmap, 0, 0, before.StartsWith("for|to|ld", StringComparison.Ordinal) ? new[] { 1200d, 1600d } : new[] { 1200d },
                before.StartsWith("for|to|ld", StringComparison.Ordinal) ? new[] { 3, 5 } : new[] { 3 });
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.PipeDisplayText(line.Line), Is.EqualTo(before));
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, after), Is.True);

            Assert.That(TypeBeatEditorOperations.PipeDisplayText(line.Line), Is.EqualTo(after));
            Assert.That(line.Line.Units[0].SyllableBoundaries, Is.EqualTo(expected).Within(1e-6));
            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// Another word typed over a divided one is divided where the mapper typed it, as a word that had no dividers is.
        /// With as many dividers as before, each keeps its time.
        /// </summary>
        [TestCase("wait|ing me", new[] { 1500d }, new[] { 4 })]
        [TestCase("un|e|ven|ly me", new[] { 1100d, 1600d, 1900d }, new[] { 2, 3, 6 })]
        [TestCase("un|e|ven|ness|es me", new[] { 1200d, 1400d, 1600d, 1800d }, new[] { 2, 3, 6, 10 })]
        [TestCase("waiting me", new[] { 1100d, 1600d, 1900d }, null)]
        public void AnotherWordTypedOverADividedOneHasTheDividersTypedInIt(string typed, double[] times, int[]? cuts)
        {
            var editorBeatmap = createLocalEditBeatmap("acquaintance me", 1000, 3000, (1000, 2000), (2500, 3000));
            subdivide(editorBeatmap, 0, 0, new[] { 1100d, 1600d, 1900d }, new[] { 2, 7, 10 });
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, typed), Is.True);

            if (cuts != null)
            {
                Assert.That(TypeBeatEditorOperations.PipeDisplayText(line.Line), Is.EqualTo(typed));
                Assert.That(line.Line.Units[0].SyllableSplits, Is.EqualTo(cuts));
                Assert.That(line.Line.Units[0].SyllableBoundaries, Is.EqualTo(times).Within(1e-6));
            }

            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// A word that still waits for its romanisation is sung inside its line like any other, so a line that is made
        /// shorter does not close late for it once the map is opened again.
        /// </summary>
        [Test]
        public void AWaitingWordStaysInsideALineThatIsMadeShorter()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0).Line;

            lineAt(editorBeatmap, 0).Line = new LyricLine
            {
                RawText = line.RawText,
                StartTime = line.StartTime,
                EndTime = line.EndTime,
                SingEndTime = line.SingEndTime,
                Units = line.Units,
                Original = "alpha beta 君",
                UnromanisedWords = new[] { new UnromanisedWord(2, "君", 2800, 3000) },
            };

            TypeBeatEditorOperations.SetLineStart(editorBeatmap, lineAt(editorBeatmap, 1), 2500);

            var waiting = lineAt(editorBeatmap, 0).Line.UnromanisedWords.Single();
            Assert.That((waiting.StartTime, waiting.EndTime), Is.EqualTo((2500d, 2500d)));
            assertReloadStable(editorBeatmap);
        }

        /// <summary>A rest prints the same pipe and starts the same piece, so it stays with it too.</summary>
        [Test]
        public void RetypedWordKeepsTheRestBeforeAnUnchangedPiece()
        {
            var editorBeatmap = createLocalEditBeatmap("fortold me", 1000, 3000, (1000, 2000), (2500, 3000));
            subdivide(editorBeatmap, 0, 0, rests: new[] { new WordPause(1200, 1600, 3) });
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "4|told me");

            Assert.That(line.Line.Units[0].Pauses, Is.EqualTo(new[] { new WordPause(1200, 1600, 1) }));
            Assert.That(line.Line.Units[0].SyllableBoundaries, Is.Empty);
            assertReloadStable(editorBeatmap);
        }

        /// <summary>Two words written as one, the first respelled: the second still starts when it was sung.</summary>
        [Test]
        public void WordsJoinedByACutKeepTheStartOfTheSecond()
        {
            var editorBeatmap = createLocalEditBeatmap("for told me", 1000, 3000, (1000, 1200), (1200, 2000), (2500, 3000));
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "4|told me");

            assertWords(line, ("4told", 1000, 2000, explicit_timing), ("me", 2500, 3000, explicit_timing));
            Assert.That(line.Line.Units[0].SyllableBoundaries, Is.EqualTo(new[] { 1200d }).Within(1e-6));
            assertReloadStable(editorBeatmap);
        }

        #endregion
    }
}
