// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// RIPPLE TRIM: ends word <paramref name="unitIndex"/> at <paramref name="time"/> and moves every later word of the
        /// line earlier by what was cut off, so the gap the cut would leave is closed. One undo step.
        ///
        /// <para>The trimmed word is a RESIZE and the words after it a rigid MOVE, under <see cref="retime"/>'s own rules
        /// for each: the cut word keeps the subdivisions, pauses and holds that still fit, the moved ones keep their whole
        /// shape. Gaps that were already between later words stay as they were. The other lines never move, and the sung
        /// end follows the last word as it does for any edit. Refused (returns false) unless the time is inside the word,
        /// at least <see cref="MIN_WORD_SPAN_MS"/> after its start.</para>
        /// </summary>
        public static bool RippleTrimWord(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double time)
        {
            var line = hitObject.Line;

            if (!editorBeatmap.HitObjects.Contains(hitObject) || unitIndex < 0 || unitIndex >= line.Units.Count)
                return false;

            if (time < line.Units[unitIndex].StartTime + MIN_WORD_SPAN_MS || time >= line.Units[unitIndex].EndTime)
                return false;

            ripple(editorBeatmap, hitObject, unitIndex, line.Units.Count - 1, time);
            return true;
        }

        /// <summary>
        /// RIPPLE DRAG: moves the edge word <paramref name="leftIndex"/> shares with the next word to <paramref name="newTime"/>,
        /// and every word TOUCHING on from there with it by the same amount, so only the left word changes length. This is
        /// the Ctrl+Shift gesture on a word edge; Shift alone keeps the words after the edge where they end
        /// (<see cref="SetSharedUnitBoundary"/>). One undo step.
        ///
        /// <para>The moved run ends at the first gap: words past it keep their times. It stops where it meets the next word
        /// (or the end of the line), and where the left word is down to <see cref="MIN_WORD_SPAN_MS"/>. No-op unless the two
        /// words touch exactly, the rule <see cref="SetSharedUnitBoundary"/> has.</para>
        /// </summary>
        public static void RippleUnitBoundary(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int leftIndex, double newTime)
        {
            var units = hitObject.Line.Units;

            if (leftIndex < 0 || leftIndex + 1 >= units.Count || units[leftIndex].EndTime != units[leftIndex + 1].StartTime)
                return;

            int last = leftIndex + 1;

            while (last + 1 < units.Count && units[last].EndTime == units[last + 1].StartTime)
                last++;

            double wall = unitCeiling(editorBeatmap, hitObject, last);
            double min = units[leftIndex].StartTime + MIN_WORD_SPAN_MS;
            double max = wall - (units[last].EndTime - units[leftIndex].EndTime);

            // An imported word may already be shorter than the authoring minimum, with no room after the run to grow it.
            if (max < min)
                return;

            ripple(editorBeatmap, hitObject, leftIndex, last, Math.Clamp(newTime, min, max), wall);
        }

        /// <summary>
        /// Ends word <paramref name="unitIndex"/> at <paramref name="newEnd"/> and moves the words after it, up to and
        /// including <paramref name="last"/>, by as much as that end moved. A run that arrives at <paramref name="wall"/>
        /// ends on it exactly, so it touches what is there.
        /// </summary>
        private static void ripple(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int last, double newEnd, double wall = double.PositiveInfinity)
        {
            var line = hitObject.Line;
            double previousLastEnd = lastUnitEnd(line);
            double oldEnd = line.Units[unitIndex].EndTime;
            var units = line.Units.ToArray();

            units[unitIndex] = retime(units[unitIndex], units[unitIndex].StartTime, newEnd, TimingSource.Explicit, 1);

            // Measured from the moved end rather than by adding a delta, so words that touched still touch exactly.
            for (int i = unitIndex + 1; i <= last; i++)
            {
                double start = newEnd + (units[i].StartTime - oldEnd);
                double end = newEnd + (units[i].EndTime - oldEnd);
                units[i] = retime(units[i], start, Math.Abs(end - wall) < 1e-6 ? wall : end, TimingSource.Explicit, 1, translate: true);
            }

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, new LyricLine
            {
                RawText = line.RawText,
                StartTime = line.StartTime,
                EndTime = line.EndTime,
                SingEndTime = line.SingEndTime,
                Units = units,
                SealGraceMs = line.SealGraceMs,
                Estimated = false,
                Original = line.Original,
                UnromanisedWords = line.UnromanisedWords,
                BackingVocals = line.BackingVocals,
            });
            promoteToWordGranularity(editorBeatmap);
            syncSingEndToLastUnit(editorBeatmap, hitObject, previousLastEnd);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// Joins adjacent words, including their originals, in one undo step. The former word
        /// boundary becomes a subdivision, or a pause when the words have a gap in their timing.
        /// Existing subdivisions and pauses keep their times and their character cuts. Refused when
        /// the merged word would carry both holds and pauses (a word has one or the other).
        /// </summary>
        public static bool MergeWords(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int leftIndex)
        {
            if (!editorBeatmap.HitObjects.Contains(hitObject) || !tryMergeWords(hitObject.Line, leftIndex, editorBeatmap.Metadata.Language, out var merged))
                return false;

            commitWordMerge(editorBeatmap, hitObject, merged);
            return true;
        }

        /// <summary>
        /// Merges each contiguous run of selected words as one undo step, leaving unselected words
        /// untouched. Returns the selected indices after the merge, or none if no run can be merged.
        /// All joins are prepared before changing the map, so a refused join leaves it unchanged.
        /// </summary>
        public static int[] MergeSelectedWords(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IEnumerable<int> selectedIndices)
        {
            int[] targets = selectedIndices.Distinct().OrderBy(i => i).ToArray();

            if (!editorBeatmap.HitObjects.Contains(hitObject) || targets.Length < 2
                || targets[0] < 0 || targets[^1] >= hitObject.Line.Units.Count)
                return Array.Empty<int>();

            var merged = hitObject.Line;
            int removed = 0;

            for (int i = targets.Length - 2; i >= 0; i--)
            {
                if (targets[i] + 1 != targets[i + 1])
                    continue;

                if (!tryMergeWords(merged, targets[i], editorBeatmap.Metadata.Language, out merged))
                    return Array.Empty<int>();

                removed++;
            }

            if (removed == 0)
                return Array.Empty<int>();

            var selection = new List<int>();
            removed = 0;

            for (int i = 0; i < targets.Length; i++)
            {
                if (i > 0 && targets[i - 1] + 1 == targets[i])
                    removed++;
                else
                    selection.Add(targets[i] - removed);
            }

            commitWordMerge(editorBeatmap, hitObject, merged);
            return selection.ToArray();
        }

        /// <summary>
        /// Turns each of the <paramref name="selected"/> words into FREESTYLE characters
        /// (<see cref="Typeability.FREESTYLE_MARKER"/>), as many as the word is typed with, or one for each
        /// of its syllables with <paramref name="perSyllable"/>, in one undo step. The words keep their spans,
        /// subdivisions, rests and holds, and a word's original is dropped with its spelling. Returns false when
        /// nothing changed.
        /// </summary>
        public static bool ConvertWordsToFreestyle(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IEnumerable<int> selected, bool perSyllable = false)
        {
            var line = hitObject.Line;

            if (!editorBeatmap.HitObjects.Contains(hitObject) || WordCount(line) != line.Units.Count)
                return false;

            var targets = selected.ToHashSet();
            var entries = entriesOf(line);
            bool changed = false;
            int unitIndex = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Unit is not TimedUnit unit)
                    continue;

                if (targets.Contains(unitIndex++) && asFreestyle(unit, perSyllable) is var freestyle && freestyle.Text != unit.Text)
                {
                    entries[i] = (freestyle, null);
                    changed = true;
                }
            }

            if (!changed)
                return false;

            commitEntries(editorBeatmap, hitObject, entries, line.Original);
            return true;
        }

        /// <summary>
        /// <paramref name="unit"/> spelled in freestyle characters. Punctuation is dropped, since it is not
        /// typed, except the hyphen, which is typed as a space, and a mark that is a whole segment by itself.
        /// Every cut is an index into the spelling, so each moves with its letter, and a derived subdivision
        /// is stored as an authored one: the syllabifier cannot read the new spelling. A word with nothing
        /// to type comes back as it is.
        ///
        /// <para>With <paramref name="perSyllable"/> each stretch between two cuts (a subdivision or a rest) is ONE
        /// character, due when the stretch starts. A hold in it is then held from that start to its own end.</para>
        /// </summary>
        private static TimedUnit asFreestyle(TimedUnit unit, bool perSyllable)
        {
            if (!unit.Text.Any(Typeability.IsCell))
                return unit;

            var splits = ShownSplits(unit);
            int[] cuts = splits.Concat(unit.Pauses.Select(p => Math.Clamp(p.SplitChar, 0, unit.Text.Length))).Distinct().OrderBy(c => c).ToArray();
            var text = new StringBuilder();
            int[] moved = new int[unit.Text.Length + 1];

            for (int i = 0; i < unit.Text.Length; i++)
            {
                moved[i] = text.Length;

                int from = cuts.Where(c => c <= i).DefaultIfEmpty(0).Last();
                int to = cuts.Where(c => c > i).DefaultIfEmpty(unit.Text.Length).First();

                if (perSyllable && unit.Text[from..to].Any(Typeability.IsCell))
                {
                    moved[i] = i == from ? text.Length : moved[from];

                    if (i == from)
                        text.Append(Typeability.FREESTYLE_MARKER);
                }
                else if (Typeability.IsCell(unit.Text[i]))
                    text.Append(Typeability.FREESTYLE_MARKER);
                else if (unit.Text[i] == Typeability.WORD_BREAK || !unit.Text[from..to].Any(Typeability.IsCell))
                    text.Append(unit.Text[i]);
            }

            moved[^1] = text.Length;

            var freestyle = new TimedUnit
            {
                Text = text.ToString(),
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = unit.Source,
                Confidence = unit.Confidence,
                SyllableBoundaries = unit.SyllableBoundaries,
                SyllableSplits = splits.Select(s => moved[s]).ToArray(),
                Pauses = unit.Pauses.Select(p => p with { SplitChar = moved[Math.Clamp(p.SplitChar, 0, unit.Text.Length)] }).ToArray(),
            };

            // The word is played as it is typed from now on, so that is where a mark goes too.
            var holds = HeldWord.UsableHolds(unit).Select(h => h with { Char = moved[h.Char], OriginalChar = h.OriginalChar == null ? null : moved[h.Char] });

            if (perSyllable)
                holds = holds.GroupBy(h => h.Char).Select(g => new WordHold(g.Key, HeldWord.LetterDueAt(freestyle, g.Key), g.Max(h => h.EndTime)) { OriginalChar = g.Any(h => h.OriginalChar != null) ? g.Key : null });

            return freestyle.WithObjects(unit.Objects with { Holds = holds.ToArray() });
        }

        private static bool tryMergeWords(LyricLine line, int leftIndex, typebeat.Game.Beatmaps.BeatmapLanguage language, out LyricLine mergedLine)
        {
            mergedLine = line;
            string[] tokens = line.RawText.Split(' ');

            if (leftIndex < 0 || leftIndex + 1 >= line.Units.Count
                || tokens.Length != line.Units.Count || line.Units.Where((u, i) => u.Text != tokens[i]).Any()
                || line.UnromanisedWords.Any(w => w.Position == leftIndex + 1))
                return false;

            var left = line.Units[leftIndex];
            var right = line.Units[leftIndex + 1];
            var leftSplits = ShownSplits(left);
            var rightSplits = ShownSplits(right);

            if (left.EndTime > right.StartTime || left.StartTime >= left.EndTime || right.StartTime >= right.EndTime
                || leftSplits.Count != left.SyllableBoundaries.Count || rightSplits.Count != right.SyllableBoundaries.Count)
                return false;

            if (line.Original != null && line.Units.Any(u => u.Original == null))
            {
                var originals = Import.OriginalLyricGenerator.MatchWords(line, line.Original, language);
                var linked = line.Units.Select((u, i) => u.Original == null && originals[i] != null ? LrcParser.WithOriginal(u, originals[i]) : u).ToArray();
                line = rebuild(line, units: linked);
                left = linked[leftIndex];
                right = linked[leftIndex + 1];
            }
            bool gap = left.EndTime < right.StartTime;
            int cut = left.Text.Length;
            var merged = new TimedUnit
            {
                Objects = new WordObjects
                {
                    Holds = left.Objects.Holds.Concat(right.Objects.Holds.Select(h => h with { Char = h.Char + cut, OriginalChar = h.OriginalChar + (left.Original ?? left.Text).Length })).ToArray(),
                },
                Text = left.Text + right.Text,
                Original = left.Original == null && right.Original == null ? null : (left.Original ?? left.Text) + (right.Original ?? right.Text),
                OriginalSplits = left.OriginalSplits.Concat(right.OriginalSplits.Select(link => new OriginalLyricSplit(
                    link.TextIndex + cut, link.OriginalIndex + (left.Original ?? left.Text).Length)))
                    .Concat(left.Original != null && right.Original != null
                        ? new[] { new OriginalLyricSplit(cut, left.Original.Length) } : Array.Empty<OriginalLyricSplit>())
                    .OrderBy(link => link.TextIndex).ToArray(),
                StartTime = left.StartTime,
                EndTime = right.EndTime,
                Source = TimingSource.Explicit,
                Confidence = Math.Min(left.Confidence, right.Confidence),
                SyllableBoundaries = left.SyllableBoundaries.Concat(gap ? Array.Empty<double>() : new[] { right.StartTime })
                                         .Concat(right.SyllableBoundaries).ToArray(),
                SyllableSplits = leftSplits.Concat(gap ? Array.Empty<int>() : new[] { cut })
                                   .Concat(rightSplits.Select(s => s + cut)).ToArray(),
                Pauses = left.Pauses.Concat(gap ? new[] { new WordPause(left.EndTime, right.StartTime, cut) } : Array.Empty<WordPause>())
                             .Concat(right.Pauses.Select(p => p with { SplitChar = p.SplitChar + cut })).ToArray(),
            };

            // A held word may carry rests, but a hold never crosses one: when the join carries rests, every hold
            // either word played has to survive it (the gap between them becomes a rest of its own).
            if (merged.Objects.Holds.Count > 0 && merged.Pauses.Count > 0
                && HeldWord.UsableHolds(merged).Count < HeldWord.UsableHolds(left).Count + HeldWord.UsableHolds(right).Count)
                return false;

            var units = line.Units.ToList();
            units[leftIndex] = merged;
            units.RemoveAt(leftIndex + 1);
            var pending = line.UnromanisedWords.Select(w => w.Position > leftIndex + 1 ? w with { Position = w.Position - 1 } : w).ToArray();

            // A caption spelled from the linked words follows their join. A separately authored
            // caption can have different spacing/wording and has no reliable word-index mapping.
            string? original = line.Original == JoinedOriginal(line.Units, line.UnromanisedWords)
                ? JoinedOriginal(units, pending)
                : line.Original;

            mergedLine = rebuild(line, rawText: string.Join(' ', units.Select(u => u.Text)), units: units,
                originals: (original, pending));
            return true;
        }

        private static void commitWordMerge(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, LyricLine merged)
        {
            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, merged);
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            editorBeatmap.EndChange();
        }
    }
}
