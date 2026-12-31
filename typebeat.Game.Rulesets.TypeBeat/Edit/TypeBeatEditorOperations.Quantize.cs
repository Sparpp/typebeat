// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.
using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// Snaps the start, the end and every subdivision of the <paramref name="selected"/> words, as one undo step. A
        /// subdivision is never lost: see <see cref="quantizeSubdivisions"/>.
        /// </summary>
        public static bool QuantizeWords(EditorBeatmap beatmap, TypeBeatHitObject hitObject, IEnumerable<int> selected, Func<double, double> snap)
        {
            if (!beatmap.HitObjects.Contains(hitObject))
                return false;
            var line = hitObject.Line;
            var units = line.Units.ToArray();
            bool changed = false;
            foreach (int i in selected.Distinct().OrderBy(i => i))
            {
                if (i < 0 || i >= units.Length)
                    continue;
                var unit = units[i];
                double start = snap(unit.StartTime), end = snap(unit.EndTime);
                // A quantize cannot erase a word or move it across unselected neighbours.
                if (end - start < MIN_WORD_SPAN_MS || start < 0 || end > unitCeiling(beatmap, hitObject, units.Length - 1))
                    continue;
                var quantized = quantizeSubdivisions(unit, HoldPlacement.KeepHolds(unit, retime(unit, start, end, TimingSource.Explicit)), snap);
                if (start == unit.StartTime && end == unit.EndTime && quantized.SyllableBoundaries.SequenceEqual(unit.SyllableBoundaries))
                    continue;
                units[i] = quantized;
                changed = true;
            }
            if (!changed || units.Zip(units.Skip(1), (a, b) => a.EndTime > b.StartTime).Any(overlap => overlap))
                return false;
            var ordered = OrderedLines(beatmap);
            int lineIndex = ordered.IndexOf(hitObject);
            if (lineIndex > 0 && units[0].StartTime < ordered[lineIndex - 1].Line.SingEndTime)
                return false;
            beatmap.BeginChange();
            if (units[0].StartTime < line.StartTime)
                SetLineStart(beatmap, hitObject, units[0].StartTime);
            setLine(beatmap, hitObject, rebuild(hitObject.Line, units: units));
            syncSingEndToLastUnit(beatmap, hitObject, lastUnitEnd(line));
            syncGranularity(beatmap, keepAuthoredWords: true);
            beatmap.EndChange();
            return true;
        }

        /// <summary>
        /// <paramref name="retimed"/>, which is <paramref name="unit"/> over its snapped span, with the subdivisions snapped too.
        ///
        /// <para>Each grid line takes one subdivision, the nearest. One that has no line of its own (another was nearer, or
        /// it is the word's start or end), or whose line is across a rest or a hold, keeps its place between its
        /// neighbours instead. When even that does not fit, the word is left as <paramref name="retimed"/>.</para>
        /// </summary>
        private static TimedUnit quantizeSubdivisions(TimedUnit unit, TimedUnit retimed, Func<double, double> snap)
        {
            const double tolerance = 1e-3;

            var old = unit.SyllableBoundaries;

            if (old.Count == 0)
                return retimed;

            double[] lines = old.Select(snap).ToArray();
            double?[] snapped = new double?[old.Count];

            foreach (int i in Enumerable.Range(0, old.Count).OrderBy(i => Math.Abs(lines[i] - old[i])))
            {
                double line = lines[i];
                var holdBounds = HoldPlacement.DividerBounds(unit, i);

                if (line - retimed.StartTime < MIN_SYLLABLE_MS - tolerance || retimed.EndTime - line < MIN_SYLLABLE_MS - tolerance
                    || line < holdBounds.Lower || line > holdBounds.Upper || crossesRest(old[i], line))
                    continue;

                if (Enumerable.Range(0, old.Count).All(j => snapped[j] is not double other || (j < i ? line - other : other - line) >= MIN_SYLLABLE_MS - tolerance))
                    snapped[i] = line;
            }

            double[] times = new double[old.Count];

            for (int i = 0; i < old.Count; i++)
            {
                if (snapped[i] is double line)
                {
                    times[i] = line;
                    continue;
                }

                int before = i - 1, after = i + 1;

                while (before >= 0 && snapped[before] == null)
                    before--;

                while (after < old.Count && snapped[after] == null)
                    after++;

                var (fromOld, fromNew) = before >= 0 ? (old[before], snapped[before]!.Value) : (unit.StartTime, retimed.StartTime);
                var (toOld, toNew) = after < old.Count ? (old[after], snapped[after]!.Value) : (unit.EndTime, retimed.EndTime);

                // Exactly where it was when its neighbours did not move.
                times[i] = fromOld == fromNew && toOld == toNew ? old[i] : fromNew + (old[i] - fromOld) * (toNew - fromNew) / (toOld - fromOld);
            }

            for (int i = 0; i <= old.Count; i++)
            {
                double gap = (i < old.Count ? times[i] : retimed.EndTime) - (i > 0 ? times[i - 1] : retimed.StartTime);
                double oldGap = (i < old.Count ? old[i] : unit.EndTime) - (i > 0 ? old[i - 1] : unit.StartTime);

                // A syllable may get short, but not shorter than one can be made, unless it already was.
                if (gap < Math.Min(MIN_SYLLABLE_MS, oldGap) / 2 || (i < old.Count && crossesRest(old[i], times[i])))
                    return retimed;
            }

            var quantized = new TimedUnit
            {
                Text = retimed.Text,
                Original = retimed.Original,
                OriginalSplits = retimed.OriginalSplits,
                StartTime = retimed.StartTime,
                EndTime = retimed.EndTime,
                Source = retimed.Source,
                Confidence = retimed.Confidence,
                SyllableBoundaries = times,
                SyllableSplits = unit.SyllableSplits,
                Pauses = retimed.Pauses,
            };

            if (unit.Objects.IsEmpty)
                return quantized;

            quantized = HoldPlacement.KeepHolds(unit, quantized.WithObjects(unit.Objects with { Holds = HoldPlacement.Resized(unit, quantized) }));
            return HeldWord.UsableHolds(quantized).Count >= HeldWord.UsableHolds(retimed).Count ? quantized : retimed;

            bool crossesRest(double from, double to) => retimed.Pauses.Any(p => from <= p.StartTime ? to > p.StartTime : to < p.EndTime);
        }

        /// <summary>
        /// Quantizes the words and backing vocals as one undo step. A whole-map edit also snaps the
        /// shared line boundaries, unless <paramref name="lineStarts"/> says otherwise. A partial
        /// selection must not resize an unselected neighbour.
        /// </summary>
        public static bool QuantizeLines(EditorBeatmap beatmap, IReadOnlyList<TypeBeatHitObject> lines, Func<double, double> snap, bool? lineStarts = null)
        {
            bool changed = false;
            bool wholeMap = lineStarts ?? lines.SequenceEqual(OrderedLines(beatmap));

            beatmap.BeginChange();

            // Back again too: a line whose only word reaches the next bar waits for that bar to move.
            foreach (int i in wholeMap ? Enumerable.Range(0, lines.Count).Concat(Enumerable.Range(0, lines.Count).Reverse()) : Enumerable.Range(0, lines.Count))
            {
                var current = lines[i];
                double target = wholeMap ? snap(current.Line.StartTime) : current.Line.StartTime;
                changed |= quantizeContents(current);

                if (!wholeMap || target == current.Line.StartTime)
                    continue;

                // Move the bar after the words so a shorter window cannot cut off a subdivision,
                // a short word that could not snap, or a backing vocal.
                var previous = i > 0 ? lines[i - 1] : null;
                double earliest = previous == null ? 0 : previous.Line.StartTime + minimumLineWindow(previous);

                if (target < earliest || target > current.Line.EndTime - minimumLineWindow(current)
                    || current.Line.Units.Any(u => u.StartTime < target) || current.Line.BackingVocals.Any(w => w.StartTime < target))
                    continue;

                if (previous != null && (previous.Line.Units.Any(u => u.EndTime > target) || previous.Line.BackingVocals.Any(w => w.EndTime > target)))
                    continue;

                bool extendsPrevious = target > current.Line.StartTime;
                SetLineStart(beatmap, current, target);
                changed = true;

                // The old end may have prevented the previous word from reaching this grid line.
                if (extendsPrevious && previous != null)
                    quantizeContents(previous);
            }

            beatmap.EndChange();
            return changed;

            bool quantizeContents(TypeBeatHitObject line)
            {
                bool wordsChanged = QuantizeWords(beatmap, line, Enumerable.Range(0, line.Line.Units.Count), snap);
                var backing = line.Line.BackingVocals;
                QuantizeBackingVocals(beatmap, line, Enumerable.Range(0, backing.Count).ToArray(), snap);
                return wordsChanged || !backing.SequenceEqual(line.Line.BackingVocals);
            }
        }
    }
}
