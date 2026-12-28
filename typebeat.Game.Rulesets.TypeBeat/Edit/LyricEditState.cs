// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Bindables;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Shared state of the lyric compose screen, cached into its subtree.
    /// The ACTIVE line is what the detail panel edits: the user's explicit selection when there
    /// is one, otherwise the line under the playhead (karaoke-style follow). While an
    /// interaction (drag / text focus) is live the active line is pinned so playback can't
    /// yank the surface out from under the user's pointer.
    /// </summary>
    public partial class LyricEditState
    {
        /// <summary>The explicit user selection; null = follow the playhead.</summary>
        public readonly Bindable<TypeBeatHitObject?> SelectedLine = new Bindable<TypeBeatHitObject?>();

        /// <summary>Which lyric script the compose editor displays. This is a view choice, not a map edit.</summary>
        public readonly BindableBool ShowOriginalLyrics = new BindableBool();

        /// <summary>
        /// True while someone else's map is being reviewed, or two difficulties are compared: every surface refuses its edits,
        /// while selecting, seeking, zooming and playback carry on. The compose screen keeps it in step with the review
        /// session's lock and <see cref="Comparing"/>.
        /// </summary>
        public readonly BindableBool ReadOnly = new BindableBool();

        /// <summary>
        /// True while the open difficulty is shown next to another one of its set (View > Compare). <see cref="ReadOnly"/> is on
        /// then too, and nothing can be selected.
        /// </summary>
        public readonly BindableBool Comparing = new BindableBool();

        /// <summary>
        /// All multi-selected lines (Ctrl/Shift+click in the line list). Contains
        /// <see cref="SelectedLine"/> whenever a multi-selection exists; empty when only the
        /// single primary selection (or playhead follow) is in effect. Polled by the line list.
        /// </summary>
        public readonly HashSet<TypeBeatHitObject> MultiSelectedLines = new HashSet<TypeBeatHitObject>();

        /// <summary>
        /// The range anchor: the line a plain or Ctrl+click last landed on. Shift+click always
        /// ranges FROM here, so repeated shift+clicks grow and shrink one run around a fixed
        /// anchor instead of walking it forward one click at a time (standard list semantics).
        /// </summary>
        private TypeBeatHitObject? rangeAnchor;

        /// <summary>The line Shift+click ranges from; null until something has been clicked.</summary>
        public TypeBeatHitObject? RangeAnchor => rangeAnchor;

        /// <summary>Plain click: single selection, replacing any multi-selection, and a fresh anchor.</summary>
        public void SelectLine(TypeBeatHitObject line)
        {
            MultiSelectedLines.Clear();
            rangeAnchor = line;
            SelectedLine.Value = line;
        }

        /// <summary>
        /// Ctrl+click: toggles a line's membership. The first toggle seeds the set with the
        /// current primary selection (so ctrl+click ADDS to what is visibly selected); removing
        /// the primary promotes another member; an emptied set returns to playhead follow.
        /// The clicked line becomes the new range anchor either way, so a following Shift+click
        /// ranges from where the user last pointed.
        /// </summary>
        public void ToggleLine(TypeBeatHitObject line)
        {
            if (MultiSelectedLines.Count == 0 && SelectedLine.Value is TypeBeatHitObject primary && primary != line)
                MultiSelectedLines.Add(primary);

            rangeAnchor = line;

            if (!MultiSelectedLines.Add(line))
                MultiSelectedLines.Remove(line);
            else
            {
                SelectedLine.Value = line;
                return;
            }

            if (SelectedLine.Value == line)
                SelectedLine.Value = MultiSelectedLines.OrderBy(o => o.LineIndex).LastOrDefault();
        }

        /// <summary>
        /// Shift+click: selects the contiguous run of <paramref name="ordered"/> between the
        /// ANCHOR (<see cref="RangeAnchor"/>, the last plain/Ctrl-clicked line) and
        /// <paramref name="line"/>, inclusive. The anchor deliberately does not move, so
        /// shift-clicking again re-ranges from the same place; the clicked line still becomes the
        /// primary (what the detail panel edits).
        /// </summary>
        public void SelectLineRange(IReadOnlyList<TypeBeatHitObject> ordered, TypeBeatHitObject line)
        {
            var anchor = rangeAnchor ?? SelectedLine.Value ?? line;

            int a = indexOf(ordered, anchor);
            int b = indexOf(ordered, line);

            if (a < 0 || b < 0)
            {
                SelectLine(line);
                return;
            }

            MultiSelectedLines.Clear();

            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++)
                MultiSelectedLines.Add(ordered[i]);

            rangeAnchor = anchor;
            SelectedLine.Value = line;
        }

        /// <summary>Drops the multi-selection and its anchor (the primary selection is the callers' concern).</summary>
        public void ClearMultiLineSelection()
        {
            MultiSelectedLines.Clear();
            rangeAnchor = null;
        }

        /// <summary>
        /// Drops a multi-line selection because the mapper picked a line or a word somewhere other than the line list:
        /// Copy and Delete take the selected lines ahead of a word, so they would act on those instead. With no
        /// multi-selection nothing changes, the anchor included.
        /// </summary>
        public void DropSection()
        {
            if (MultiSelectedLines.Count > 0)
                ClearMultiLineSelection();
        }

        /// <summary>Selects nothing: no lines, and no words on either track. The track that was worked on stays the one that is.</summary>
        public void DropSelection()
        {
            SelectedLine.Value = null;
            ClearMultiLineSelection();

            if (BackingTrackSelected)
                SelectBackingTrack();
            else
                ClearUnitSelection();
        }

        /// <summary>
        /// Playback moved on to <paramref name="line"/>: a single line marked with Ctrl+click is dropped, as a plainly selected
        /// one is. Two or more are a section, which stays.
        /// </summary>
        public void DropSingleMark(TypeBeatHitObject line)
        {
            if (MultiSelectedLines.Count == 1 && !MultiSelectedLines.Contains(line))
                MultiSelectedLines.Clear();
        }

        /// <summary>
        /// The lines a SECTION-level operation should act on, in typing order: the multi-selection
        /// when there is one, else the single primary selection, else empty (the caller decides
        /// what "nothing selected" means for it).
        /// </summary>
        public List<TypeBeatHitObject> SelectedLinesInOrder(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            if (MultiSelectedLines.Count > 0)
                return ordered.Where(MultiSelectedLines.Contains).ToList();

            if (SelectedLine.Value is TypeBeatHitObject single && ordered.Contains(single))
                return new List<TypeBeatHitObject> { single };

            return new List<TypeBeatHitObject>();
        }

        /// <summary>
        /// Re-points the multi-selection and the range anchor at live hit objects after an
        /// undo/redo (which replaces every instance): stale entries are found again by
        /// <see cref="Rebound(IReadOnlyList{TypeBeatHitObject}, TypeBeatHitObject)"/>, vanished lines are dropped.
        /// </summary>
        public void RebindMultiSelection(IReadOnlyList<TypeBeatHitObject> ordered, Func<TypeBeatHitObject, bool> stillAlive)
        {
            if (rangeAnchor != null && !stillAlive(rangeAnchor))
                rangeAnchor = Rebound(ordered, rangeAnchor);

            if (MultiSelectedLines.Count > 0 && !MultiSelectedLines.All(stillAlive))
            {
                var rebound = MultiSelectedLines
                              .Select(o => stillAlive(o) ? o : Rebound(ordered, o))
                              .Where(o => o != null)
                              .Select(o => o!)
                              .ToList();

                MultiSelectedLines.Clear();

                foreach (var o in rebound)
                    MultiSelectedLines.Add(o);
            }

            boundLineCount = ordered.Count;
        }

        /// <summary>How many lines the map had when the selection was last bound to it.</summary>
        private int boundLineCount;

        /// <summary>
        /// The live line that stands where <paramref name="stale"/> stood before an undo or redo: the one
        /// that starts when it did with the same text, or with the text a split or a merge left it. A line
        /// the step moved or reworded is found by its index, but only while the number of lines is the same:
        /// a line added or removed above it hands its index to another one. Null when it is gone.
        /// </summary>
        public TypeBeatHitObject? Rebound(IReadOnlyList<TypeBeatHitObject> ordered, TypeBeatHitObject stale) => Rebound(ordered, stale, boundLineCount);

        /// <summary><see cref="Rebound(IReadOnlyList{TypeBeatHitObject}, TypeBeatHitObject)"/> for a line bound to the map when it had <paramref name="lineCount"/> lines.</summary>
        public static TypeBeatHitObject? Rebound(IReadOnlyList<TypeBeatHitObject> ordered, TypeBeatHitObject stale, int lineCount)
        {
            var line = stale.Line;

            return ordered.FirstOrDefault(o => Math.Abs(o.Line.StartTime - line.StartTime) < 1
                                               && (o.Line.RawText.StartsWith(line.RawText, StringComparison.Ordinal) || line.RawText.StartsWith(o.Line.RawText, StringComparison.Ordinal)))
                   ?? (ordered.Count == lineCount ? ordered.FirstOrDefault(o => o.LineIndex == stale.LineIndex) : null);
        }

        /// <summary>
        /// The live line that holds the words of a line which is gone (<see cref="Rebound(IReadOnlyList{TypeBeatHitObject}, TypeBeatHitObject)"/>
        /// found none) at its end, at their times, and where they begin in it: the undo of a split joins the second half to
        /// the first again. Null when the words are gone too.
        /// </summary>
        public static (TypeBeatHitObject Line, int FirstWord)? HolderOfWords(IReadOnlyList<TypeBeatHitObject> ordered, TypeBeatHitObject stale)
        {
            var words = stale.Line.Units;

            if (words.Count == 0)
                return null;

            foreach (var o in ordered)
            {
                int first = o.Line.Units.Count - words.Count;

                if (first > 0 && Math.Abs(o.Line.Units[first].StartTime - words[0].StartTime) < 1
                              && o.Line.RawText.EndsWith(" " + stale.Line.RawText, StringComparison.Ordinal))
                    return (o, first);
            }

            return null;
        }

        private static int indexOf(IReadOnlyList<TypeBeatHitObject> list, TypeBeatHitObject item)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == item)
                    return i;
            }

            return -1;
        }

        /// <summary>What the detail surface shows (selection ?? playhead line). Maintained by the screen.</summary>
        public readonly Bindable<TypeBeatHitObject?> ActiveLine = new Bindable<TypeBeatHitObject?>();

        /// <summary>
        /// The PRIMARY focused word unit within the active line (-1 = none). Used by single-target
        /// actions (tap-stamp T, split S) and as the anchor for range selection. Always a member of
        /// <see cref="SelectedUnitIndices"/> when >= 0.
        /// </summary>
        public readonly BindableInt SelectedUnitIndex = new BindableInt(-1);

        /// <summary>All selected word units within the active line (multi-select). Polled by the word strip.</summary>
        public readonly HashSet<int> SelectedUnitIndices = new HashSet<int>();

        /// <summary>Selects a single unit, replacing any multi-selection.</summary>
        public void SelectUnit(int index)
        {
            SelectedUnitIndices.Clear();

            if (index >= 0)
            {
                SelectedUnitIndices.Add(index);
                SelectMainTrack();
            }

            SelectedUnitIndex.Value = index;
        }

        /// <summary>Selects every word unit in the active line, or clears the selection for an empty line.</summary>
        public void SelectAllUnits(int unitCount)
        {
            SelectedUnitIndices.Clear();
            SelectMainTrack();

            for (int i = 0; i < unitCount; i++)
                SelectedUnitIndices.Add(i);

            SelectedUnitIndex.Value = unitCount > 0 ? unitCount - 1 : -1;
        }

        /// <summary>Toggles a unit's membership in the selection (Ctrl+click); updates the anchor.</summary>
        public void ToggleUnit(int index)
        {
            if (index < 0)
                return;

            SelectMainTrack();

            if (!SelectedUnitIndices.Add(index))
                SelectedUnitIndices.Remove(index);

            SelectedUnitIndex.Value = SelectedUnitIndices.Contains(index)
                ? index
                : SelectedUnitIndices.Count > 0 ? SelectedUnitIndices.Max() : -1;
        }

        /// <summary>Selects the contiguous run between the anchor and <paramref name="index"/> (Shift+click).</summary>
        public void SelectUnitRange(int anchor, int index)
        {
            int lo = System.Math.Min(anchor, index);
            int hi = System.Math.Max(anchor, index);

            SelectedUnitIndices.Clear();
            SelectMainTrack();

            for (int i = lo; i <= hi; i++)
            {
                if (i >= 0)
                    SelectedUnitIndices.Add(i);
            }

            SelectedUnitIndex.Value = index;
        }

        /// <summary>
        /// Re-points the word selection at <paramref name="indices"/>, <paramref name="primary"/> the
        /// primary one, on the main track: what a drop of backing words onto it does, so the selection
        /// lands on the words it made (as <see cref="SetBackingSelection"/> does on the backing track).
        /// </summary>
        public void SetUnitSelection(IEnumerable<int> indices, int primary)
        {
            SelectedUnitIndices.Clear();
            SelectMainTrack();

            foreach (int i in indices)
            {
                if (i >= 0)
                    SelectedUnitIndices.Add(i);
            }

            if (primary >= 0)
                SelectedUnitIndices.Add(primary);

            SelectedUnitIndex.Value = primary;
        }

        /// <summary>
        /// The word units a WORD-level action addresses: the multi-selection when there is one, else
        /// the primary focused word, else none (each action decides what "nothing selected" means for
        /// it). Ascending, and never past <paramref name="wordCount"/>, the active line's word count.
        /// </summary>
        public int[] SelectedUnitsInOrder(int wordCount)
        {
            IEnumerable<int> selected = SelectedUnitIndices.Count > 0
                ? SelectedUnitIndices
                : SelectedUnitIndex.Value >= 0
                    ? new[] { SelectedUnitIndex.Value }
                    : Array.Empty<int>();

            return selected.Where(i => i >= 0 && i < wordCount).OrderBy(i => i).ToArray();
        }

        /// <summary>Clears the word-unit selection (e.g. when the active line changes).</summary>
        public void ClearUnitSelection()
        {
            SelectedUnitIndices.Clear();
            SelectedUnitIndex.Value = -1;
        }

        /// <summary>
        /// A word waiting for its line to become active (backlog 343): set by
        /// <see cref="SelectLineAtWord"/>, applied or discarded by <see cref="ResetUnitSelectionFor"/>.
        /// </summary>
        private (TypeBeatHitObject line, int index)? pendingUnit;

        /// <summary>
        /// One click on a word of ANOTHER line (backlog 343): selects that line, and that word once
        /// the line has become active. Word selection is scoped to the active line and the line change
        /// clears it (<see cref="ResetUnitSelectionFor"/>), so the word is held until then rather than
        /// selected now and wiped a frame later, which left the next paste anchored on word zero.
        /// </summary>
        public void SelectLineAtWord(TypeBeatHitObject line, int index)
        {
            pendingUnit = (line, index);
            pendingBacking = null;
            SelectMainTrack();
            SelectedLine.Value = line;
        }

        /// <summary>
        /// The word-selection reset every ACTIVE LINE change performs: the old line's words are
        /// cleared, and a word <see cref="SelectLineAtWord"/> is holding for <paramref name="active"/>
        /// is selected. A held word for any other line is dropped (playback took the surface elsewhere).
        /// </summary>
        public void ResetUnitSelectionFor(TypeBeatHitObject? active)
        {
            ClearUnitSelection();
            resetBackingSelectionFor(active);

            if (pendingUnit is (TypeBeatHitObject line, int index) && line == active && index >= 0 && index < line.Line.Units.Count)
                SelectUnit(index);

            pendingUnit = null;
            stampedToEnd = null;
        }

        /// <summary>
        /// The counterpart of <see cref="ResetUnitSelectionFor"/> for the same line after an undo or redo, where
        /// <paramref name="replacement"/> stands in for the active line's old instance: the selected words stay selected,
        /// save those the line no longer has.
        /// </summary>
        public void KeepUnitSelectionFor(TypeBeatHitObject replacement)
        {
            pendingUnit = null;
            pendingBacking = null;

            dropPastEnd(SelectedUnitIndices, SelectedUnitIndex, TypeBeatEditorOperations.WordCount(replacement.Line));
            dropPastEnd(SelectedBackingIndices, SelectedBackingIndex, replacement.Line.BackingVocals.Count);

            if (stampedToEnd is (_, LyricTrack track, double time))
                stampedToEnd = (replacement, track, time);
        }

        private static void dropPastEnd(HashSet<int> selected, BindableInt primary, int count)
        {
            selected.RemoveWhere(i => i >= count);

            if (primary.Value >= count)
                primary.Value = selected.Count > 0 ? selected.Max() : -1;
        }

        /// <summary>
        /// The line and track whose last word tap-to-time (the T key) stamped last, and when: nothing is selected after it,
        /// as before a line's first word. Forgotten when the active line changes.
        /// </summary>
        private (TypeBeatHitObject line, LyricTrack track, double time)? stampedToEnd;

        /// <summary>Notes that tap-to-time stamped the last word of <paramref name="line"/>'s selected track at <paramref name="time"/>.</summary>
        public void NoteStampedToEnd(TypeBeatHitObject line, double time) => stampedToEnd = (line, SelectedTrack.Value, time);

        /// <summary>
        /// Whether a tap at <paramref name="time"/> with no word selected comes after the last word of a line just timed to
        /// its end: one press too many, or one for the next line before that line starts. Starting over at the first word
        /// would move it behind the others. Going back in the song first does start over.
        /// </summary>
        public bool IsStampedToEnd(TypeBeatHitObject line, double time)
            => stampedToEnd is (TypeBeatHitObject stamped, LyricTrack track, double end) && stamped == line && track == SelectedTrack.Value && time >= end;

        /// <summary>
        /// Raised when an editor action is REFUSED (backlog 343: a word paste with nowhere to land),
        /// so the detail panel can flash its error colour.
        /// </summary>
        public event Action? ActionRefused;

        /// <summary>Reports a refused action to whoever shows it (<see cref="ActionRefused"/>).</summary>
        public void Refuse() => ActionRefused?.Invoke();

        private int interactionLocks;

        /// <summary>True while a drag or text edit is live; playhead-follow is frozen.</summary>
        public bool InteractionPinned => interactionLocks > 0;

        public void BeginInteraction() => interactionLocks++;

        public void EndInteraction()
        {
            interactionLocks = System.Math.Max(0, interactionLocks - 1);

            if (interactionLocks == 0)
                InteractionEnded?.Invoke();
        }

        /// <summary>Raised when the last live drag is over and its change closed.</summary>
        public event Action? InteractionEnded;

        /// <summary>When set, playback auto-pauses at this time (A/B line replay).</summary>
        public double? ReplayStopTime;

        /// <summary>
        /// Magnet a dragged WORD boundary onto the caret when it comes within a few pixels of it.
        /// On by default: the caret is the mapper's reference point, so landing a word edge exactly
        /// on what they just listened to is the common case.
        /// </summary>
        public readonly BindableBool SnapToCaret = new BindableBool(true);

        /// <summary>
        /// Raised to ask the fine-timing strip to bring a time INTO VIEW: a one-shot pan that
        /// leaves the caret alone (a left-list line click, an undone edit somewhere off screen).
        /// An event rather than a bindable because the same time may be requested twice in a row.
        /// </summary>
        public event Action<double>? ViewSnapRequested;

        /// <summary>Asks every listening surface to pan its view to <paramref name="time"/>.</summary>
        public void RequestViewSnap(double time) => ViewSnapRequested?.Invoke(time);

        /// <summary>
        /// The live tap-timing recording, or null when not recording. Set by
        /// <see cref="TapTimingOverlay"/>; read by the timeline surfaces so they can draw the pass's
        /// ghost markers. Nothing in it has been committed to the beatmap.
        /// </summary>
        public TapTimingSession? TapSession;

        /// <summary>
        /// Refuses an edit made beside a running tap pass (<see cref="Refuse"/>), and returns whether one runs. Its Finish
        /// writes the lines as they were when it started, so the edit would be lost with it.
        /// </summary>
        public bool RefuseDuringTapPass()
        {
            if (TapSession == null)
                return false;

            Refuse();
            return true;
        }

        /// <summary>The time of a tap whose key is held past the hold threshold, drawn as a growing ghost bar.</summary>
        public double? TapHoldStart;

        /// <summary>
        /// The section the live pass is timing, or null when not recording. Set and cleared by
        /// <see cref="TapTimingOverlay"/> alongside <see cref="TapSession"/>; read by every surface
        /// that renders lyric content, which hides everything outside it for the duration of the
        /// pass so the mapper sees only the lines they are timing.
        /// </summary>
        public TapScope? TapScope;

        /// <summary>
        /// Whether <paramref name="line"/> should be HIDDEN right now: a pass is running and this
        /// line is outside it. False whenever no pass is running, and false for every line when the
        /// pass took the whole-sheet default.
        /// </summary>
        public bool HiddenByTapScope(TypeBeatHitObject line) => TapScope != null && !TapScope.Covers(line);

        /// <summary>Whether word <paramref name="unitIndex"/> of <paramref name="line"/> should be hidden right now.</summary>
        public bool HiddenByTapScope(TypeBeatHitObject line, int unitIndex)
            => TapScope != null && !TapScope.Covers(line, unitIndex);
    }
}
