// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// HOLDS IN THE ORIGINAL. A '=' straight after a character of the original marks the one that is held under Polyglot
    /// (<see cref="WordHold.OriginalChar"/>). The hold itself, its times and ticks, is the typed text's: a mark only says
    /// which character it lands on, so a word without a hold takes none.
    /// </summary>
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>What a mark no hold can take costs, against a character of distance.</summary>
        private const double unpaired_cost = 10000;

        /// <summary><paramref name="unit"/>'s original as the word editor shows it, with its cuts and held characters.</summary>
        public static string OriginalWordText(TimedUnit unit, string? language)
        {
            var projected = OriginalLyricSubdivisions.Project(unit, language);
            return markedOriginal(projected.Text, PausedWord.Cuts(projected, projected.StartTime, projected.EndTime, Typeability.IsPolyglotTypeCell).ToHashSet(),
                markedCharacters(unit).ToHashSet());
        }

        /// <summary>Per word of the original as the editor shows it, whether each character is held.</summary>
        internal static bool[][] OriginalHeldChars(LyricLine line)
        {
            string caption = OriginalCaption(line) ?? line.RawText;
            var held = new HashSet<int>(alignedWords(line, caption)?.SelectMany(w => markedCharacters(line.Units[w.Unit]).Select(c => w.Start + c)) ?? Array.Empty<int>());
            int at = 0;

            return caption.Split(' ').Select(word =>
            {
                int start = at;
                at += word.Length + 1;
                return Enumerable.Range(start, word.Length).Select(held.Contains).ToArray();
            }).ToArray();
        }

        /// <summary>
        /// Where word <paramref name="unitIndex"/> is in the text the line list shows for <paramref name="line"/> while it is not being edited
        /// (see <see cref="LineListPanel.RestTextOf"/>), the original's with <paramref name="original"/>. Null when the text is not the line's words.
        /// </summary>
        internal static (int Start, int Length)? ShownWord(LyricLine line, int unitIndex, bool original)
        {
            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return null;

            if (original && OriginalCaption(line) is string caption)
            {
                foreach (var (index, start) in alignedWords(line, caption) ?? new List<(int, int)>())
                {
                    if (index == unitIndex)
                        return (shownLength(caption[..start]), shownLength(line.Units[index].Original ?? line.Units[index].Text));
                }

                return null;
            }

            string[] words = line.RawText.Split(' ');

            return words.Length == line.Units.Count ? (words.Take(unitIndex).Sum(w => shownLength(w) + 1), shownLength(words[unitIndex])) : null;
        }

        // An escaped mark is shown with its backslash.
        private static int shownLength(string text) => LyricEscapes.Escape(text).Length;

        /// <summary>Whether some hold of the map points at one character of its word's original and is not marked there yet.</summary>
        public static bool CanFillOriginalHolds(EditorBeatmap editorBeatmap)
        {
            string? language = null;

            foreach (var hitObject in editorBeatmap.HitObjects.OfType<TypeBeatHitObject>())
            {
                if (!hitObject.Line.Units.Any(u => u.Objects.Holds.Any(h => h.OriginalChar == null)))
                    continue;

                language ??= TypeBeatModPolyglot.LanguageFor(editorBeatmap) ?? string.Empty;

                if (!ReferenceEquals(filledOriginalHolds(hitObject.Line, language), hitObject.Line))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Marks every hold that points at one character of its word's original, and leaves the others for the mapper.
        /// Returns false when there was none. Single undo step.
        /// </summary>
        public static bool FillOriginalHolds(EditorBeatmap editorBeatmap)
        {
            string language = TypeBeatModPolyglot.LanguageFor(editorBeatmap) ?? string.Empty;
            var changes = OrderedLines(editorBeatmap).Select(h => (Object: h, Line: filledOriginalHolds(h.Line, language)))
                                                     .Where(c => !ReferenceEquals(c.Object.Line, c.Line)).ToArray();

            if (changes.Length == 0)
                return false;

            editorBeatmap.BeginChange();

            foreach (var change in changes)
                setLine(editorBeatmap, change.Object, change.Line);

            editorBeatmap.EndChange();
            return true;
        }

        // Asked again on every edit of the map, and a line never changes.
        private static readonly ConditionalWeakTable<LyricLine, Tuple<string, LyricLine>> filled_lines = new ConditionalWeakTable<LyricLine, Tuple<string, LyricLine>>();

        private static LyricLine filledOriginalHolds(LyricLine line, string language)
        {
            if (filled_lines.TryGetValue(line, out var known) && known.Item1 == language)
                return known.Item2;

            var units = line.Units.Select(u => OriginalHolds.Suggested(u, language)).ToArray();
            var filled = line;

            if (units.Where((u, i) => !ReferenceEquals(u, line.Units[i])).Any())
            {
                var kept = withPlayableMarks(line, units, language, out _);

                if (kept.Where((u, i) => !u.Objects.Equals(line.Units[i].Objects)).Any())
                    filled = rebuild(line, units: kept);
            }

            filled_lines.AddOrUpdate(line, Tuple.Create(language, filled));
            return filled;
        }

        /// <summary>
        /// <paramref name="units"/>, the words of <paramref name="line"/> with other marks, without the marks Polyglot could not
        /// play: on a character that takes no key, or with no room for the hold.
        /// </summary>
        private static IReadOnlyList<TimedUnit> withPlayableMarks(LyricLine line, IReadOnlyList<TimedUnit> units, string? language, out bool refused)
        {
            refused = false;

            if (OriginalHolds.UnplayableMarks(rebuild(line, units: units), language) == 0)
                return units;

            // Those the line had already are tried first, so a new mark never pushes one out.
            var marks = units.SelectMany((u, i) => u.Objects.Holds.Where(h => h.OriginalChar != null).Select(h => (Unit: i, h.Char)))
                             .OrderBy(m => line.Units[m.Unit].Objects.Holds.Any(h => h.Char == m.Char && h.OriginalChar == markOf(units[m.Unit], m.Char)) ? 0 : 1).ToArray();
            var kept = units.Select(u => u.WithObjects(u.Objects.WithoutOriginalMarks())).ToArray();

            foreach (var (unit, character) in marks)
            {
                var before = kept[unit];
                kept[unit] = withMark(before, character, markOf(units[unit], character));

                if (OriginalHolds.UnplayableMarks(rebuild(line, units: kept), language) == 0)
                    continue;

                kept[unit] = before;
                refused = true;
            }

            return kept;

            static int? markOf(TimedUnit unit, int character) => unit.Objects.Holds.First(h => h.Char == character).OriginalChar;
        }

        private static TimedUnit withMark(TimedUnit unit, int character, int? mark)
            => unit.WithObjects(unit.Objects with { Holds = unit.Objects.Holds.Select(h => h.Char == character ? h with { OriginalChar = mark } : h).ToArray() });

        /// <summary>
        /// Takes the '=' marks out of an original as it was typed (escapes read already). Each is returned as how many
        /// characters, spaces and pipes not counted, there are up to and with the held one.
        /// </summary>
        private static (string Text, IReadOnlyList<int> Held) readOriginalHolds(string text, out bool refused)
        {
            refused = false;
            bool[] marks = HoldTickMarkers.MarkMask(text);
            var result = new StringBuilder(text.Length);
            var held = new List<int>();
            int count = 0;

            for (int i = 0; i < text.Length; i++)
            {
                if (!marks[i])
                {
                    result.Append(text[i]);

                    if (text[i] != Typeability.SPLIT_MARKER && !char.IsWhiteSpace(text[i]))
                        count++;

                    continue;
                }

                // The ticks are the typed text's, and a second '=' only closes the first.
                if (text[i] != HoldTickMarkers.HOLD_MARKER || (i > 0 && marks[i - 1]))
                    continue;

                if (i == 0 || text[i - 1] == Typeability.SPLIT_MARKER || char.IsWhiteSpace(text[i - 1]))
                    refused = true;
                else
                    held.Add(count);
            }

            return (result.ToString(), held);
        }

        /// <summary>Where the characters <see cref="readOriginalHolds"/> counted are in <paramref name="text"/>.</summary>
        private static int[] heldPlaces(string text, IReadOnlyList<int> held)
        {
            if (held.Count == 0)
                return Array.Empty<int>();

            int[] characters = Enumerable.Range(0, text.Length).Where(i => !char.IsWhiteSpace(text[i])).ToArray();
            return held.Where(c => c <= characters.Length).Select(c => characters[c - 1]).ToArray();
        }

        /// <summary>
        /// An original with an equals sign of its own, stored plain before it could mark a hold, is shown with it escaped. Read
        /// back it is the same text, not another one.
        /// </summary>
        private static string sameEquals(string text, string? stored)
        {
            if (stored == null || !stored.Contains(HoldTickMarkers.HOLD_MARKER))
                return text;

            char escaped = Typeability.ToStandIn(HoldTickMarkers.HOLD_MARKER);
            return text.Replace(escaped, HoldTickMarkers.HOLD_MARKER) == stored.Replace(escaped, HoldTickMarkers.HOLD_MARKER) ? stored : text;
        }

        /// <summary><paramref name="unit"/> with its holds marked at the characters <paramref name="places"/> of its original, and at no other.</summary>
        private static TimedUnit withOriginalHolds(TimedUnit unit, IReadOnlyList<int> places, string? language, ref bool refused)
        {
            string text = unit.Original ?? unit.Text;
            // A mark after an accent is on the letter under it.
            int[] wanted = places.Select(p => OriginalHolds.BaseOf(text, p)).Distinct().OrderBy(p => p).ToArray();
            var holds = HeldWord.UsableHolds(unit).OrderBy(h => h.Char).ToArray();

            if (wanted.Length == 0 && holds.All(h => h.OriginalChar == null))
                return unit;

            int[] pairs;

            if (unit.Original == null)
                // The same letters, so the hold is on the very one.
                pairs = wanted.Select(p => Array.FindIndex(holds, h => h.Char == p)).ToArray();
            else
            {
                double[] expected = OriginalHolds.PlacesOf(unit, holds, language);
                pairs = pairInOrder(holds.Select((h, i) => h.OriginalChar is int mark && wanted.Contains(mark) ? mark : expected[i]).ToArray(), wanted);
            }

            refused |= pairs.Any(p => p < 0);
            unit = unit.WithObjects(unit.Objects.WithoutOriginalMarks());

            for (int i = 0; i < wanted.Length; i++)
            {
                if (pairs[i] >= 0)
                    unit = withMark(unit, holds[pairs[i]].Char, wanted[i]);
            }

            return unit;
        }

        /// <summary>For each of <paramref name="wanted"/> the one of <paramref name="places"/> it goes with, or -1: as many pairs as fit, in order, as close as they get.</summary>
        private static int[] pairInOrder(IReadOnlyList<double> places, IReadOnlyList<int> wanted)
        {
            var cost = new double[places.Count + 1, wanted.Count + 1];

            for (int j = 1; j <= wanted.Count; j++)
                cost[0, j] = j * unpaired_cost;

            for (int i = 1; i <= places.Count; i++)
            {
                for (int j = 1; j <= wanted.Count; j++)
                    cost[i, j] = Math.Min(paired(i, j), Math.Min(cost[i - 1, j], cost[i, j - 1] + unpaired_cost));
            }

            int[] result = Enumerable.Repeat(-1, wanted.Count).ToArray();

            for (int i = places.Count, j = wanted.Count; i > 0 && j > 0;)
            {
                if (cost[i, j] == paired(i, j))
                    result[--j] = --i;
                else if (cost[i, j] == cost[i - 1, j])
                    i--;
                else
                    j--;
            }

            return result;

            double paired(int i, int j) => cost[i - 1, j - 1] + Math.Abs(places[i - 1] - wanted[j - 1]);
        }

        /// <summary>
        /// The marks of words retyped in the typed text: their originals are the same, so when a word is held as often as
        /// before, each mark stays with the hold in its place.
        /// </summary>
        private static LyricLine keepOriginalHolds(LyricLine before, LyricLine after)
        {
            if (before.Units.Count != after.Units.Count || before.Units.All(u => u.Objects.Holds.All(h => h.OriginalChar == null)))
                return after;

            var units = after.Units.Select((unit, i) =>
            {
                var old = HeldWord.UsableHolds(before.Units[i]).OrderBy(h => h.Char).ToArray();
                var holds = HeldWord.UsableHolds(unit).OrderBy(h => h.Char).ToArray();

                if (unit.Text == before.Units[i].Text || unit.Original != before.Units[i].Original || old.Length != holds.Length)
                    return unit;

                for (int h = 0; h < holds.Length; h++)
                {
                    if (holds[h].OriginalChar == null && old[h].OriginalChar is int mark)
                        unit = withMark(unit, holds[h].Char, unit.Original == null ? holds[h].Char : mark);
                }

                return unit;
            }).ToArray();

            return units.Where((u, i) => !ReferenceEquals(u, after.Units[i])).Any() ? rebuild(after, units: units) : after;
        }

        /// <summary>The characters of <paramref name="unit"/>'s original marked as held.</summary>
        private static IEnumerable<int> markedCharacters(TimedUnit unit)
            => unit.Objects.IsEmpty ? Array.Empty<int>()
                : HeldWord.UsableHolds(unit).Where(h => h.OriginalChar is int c && c >= 0 && c < (unit.Original ?? unit.Text).Length).Select(h => h.OriginalChar!.Value);

        /// <summary>Where each typed word starts in <paramref name="caption"/>, or null when it is not these words in this order.</summary>
        private static List<(int Unit, int Start)>? alignedWords(LyricLine line, string caption)
        {
            var words = new List<(int, int)>();
            int cursor = 0;

            foreach (var slot in WordSlots(line))
            {
                string text = slot.Original ?? slot.Text;
                int start = caption.IndexOf(text, cursor, StringComparison.Ordinal);

                if (start < 0 || caption[cursor..start].Any(c => !char.IsWhiteSpace(c)))
                    return null;

                if (slot.UnitIndex is int index)
                    words.Add((index, start));

                cursor = start + text.Length;
            }

            return words;
        }

        /// <summary><paramref name="text"/> with a '|' at each of the <paramref name="cuts"/> and a '=' after each of the <paramref name="held"/> characters, escaped.</summary>
        private static string markedOriginal(string text, IReadOnlySet<int> cuts, IReadOnlySet<int> held)
        {
            var result = new StringBuilder(text.Length + cuts.Count + held.Count);
            bool open = false;

            for (int i = 0; i <= text.Length; i++)
            {
                // After the accents of the character as well.
                if (open && (i == text.Length || !OriginalHolds.IsAccent(text[i])))
                {
                    result.Append(HoldTickMarkers.HOLD_MARKER);
                    open = false;

                    // A star of the lyric would read as a tick.
                    if (i < text.Length && text[i] == HoldTickMarkers.TICK_MARKER && !cuts.Contains(i))
                        result.Append(HoldTickMarkers.HOLD_MARKER);
                }

                if (cuts.Contains(i))
                    result.Append(Typeability.SPLIT_MARKER);

                if (i == text.Length)
                    break;

                result.Append(text[i] == HoldTickMarkers.HOLD_MARKER ? Typeability.ToStandIn(text[i]) : text[i]);
                open |= held.Contains(i);
            }

            return LyricEscapes.Escape(result.ToString());
        }
    }
}
