// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// THE WORD EDITOR for the original text (backlog 330): the two-row, per-word surface where a
    /// word's ORIGINAL (above) and its ROMANISATION (below) are edited, the unromanised words
    /// included. The line box (<see cref="SetLineText"/>) proposes a romanisation for a whole line;
    /// these overwrite it word by word, and are the only way to give an unromanised word its text.
    /// </summary>
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// One WORD of a line as the word editor lists it: a unit (<see cref="UnitIndex"/>) or an
        /// unromanised word (<see cref="PendingIndex"/>), in sung order, with its typed text (empty
        /// for an unromanised word) and its original.
        /// </summary>
        public readonly record struct WordSlot(int? UnitIndex, int? PendingIndex, string Text, string? Original, double StartTime, double EndTime)
        {
            public bool Unromanised => PendingIndex != null;
        }

        /// <summary>
        /// The line's words in order, each unromanised word before the unit at its position (several
        /// at one position in the order the line lists them).
        /// </summary>
        public static IReadOnlyList<WordSlot> WordSlots(LyricLine line)
        {
            var slots = new List<WordSlot>(line.Units.Count + line.UnromanisedWords.Count);

            for (int u = 0; u <= line.Units.Count; u++)
            {
                for (int p = 0; p < line.UnromanisedWords.Count; p++)
                {
                    var pending = line.UnromanisedWords[p];

                    if (System.Math.Min(pending.Position, line.Units.Count) == u)
                        slots.Add(new WordSlot(null, p, string.Empty, pending.Original, pending.StartTime, pending.EndTime));
                }

                if (u < line.Units.Count)
                {
                    var unit = line.Units[u];
                    slots.Add(new WordSlot(u, null, unit.Text, unit.Original, unit.StartTime, unit.EndTime));
                }
            }

            return slots;
        }

        /// <summary>
        /// The caption the editor shows over a line's romanised text: its original, or when it has
        /// none of its own but its words do, the words' originals joined. Null for a line without any.
        /// </summary>
        public static string? OriginalCaption(LyricLine line)
        {
            if (line.Original != null)
                return line.Original;

            if (line.UnromanisedWords.Count == 0 && line.Units.All(u => u.Original == null))
                return null;

            return JoinedOriginal(line.Units, line.UnromanisedWords);
        }

        /// <summary>
        /// Sets the ROMANISED text of word <paramref name="slot"/> (the word editor's lower row). The
        /// text is normalized like any lyric (freestyle markers kept) and must be ONE word: spaces are
        /// taken out, because the slot is one sung word. For a unit, the word keeps its span, and its
        /// subdivision and rests as long as they still fit the new spelling; emptying a unit that has
        /// an original turns it back into an unromanised word. For an unromanised word, a text makes
        /// it an ordinary word at its place, hand timed over its own span. Returns false when nothing
        /// changed. Single undo step.
        /// </summary>
        public static bool SetWordText(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int slot, string text)
        {
            var line = hitObject.Line;
            var slots = WordSlots(line);

            if (slot < 0 || slot >= slots.Count)
                return false;

            var (normalized, wordPipes) = SplitMarkers.Strip(string.Concat(Typeability.Normalize(LyricEscapes.Parse(text), keepFreestyleMarkers: true, keepSplitMarkers: true).Split(' ')));
            bool empty = Typeability.ToDefaultStream(normalized).Length == 0;
            var target = slots[slot];
            var entries = entriesOf(line);

            if (target.UnitIndex is int unitIndex)
            {
                var unit = line.Units[unitIndex];

                if (empty)
                {
                    if (unit.Original == null)
                        return false;

                    entries[slot] = (null, new UnromanisedWord(0, unit.Original, unit.StartTime, unit.EndTime));
                }
                else
                {
                    var changed = applyPipes(new[] { unit }, new[] { normalized }, wordPipes, out _)[0];
                    if (sameOriginalWord(unit, changed) || (unit.Text == changed.Text && !HoldPlacement.PreservesHolds(unit, changed)))
                        return false;
                    entries[slot] = (changed, null);
                }
            }
            else
            {
                if (empty)
                    return false;

                var pending = line.UnromanisedWords[target.PendingIndex!.Value];
                if (placedPending(line, entries, slot, pending, normalized) is not TimedUnit placed)
                    return false;

                placed = applyPipes(new[] { placed }, new[] { normalized }, wordPipes, out _)[0];
                entries[slot] = (LrcParser.WithOriginal(placed, pending.Original), null);
            }

            commitEntries(editorBeatmap, hitObject, entries, line.Original);
            return true;
        }

        /// <summary>
        /// Sets the ORIGINAL of word <paramref name="slot"/> (the word editor's upper row). With
        /// <paramref name="proposeRomanisation"/>, an original the romaniser can spell also PROPOSES
        /// the word's typed text, which the lower row then shows for the mapper to keep or overwrite;
        /// an original it cannot spell leaves the typed text alone. Emptying the original of an
        /// unromanised word removes that word altogether, since nothing of it would be left. Returns
        /// false when nothing changed. Single undo step. A '=' after a character marks it as held (see <see cref="OriginalWordText"/>).
        /// </summary>
        public static bool SetWordOriginal(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int slot, string original, bool proposeRomanisation = true)
        {
            var line = hitObject.Line;
            var slots = WordSlots(line);

            if (slot < 0 || slot >= slots.Count)
                return false;

            var (unmarked, held) = readOriginalHolds(LyricEscapes.Parse(original), out _);
            var (collapsed, originalPipes) = originalMarkers(NormalizeOriginalInput(editorBeatmap, line, unmarked));
            var target = slots[slot];
            collapsed = sameEquals(collapsed, target.Original);
            var entries = entriesOf(line);

            LyricOriginals.RomanisedWord? proposal = null;

            if (proposeRomanisation && collapsed.Length > 0 && collapsed != target.Original)
            {
                string? language = LyricOriginals.RomanisationLanguage(editorBeatmap.BeatmapInfo.Metadata.Language, new[] { collapsed });
                bool keepJapaneseReading = JapaneseReading.IsJapanese(language) && OriginalLyricAlignment.Matches(collapsed, target.Text, language);
                if (!keepJapaneseReading)
                {
                    string run = collapsed.Replace(" ", string.Empty);
                    proposal = Import.ChineseImport.Read(Import.ChineseImport.ForLine(language, new[] { run }), run, null, language);
                }

                if (proposal != null && (proposal.Flagged || proposal.Text.Length == 0 || Typeability.ToDefaultStream(proposal.Text).Length == 0))
                    proposal = null;
            }

            if (target.UnitIndex is int unitIndex)
            {
                var unit = line.Units[unitIndex];
                string? newOriginal = collapsed.Length == 0 ? unit.Original == null ? null : string.Empty
                    : collapsed;
                var changed = proposal != null && proposal.Text != unit.Text ? respelled(unit, proposal.Text) : unit;
                changed = string.IsNullOrEmpty(newOriginal) ? LrcParser.WithOriginal(changed, newOriginal)
                    : applyOriginalPipes(changed, newOriginal, originalPipes, OriginalSubdivisionLanguage(editorBeatmap, line)
                        ?? LyricOriginals.DetectRomanisationLanguage(new[] { newOriginal }));

                bool reshaped = unit.Text == changed.Text && !HoldPlacement.PreservesHolds(unit, changed);
                bool refused = false;
                string? played = Mods.TypeBeatModPolyglot.LanguageFor(editorBeatmap);
                changed = withOriginalHolds(changed, heldPlaces(collapsed, held), played, ref refused);
                changed = withPlayableMarks(line, line.Units.Select((u, i) => i == unitIndex ? changed : u).ToArray(), played, out _)[unitIndex];

                if (reshaped || sameOriginalWord(unit, changed))
                    return false;

                entries[slot] = (changed, null);
            }
            else
            {
                var pending = line.UnromanisedWords[target.PendingIndex!.Value];

                if (collapsed.Length == 0)
                {
                    entries.RemoveAt(slot);
                }
                else if (proposal != null)
                {
                    if (placedPending(line, entries, slot, pending, proposal.Text) is not TimedUnit placed)
                        return false;

                    entries[slot] = (applyOriginalPipes(placed, collapsed, originalPipes,
                        LyricOriginals.RomanisationLanguage(editorBeatmap.Metadata.Language, new[] { collapsed })), null);
                }
                else
                {
                    if (collapsed == pending.Original)
                        return false;

                    entries[slot] = (null, pending with { Original = collapsed });
                }
            }

            commitEntries(editorBeatmap, hitObject, entries, line.Original);
            return true;
        }

        /// <summary>
        /// Sets the line's own ORIGINAL (the caption over it), or clears it with an empty string, in
        /// which case the caption falls back to the words' originals. Returns false when nothing
        /// changed. Single undo step.
        ///
        /// <para>A '=' after a character marks it as the one held there (<see cref="WordHold.OriginalChar"/>), and a hold without one
        /// loses its mark, unless <paramref name="readHolds"/> is false.</para>
        /// </summary>
        /// <param name="editorBeatmap">The beatmap being edited.</param>
        /// <param name="hitObject">The line whose original is committed.</param>
        /// <param name="original">The original as the mapper typed it.</param>
        /// <param name="holdMarksRefused">Called when a '=' could not be honoured: its word has no hold for it, or it is on a
        /// character that cannot be held.</param>
        /// <param name="readHolds">Whether the text says where the holds are.</param>
        public static bool SetLineOriginal(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, string original, System.Action? holdMarksRefused = null, bool readHolds = true)
        {
            var line = hitObject.Line;
            var (unmarked, held) = readOriginalHolds(LyricEscapes.Parse(original), out bool refused);
            var (collapsed, pipes) = originalMarkers(NormalizeOriginalInput(editorBeatmap, line, unmarked));
            collapsed = sameEquals(collapsed, OriginalCaption(line));
            string? value = collapsed.Length == 0 || collapsed == line.RawText ? null : collapsed;
            var units = line.Units.ToArray();
            if (value != null)
            {
                var matched = value == OriginalCaption(line) && line.Units.All(u => u.Original != null)
                              && string.Concat(line.Units.Select(u => string.Concat(u.Original!.Where(c => !char.IsWhiteSpace(c)))))
                              == string.Concat(value.Where(c => !char.IsWhiteSpace(c)))
                    ? line.Units.Select(u => u.Original).ToArray()
                    : Import.OriginalLyricGenerator.MatchWords(Import.JapaneseImport.AsRead(line), value, editorBeatmap.Metadata.Language);
                string? language = LyricOriginals.RomanisationLanguage(editorBeatmap.Metadata.Language, new[] { value });
                int cursor = 0;
                for (int i = 0; i < units.Length; i++)
                {
                    string? word = matched[i];
                    if (word == null)
                        continue;
                    int start = value.IndexOf(word, cursor, System.StringComparison.Ordinal);
                    if (start < 0)
                        continue;
                    var cuts = pipes.Where(p => p > start && p < start + word.Length).Select(p => p - start).ToArray();
                    units[i] = applyOriginalPipes(units[i], word, cuts, language);
                    cursor = start + word.Length;
                }
            }

            if (units.Where((u, i) => !HoldPlacement.PreservesHolds(line.Units[i], u)).Any())
                return false;

            // A caption that is not its words shows none of their marks, so it says nothing about them.
            if (readHolds && (held.Count > 0 || alignedWords(line, OriginalCaption(line) ?? line.RawText) != null))
            {
                string? played = Mods.TypeBeatModPolyglot.LanguageFor(editorBeatmap);
                var words = alignedWords(rebuild(line, units: units, originals: (value, line.UnromanisedWords)), collapsed);
                int[] places = heldPlaces(collapsed, held);
                int taken = 0;

                for (int i = 0; i < units.Length; i++)
                {
                    int start = words?.Where(w => w.Unit == i).Select(w => w.Start).DefaultIfEmpty(-1).First() ?? -1;
                    int[] own = start < 0 ? System.Array.Empty<int>()
                        : places.Where(p => p >= start && p < start + (units[i].Original ?? units[i].Text).Length).Select(p => p - start).ToArray();
                    taken += own.Length;
                    units[i] = withOriginalHolds(units[i], own, played, ref refused);
                }

                refused |= taken < places.Length;
                units = withPlayableMarks(rebuild(line, originals: (value, line.UnromanisedWords)), units, played, out bool unplayable).ToArray();
                refused |= unplayable;
            }

            if (refused)
                holdMarksRefused?.Invoke();

            if (value == line.Original && units.Where((u, i) => !sameOriginalWord(u, line.Units[i])).Any() == false)
                return false;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(line, units: units, originals: (value, line.UnromanisedWords)));
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            editorBeatmap.EndChange();
            return true;
        }

        /// <summary>A unit re-spelled: same span, and its subdivision and rests kept only while they still fit the new text.</summary>
        private static TimedUnit respelled(TimedUnit unit, string text) => new TimedUnit
        {
            Objects = unit.Objects.ForText(unit.Text, text),
            Text = text,
            StartTime = unit.StartTime,
            EndTime = unit.EndTime,
            Source = TimingSource.Explicit,
            Confidence = 1,
            SyllableBoundaries = unit.SyllableBoundaries,
            SyllableSplits = Gameplay.SyllableSegments.IsAuthoredValid(text, unit.SyllableBoundaries.Count + 1, unit.SyllableSplits)
                ? unit.SyllableSplits
                : System.Array.Empty<int>(),
            Pauses = carryPausesAcrossText(unit, text),
            Original = unit.Original, OriginalSplits = unit.OriginalSplits,
        };

        /// <summary>The line's words in slot order, each either a unit or an unromanised word.</summary>
        private static List<(TimedUnit? Unit, UnromanisedWord? Pending)> entriesOf(LyricLine line)
            => WordSlots(line).Select(s => s.UnitIndex is int u
                ? ((TimedUnit?)line.Units[u], (UnromanisedWord?)null)
                : ((TimedUnit?)null, (UnromanisedWord?)line.UnromanisedWords[s.PendingIndex!.Value])).ToList();

        /// <summary>
        /// The typed word an unromanised one of <paramref name="entries"/> becomes: at its own times where they are free. Nothing
        /// walls the typed words off from it, so they may have been timed over it since; it then gets the room they leave,
        /// or the half of a neighbour as with <see cref="AddWord"/>. Null when there is none.
        /// </summary>
        private static TimedUnit? placedPending(LyricLine line, List<(TimedUnit? Unit, UnromanisedWord? Pending)> entries, int slot, UnromanisedWord pending, string text)
        {
            int before = slot - 1, after = slot + 1;

            while (before >= 0 && entries[before].Unit == null)
                before--;

            while (after < entries.Count && entries[after].Unit == null)
                after++;

            var previous = before >= 0 ? entries[before].Unit : null;
            var next = after < entries.Count ? entries[after].Unit : null;

            double from = previous?.EndTime ?? line.StartTime;
            double to = next?.StartTime ?? line.EndTime;
            double start = pending.StartTime;
            double end = System.Math.Max(pending.EndTime, start);

            if (start >= from && end <= to)
                return placedWord(text, start, end);

            if (to - from >= MIN_WORD_SPAN_MS)
            {
                double span = System.Math.Min(System.Math.Max(end - start, MIN_WORD_SPAN_MS), to - from);
                start = System.Math.Max(from, System.Math.Min(start, to - span));
                return placedWord(text, start, start + span);
            }

            if (previous != null && carveAfter(previous, to, 1) is { } second)
            {
                entries[before] = (second.Neighbour, null);
                return placedWord(text, second.Start, second.End);
            }

            if (next != null && carveBefore(next, from, 1) is { } first)
            {
                entries[after] = (first.Neighbour, null);
                return placedWord(text, first.Start, first.End);
            }

            return null;
        }

        /// <summary>
        /// Writes a word list back as the line: the units in order (the text is theirs, joined), each
        /// unromanised word at the place the units before it give it. One undo step, and the map's
        /// granularity follows (an unromanised word, like a hand-timed one, needs words[]).
        /// </summary>
        private static void commitEntries(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject,
                                          List<(TimedUnit? Unit, UnromanisedWord? Pending)> entries, string? lineOriginal)
        {
            var line = hitObject.Line;
            var units = new List<TimedUnit>();
            var pending = new List<UnromanisedWord>();

            foreach (var (unit, word) in entries)
            {
                if (unit != null)
                    units.Add(unit);
                else if (word is UnromanisedWord w)
                    pending.Add(w with { Position = units.Count });
            }

            string rawText = string.Join(' ', units.Select(u => u.Text));

            editorBeatmap.BeginChange();
            if (lineOriginal == JoinedOriginal(line.Units, line.UnromanisedWords))
                lineOriginal = JoinedOriginal(units, pending);
            else if (lineOriginal != null)
                lineOriginal = updatedOriginalCaption(line, entries, lineOriginal);
            setLine(editorBeatmap, hitObject, normalizeOriginalSubdivisions(editorBeatmap, rebuild(line, rawText: rawText, units: units, originals: (lineOriginal, pending))));
            syncGranularity(editorBeatmap, keepAuthoredWords: true);

            // A LINE-granularity map writes no words[]. Supply a caption when absent, but retain
            // an updated caption's authored spacing and punctuation (Japanese need not have spaces).
            if (hitObject.Granularity == TimingGranularity.Line && hitObject.Line.Original == null && hitObject.Line.Units.Any(u => u.Original != null))
            {
                setLine(editorBeatmap, hitObject, rebuild(hitObject.Line, originals: (JoinedOriginal(hitObject.Line.Units, hitObject.Line.UnromanisedWords), hitObject.Line.UnromanisedWords)));
            }

            syncSingEndToLastUnit(editorBeatmap, hitObject, lastUnitEnd(line));
            editorBeatmap.EndChange();
        }
    }
}
