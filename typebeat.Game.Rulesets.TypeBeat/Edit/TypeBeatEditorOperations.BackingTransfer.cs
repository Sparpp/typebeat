// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// MOVING WORDS BETWEEN THE TRACKS: typed words dragged up into the backing lane become backing
    /// vocals of their line, and backing words dragged down become typed words of it. Either way the
    /// words keep their EXACT times: the gesture says which track a word is on, never when it is sung,
    /// so nothing is shifted to make room and a drop that would need it is refused instead. Each move
    /// is one undo step, or part of the caller's drag transaction.
    ///
    /// <para>The two tracks hold different data, so a word carries over only what the track it lands
    /// on can hold. A typed word's syllable subdivision becomes the pieces of a subdivided backing word
    /// (backlog 452) and comes back as an authored split; its rests, holds, original, timing source and
    /// confidence have no place on the display-only track and are dropped. A backing word's anchor has
    /// no place on the typed track and is dropped on the way down.</para>
    ///
    /// <para>Both refuse a LINE-granularity map, as <see cref="PasteWordsAtTime"/> does: it persists no
    /// word timing, so the times the move promises to keep would be re-interpolated away on reload.
    /// A refusal changes nothing and opens no undo step.</para>
    /// </summary>
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// Moves the typed words at <paramref name="unitIndices"/> of <paramref name="hitObject"/>'s line
        /// onto its BACKING track, each at its own start and end. The words leave the typed text (and so
        /// <see cref="LyricLine.RawText"/>); the line's other words, its unromanised words and its
        /// backing words stay where they are. Each new backing piece is placed (its
        /// <see cref="BackingVocal.Anchor"/>) over where its letters sat in the typed line, read as a
        /// share of the line's text, when <paramref name="lineShare"/> (the share of the stage the line
        /// renders across in gameplay) is known; otherwise it takes the default place.
        ///
        /// <para>REFUSED (null, nothing changed): a Line-granularity map; no index, or one out of range;
        /// every typed word of the line, or all but a dash (a line needs something to type, so delete the line instead, as
        /// <see cref="RemoveWord"/> rules); a line whose tokens and words are out of step; a FREESTYLE
        /// word (its '&amp;' cells mean "type anything", which a word nobody types cannot show); and a
        /// move whose words would not keep their exact times on the backing track (a word outside the
        /// line's window, or the window of the LAST line shrinking past them as its sung end follows
        /// its new last word).</para>
        /// </summary>
        /// <returns>The indices, ascending, of every backing entry the moved words became (all of a
        /// subdivided word's pieces), or null when the move was refused.</returns>
        public static int[]? MoveWordsToBacking(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IEnumerable<int> unitIndices, double? lineShare = null)
        {
            var line = hitObject.Line;
            int[] moved = unitIndices.Distinct().OrderBy(i => i).ToArray();
            int n = line.Units.Count;

            if (!editorBeatmap.HitObjects.Contains(hitObject) || hitObject.Granularity == TimingGranularity.Line
                                                              || moved.Length == 0 || moved[0] < 0 || moved[^1] >= n || moved.Length >= n
                                                              || !tokensInStep(line) || LeavesNothingToType(line, moved))
                return null;

            if (moved.Any(i => line.Units[i].Text.Contains(Typeability.FREESTYLE_MARKER)))
                return null;

            var pieces = moved.SelectMany(i => backingPiecesOf(line, i, lineShare)).ToArray();

            if (pieces.Any(p => p.StartTime < line.StartTime || p.EndTime > line.EndTime))
                return null;

            var backing = BackingVocals.Fit(line.BackingVocals.Concat(pieces).ToArray(), line.StartTime, line.EndTime);
            var movedUnits = moved.Select(i => line.Units[i]).ToArray();
            var entries = entriesOf(line).Where(e => e.Unit == null || !movedUnits.Any(u => ReferenceEquals(u, e.Unit))).ToList();

            return commitTransfer(editorBeatmap, hitObject, backing, entries, () => findBacking(hitObject.Line.BackingVocals, pieces));
        }

        /// <summary>
        /// Moves the backing words at <paramref name="backingIndices"/> of <paramref name="hitObject"/>'s
        /// line (each whole, whichever of its pieces is named) onto its TYPED track, each at its own
        /// start and end, and into the typed text in time order. A subdivided word comes down as one
        /// word whose pieces are its syllable segments, the cuts an authored split. Its text is
        /// normalized as typed text is (<see cref="Typeability.Normalize"/>), with every mark in it plain.
        ///
        /// <para>REFUSED (null, nothing changed): a Line-granularity map; no word named; a line whose
        /// tokens and words are out of step; a word with nothing left to type once normalized, or one
        /// that normalizes to more than one token; a word shorter than <see cref="MIN_WORD_SPAN_MS"/>;
        /// and a word that would OVERLAP a typed word (or an unromanised one, or another of the moved
        /// words), since typed words never overlap and the times are not shifted to make room.</para>
        /// </summary>
        /// <returns>The indices, ascending, of the typed words the moved words became, or null when the
        /// move was refused.</returns>
        public static int[]? MoveBackingToMain(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IEnumerable<int> backingIndices)
        {
            var line = hitObject.Line;
            var words = line.BackingVocals;
            int[] moved = BackingVocals.ExpandRuns(words, backingIndices);

            if (!editorBeatmap.HitObjects.Contains(hitObject) || hitObject.Granularity == TimingGranularity.Line
                                                              || moved.Length == 0 || !tokensInStep(line))
                return null;

            var added = new List<TimedUnit>();

            foreach (int head in moved.Where(i => BackingVocals.RunStart(words, i) == i))
            {
                if (typedWordOf(words, head, BackingVocals.RunEnd(words, head)) is not TimedUnit unit)
                    return null;

                added.Add(unit);
            }

            // The typed track's words never overlap one another (touching is fine), and nothing is
            // moved to make room: one that would is refused.
            var taken = line.Units.Select(u => (u.StartTime, u.EndTime))
                            .Concat(line.UnromanisedWords.Select(w => (w.StartTime, w.EndTime))).ToList();

            foreach (var unit in added)
            {
                if (unit.EndTime - unit.StartTime < MIN_WORD_SPAN_MS || taken.Any(t => unit.StartTime < t.EndTime && t.StartTime < unit.EndTime))
                    return null;

                taken.Add((unit.StartTime, unit.EndTime));
            }

            // In time order among the line's words, typed and unromanised alike.
            var entries = entriesOf(line);

            foreach (var unit in added.OrderBy(u => u.StartTime))
            {
                int at = entries.FindIndex(e => (e.Unit?.StartTime ?? e.Pending!.Value.StartTime) >= unit.StartTime);
                entries.Insert(at < 0 ? entries.Count : at, (unit, null));
            }

            int[] indices = entries.Where(e => e.Unit != null).Select((e, i) => (e.Unit, i))
                                   .Where(e => added.Any(u => ReferenceEquals(u, e.Unit))).Select(e => e.i).ToArray();
            var gone = moved.ToHashSet();
            var backing = words.Where((_, i) => !gone.Contains(i)).ToArray();

            return commitTransfer(editorBeatmap, hitObject, backing, entries, () =>
            {
                var units = hitObject.Line.Units;
                var expected = added.OrderBy(u => u.StartTime).ToArray();

                return indices.Length == expected.Length
                       && indices.Select((at, k) => at < units.Count && units[at].Text == expected[k].Text
                                                    && units[at].StartTime == expected[k].StartTime && units[at].EndTime == expected[k].EndTime).All(ok => ok)
                    ? indices
                    : null;
            });
        }

        /// <summary>
        /// Writes a transfer as one undo step: the line's backing words, then its typed words through
        /// <see cref="commitEntries"/> (the path every word edit takes, which keeps the text, the
        /// originals, the granularity and the sung end in step). <paramref name="landed"/> then reads
        /// where the moved words went; null there means a follow-on rule (the last line's window
        /// following its sung end) did not keep them as they were, and the whole map goes back to how
        /// it stood, granularity included, so the step records nothing.
        /// </summary>
        private static int[]? commitTransfer(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IReadOnlyList<BackingVocal> backing,
                                             List<(TimedUnit? Unit, UnromanisedWord? Pending)> entries, Func<int[]?> landed)
        {
            var line = hitObject.Line;
            var before = DragBaseline.Capture(editorBeatmap);
            var granularities = editorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Select(h => (h, h.Granularity)).ToArray();

            editorBeatmap.BeginChange();

            setLine(editorBeatmap, hitObject, withBacking(line, backing));
            commitEntries(editorBeatmap, hitObject, entries, line.Original);

            int[]? result = landed();

            if (result == null)
            {
                before.Restore();

                foreach (var (h, granularity) in granularities)
                {
                    if (h.Granularity != granularity)
                    {
                        h.Granularity = granularity;
                        editorBeatmap.Update(h);
                    }
                }
            }

            editorBeatmap.EndChange();
            return result;
        }

        /// <summary>Whether the line's tokens and its words are in step, the invariant every word edit rests on (see <see cref="AddWord"/>).</summary>
        private static bool tokensInStep(LyricLine line)
        {
            if (WordCount(line) != line.Units.Count)
                return false;

            string[] tokens = line.RawText.Length == 0 ? Array.Empty<string>() : line.RawText.Split(' ');
            return tokens.Where((t, i) => t != line.Units[i].Text).Any() == false;
        }

        /// <summary>
        /// Typed word <paramref name="unitIndex"/> as backing entries: one per syllable segment when its
        /// subdivision can be named in characters (the effective split, authored or derived, has a cut
        /// per boundary), joined into one word; otherwise the whole word as one. Each is placed over
        /// the middle of its own letters in the typed line when <paramref name="lineShare"/> is known.
        /// </summary>
        private static IEnumerable<BackingVocal> backingPiecesOf(LyricLine line, int unitIndex, double? lineShare)
        {
            var unit = line.Units[unitIndex];
            var splits = ShownSplits(unit);
            var boundaries = unit.SyllableBoundaries;
            bool divided = boundaries.Count > 0 && splits.Count == boundaries.Count
                                                && SyllableSegments.IsAuthoredValid(unit.Text, boundaries.Count + 1, splits)
                                                && boundaries.Select((b, i) => b > (i == 0 ? unit.StartTime : boundaries[i - 1])).All(ok => ok)
                                                && boundaries[^1] < unit.EndTime;
            int count = divided ? boundaries.Count + 1 : 1;

            // Where the word starts in the typed line: the words before it and a space after each.
            int offset = line.Units.Take(unitIndex).Sum(u => u.Text.Length + 1);
            double share = lineShare is double s && double.IsFinite(s) ? Math.Clamp(s, 0, 1) : double.NaN;

            for (int p = 0; p < count; p++)
            {
                int from = p == 0 ? 0 : splits[p - 1];
                int to = p == count - 1 ? unit.Text.Length : splits[p];
                double start = p == 0 ? unit.StartTime : boundaries[p - 1];
                double end = p == count - 1 ? unit.EndTime : boundaries[p];

                // The line is centred on the stage across its share of it; the piece's letters sit
                // their share of the way along the line's text.
                double? anchor = double.IsNaN(share) || line.RawText.Length == 0
                    ? null
                    : BackingVocals.RoundAnchor(0.5 - share / 2 + (offset + (from + to) / 2.0) / line.RawText.Length * share);

                yield return new BackingVocal(Typeability.ToPlain(unit.Text[from..to]), start, end, anchor, p > 0);
            }
        }

        /// <summary>
        /// Backing entries <paramref name="head"/>..<paramref name="tail"/> (one word's pieces) as a typed
        /// word over their span, the pieces its syllable segments, or null when the word cannot be typed:
        /// a piece that normalizes to nothing or to more than one token, or no cell to type at all. The
        /// pieces' cuts become an authored split only while their times sit strictly inside the word in
        /// order; otherwise the word comes down undivided.
        /// </summary>
        private static TimedUnit? typedWordOf(IReadOnlyList<BackingVocal> words, int head, int tail)
        {
            string[] texts = new string[tail - head + 1];

            for (int k = 0; k < texts.Length; k++)
            {
                // Nothing in a backing word is a marker, so none becomes one in the typed text.
                texts[k] = Typeability.Normalize(string.Concat(words[head + k].Text.Select(c => c is '&' or '=' or '|' or '\\' ? Typeability.ToStandIn(c) : c)));

                if (texts[k].Length == 0 || texts[k].Contains(' '))
                    return null;
            }

            string text = string.Concat(texts);

            if (Typeability.ToDefaultStream(text).Length == 0)
                return null;

            double start = words[head].StartTime;
            double end = words[tail].EndTime;
            double[] boundaries = Enumerable.Range(head + 1, tail - head).Select(i => words[i].StartTime).ToArray();
            int[] splits = new int[boundaries.Length];

            for (int k = 0, at = 0; k < splits.Length; k++)
                splits[k] = at += texts[k].Length;

            bool divided = boundaries.Length > 0
                           && boundaries.Select((b, i) => b > (i == 0 ? start : boundaries[i - 1])).All(ok => ok) && boundaries[^1] < end
                           && SyllableSegments.IsAuthoredValid(text, boundaries.Length + 1, splits);

            return new TimedUnit
            {
                Text = text,
                StartTime = start,
                EndTime = end,
                Source = TimingSource.Explicit,
                Confidence = 1,
                SyllableBoundaries = divided ? boundaries : Array.Empty<double>(),
                SyllableSplits = divided ? splits : Array.Empty<int>(),
            };
        }

        /// <summary>Where each of <paramref name="pieces"/> sits in <paramref name="words"/>, ascending, or null when one of them is not there exactly as it was made.</summary>
        private static int[]? findBacking(IReadOnlyList<BackingVocal> words, IReadOnlyList<BackingVocal> pieces)
        {
            var at = new List<int>();

            foreach (var piece in pieces)
            {
                int found = -1;

                for (int i = 0; i < words.Count && found < 0; i++)
                {
                    if (words[i] == piece && !at.Contains(i))
                        found = i;
                }

                if (found < 0)
                    return null;

                at.Add(found);
            }

            return at.OrderBy(i => i).ToArray();
        }
    }
}
