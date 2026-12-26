// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// The BACKING VOCAL edits (backlog 445). A line's backing words live inside its window, listed in
    /// the order they start, and every edit here keeps them there: a word is never moved before its
    /// line's start or past its end. Words may overlap (two voices singing at once), and a word dragged
    /// past another simply REORDERS them (backlog 460): the list is re-sorted, which is also the order
    /// the line list spells them out in brackets and the order their default anchors spread them
    /// across the line. The edits that can reorder return where their word went. Each edit is one undo
    /// step, or part of the caller's drag transaction.
    ///
    /// <para>The indices are entries of the line's flat list, in which a subdivided word (backlog 452) is
    /// several consecutive entries (see <see cref="BackingVocals"/>). Edits that address a WORD (timing,
    /// moving, removing, copying) take the whole run whichever piece they are given; only an anchor and
    /// a divider belong to one piece.</para>
    /// </summary>
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// Sets a line's backing vocals from TEXT: one word per whitespace-separated token, "h|a" being
        /// a word in two pieces. As many words as before keep the timing and placement of the words they
        /// replace, in order; more or fewer are placed by <see cref="placeChangedBacking"/>, around the ones
        /// that stayed. With none of the old words left, words beyond the old count are spread after the last
        /// kept one across the rest of the line's sung span (the whole sung span for a line that had none).
        /// Empty text removes them all. Returns whether anything changed.
        /// </summary>
        public static bool SetBackingVocalText(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, string? text)
        {
            var line = hitObject.Line;
            string[][] tokens = BackingVocals.Words(LyricEscapes.Parse(text ?? string.Empty)).Select(BackingVocals.PiecesOf).Where(p => p.Length > 0).ToArray();
            var old = line.BackingVocals;
            int[] heads = Enumerable.Range(0, old.Count).Where(i => !old[i].Joined).ToArray();

            var words = tokens.Length == heads.Length ? null : placeChangedBacking(line, heads, tokens);

            if (words == null)
            {
                words = new List<BackingVocal>(tokens.Length);

                for (int i = 0; i < Math.Min(tokens.Length, heads.Length); i++)
                    words.AddRange(respell(old, heads[i], BackingVocals.RunEnd(old, heads[i]), tokens[i]));

                if (tokens.Length > heads.Length)
                    appendBacking(line, words, tokens[heads.Length..]);
            }

            var fitted = BackingVocals.Fit(words, line.StartTime, line.EndTime);

            if (fitted.SequenceEqual(old))
                return false;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, withBacking(line, fitted));
            editorBeatmap.EndChange();
            return true;
        }

        /// <summary>
        /// The backing words of a line whose text gained or lost some, by the rules <see cref="placeChangedWords"/> has for
        /// typed words: a word that is still there keeps its times, a new one goes beside the word before it (or, first in
        /// the line, the word after it), a deleted one leaves a gap, and a reworded run shares the time of the words it
        /// replaces, one for one while there are as many. Words added at the end are spread over the rest of the sung span,
        /// as they always were. Null when no word stayed, or a new one has no room.
        /// </summary>
        private static List<BackingVocal>? placeChangedBacking(LyricLine line, int[] heads, string[][] tokens)
        {
            var old = line.BackingVocals;
            var runs = heads.Select(h => old.Skip(h).Take(BackingVocals.RunEnd(old, h) - h + 1).ToArray()).ToArray();

            if (alignWords(runs.Select(spelled).ToArray(), tokens.Select(p => string.Concat(p)).ToArray()) is not { } steps)
                return null;

            var result = new List<BackingVocal[]>(tokens.Length);
            // The next kept word as a word placed before it left it, if one was.
            BackingVocal[]? cutFollower = null;

            foreach (var step in steps)
            {
                int leaving = step.OldEnd - step.OldStart, arriving = step.NewEnd - step.NewStart;

                if (step.Kept || leaving == arriving)
                {
                    for (int i = 0; i < arriving; i++)
                    {
                        var run = cutFollower ?? runs[step.OldStart + i];
                        cutFollower = null;
                        result.Add(respell(run, 0, run.Length - 1, tokens[step.NewStart + i]).ToArray());
                    }

                    continue;
                }

                if (arriving == 0)
                    continue;

                string[][] added = tokens[step.NewStart..step.NewEnd];
                var before = result.Count > 0 ? result[^1] : null;
                var after = step.OldEnd < runs.Length ? runs[step.OldEnd] : null;

                if (leaving == 0 && after == null)
                {
                    var appended = result.SelectMany(run => run).ToList();
                    appendBacking(line, appended, added);
                    return appended;
                }

                double least = BackingVocals.MIN_SPAN_MS * arriving;
                double start, end;

                if (leaving > 0)
                {
                    start = runs[step.OldStart][0].StartTime;
                    end = runs[step.OldStart..step.OldEnd].Max(run => run[^1].EndTime);

                    // Before the next word starts where there is room, so the order stays the one typed.
                    if (after != null && after[0].StartTime - start >= least)
                        end = Math.Min(end, after[0].StartTime);
                }
                else if (before != null && before[^1].EndTime > after![0].StartTime)
                {
                    // Between two words sung over each other, over the later half of what the first has to itself.
                    start = (before[0].StartTime + after[0].StartTime) / 2;
                    end = after[0].StartTime;
                }
                else if (before != null && carveAfter(wholeWord(before), after![0].StartTime, arriving, BackingVocals.MIN_SPAN_MS) is { } carved)
                {
                    result[^1] = cutBacking(before, carved.Neighbour.StartTime, carved.Neighbour.EndTime);
                    (start, end) = (carved.Start, carved.End);
                }
                else if (carveBefore(wholeWord(after!), before?[^1].EndTime ?? line.StartTime, arriving, BackingVocals.MIN_SPAN_MS) is { } yielded)
                {
                    cutFollower = cutBacking(after!, yielded.Neighbour.StartTime, yielded.Neighbour.EndTime);
                    (start, end) = (yielded.Start, yielded.End);
                }
                else
                    return null;

                if (end - start < least)
                    return null;

                var spread = BackingVocals.Spread(added.Select(p => string.Concat(p)).ToArray(), start, end);

                for (int i = 0; i < arriving; i++)
                    result.Add(respell(new[] { spread[i] with { Anchor = i < leaving ? runs[step.OldStart + i][0].Anchor : null } }, 0, 0, added[i]).ToArray());
            }

            return result.SelectMany(run => run).ToList();

            static string spelled(BackingVocal[] run) => string.Concat(run.Select(piece => piece.Text));

            static TimedUnit wholeWord(BackingVocal[] run) => placedWord(spelled(run), run[0].StartTime, run[^1].EndTime);
        }

        /// <summary>
        /// Spreads <paramref name="added"/> after the last of <paramref name="words"/>, over the rest of the line's sung span.
        /// </summary>
        private static void appendBacking(LyricLine line, List<BackingVocal> words, string[][] added)
        {
            double from = words.Count > 0 ? Math.Max(words[^1].EndTime, line.StartTime) : line.StartTime;
            double to = Math.Max(line.SingEndTime, from);

            // No room left in the sung span: use the rest of the window, and failing that stack the
            // new words at its end with the minimum span each, for the mapper to drag apart.
            if (to - from < BackingVocals.MIN_SPAN_MS * added.Length)
                to = Math.Max(line.EndTime, from);

            if (to - from < BackingVocals.MIN_SPAN_MS * added.Length)
                from = Math.Max(line.StartTime, to - BackingVocals.MIN_SPAN_MS * added.Length);

            var spread = BackingVocals.Spread(added.Select(p => string.Concat(p)).ToArray(), from, to);

            for (int i = 0; i < spread.Count; i++)
                words.AddRange(respell(new[] { spread[i] }, 0, 0, added[i]));
        }

        /// <summary>
        /// A word's pieces with one of its edges moved in to give up room. A piece left with less than
        /// <see cref="BackingVocals.MIN_SPAN_MS"/> hands its letters to the one beside it.
        /// </summary>
        private static BackingVocal[] cutBacking(BackingVocal[] run, double start, double end)
        {
            var pieces = run.ToList();

            while (pieces.Count > 1 && end - pieces[^1].StartTime < BackingVocals.MIN_SPAN_MS)
            {
                pieces[^2] = pieces[^2] with { Text = pieces[^2].Text + pieces[^1].Text };
                pieces.RemoveAt(pieces.Count - 1);
            }

            while (pieces.Count > 1 && pieces[0].EndTime - start < BackingVocals.MIN_SPAN_MS)
            {
                pieces[0] = pieces[0] with { Text = pieces[0].Text + pieces[1].Text, EndTime = pieces[1].EndTime };
                pieces.RemoveAt(1);
            }

            pieces[0] = pieces[0] with { StartTime = start };
            pieces[^1] = pieces[^1] with { EndTime = end };
            return pieces.ToArray();
        }

        /// <summary>
        /// Re-times backing word <paramref name="index"/> to [<paramref name="newStart"/>, <paramref name="newEnd"/>]:
        /// the start is kept inside the line, the end inside the line and at least
        /// <see cref="BackingVocals.MIN_SPAN_MS"/> after the start. A start moved past another word's
        /// reorders them. Returns the word's (first piece's) index afterwards, or <paramref name="index"/>
        /// when there was no such word.
        /// </summary>
        public static int SetBackingVocalTiming(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index, double newStart, double newEnd)
        {
            var line = hitObject.Line;

            if (index < 0 || index >= line.BackingVocals.Count)
                return index;

            var words = line.BackingVocals.ToArray();
            int head = BackingVocals.RunStart(words, index);
            int tail = BackingVocals.RunEnd(words, index);
            var (floor, ceiling) = backingStartRange(line, head);

            // A subdivided word's edges stop at its own pieces: the dividers stay where they are.
            if (tail > head)
                ceiling = Math.Max(floor, words[head + 1].StartTime - BackingVocals.MIN_SPAN_MS);

            double start = Math.Clamp(newStart, floor, ceiling);
            double lastStart = tail > head ? words[tail].StartTime : start;
            double end = Math.Clamp(newEnd, Math.Min(lastStart + BackingVocals.MIN_SPAN_MS, line.EndTime), line.EndTime);

            words[head] = words[head] with { StartTime = start };
            words[tail] = words[tail] with { EndTime = Math.Max(lastStart, end) };

            return movedTo(commitBacking(editorBeatmap, hitObject, words), head);
        }

        /// <summary>
        /// Moves backing word <paramref name="index"/> rigidly so it starts at <paramref name="newStart"/>,
        /// keeping its length where the line has room for it. Past another word's start, the two swap
        /// places in the order. Returns the word's (first piece's) index afterwards, as
        /// <see cref="SetBackingVocalTiming"/> does.
        /// </summary>
        public static int MoveBackingVocal(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index, double newStart)
        {
            var line = hitObject.Line;

            if (index < 0 || index >= line.BackingVocals.Count)
                return index;

            var words = line.BackingVocals.ToArray();
            int head = BackingVocals.RunStart(words, index);
            int tail = BackingVocals.RunEnd(words, index);
            double length = Math.Max(BackingVocals.MIN_SPAN_MS, words[tail].EndTime - words[head].StartTime);
            var (floor, ceiling) = backingStartRange(line, head);
            double start = Math.Clamp(Math.Min(newStart, line.EndTime - length), floor, ceiling);
            double delta = start - words[head].StartTime;

            for (int i = head; i <= tail; i++)
                words[i] = words[i] with { StartTime = words[i].StartTime + delta, EndTime = words[i].EndTime + delta };

            words[head] = words[head] with { StartTime = start };
            words[tail] = words[tail] with { EndTime = Math.Min(line.EndTime, start + length) };

            return movedTo(commitBacking(editorBeatmap, hitObject, words), head);
        }

        /// <summary>
        /// Tap-to-time on a backing word: its start goes to <paramref name="time"/> and its end stays, as
        /// <see cref="StampUnitStart"/> does with a typed word. A time past its (first piece's) end moves the whole word
        /// there instead. Returns the word's (first piece's) index afterwards.
        /// </summary>
        public static int StampBackingVocalStart(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index, double time)
        {
            var words = hitObject.Line.BackingVocals;

            if (index < 0 || index >= words.Count)
                return index;

            return time <= words[BackingVocals.RunStart(words, index)].EndTime - BackingVocals.MIN_SPAN_MS
                ? SetBackingVocalTiming(editorBeatmap, hitObject, index, time, words[BackingVocals.RunEnd(words, index)].EndTime)
                : MoveBackingVocal(editorBeatmap, hitObject, index, time);
        }

        /// <summary>
        /// Snaps the start, the end and every divider of the <paramref name="selected"/> backing words, as one undo step
        /// (<see cref="QuantizeWords"/> for the backing track). An edge whose grid line is outside the line stays where it
        /// is, and a word the grid would crush is left alone. Returns where each selected entry went.
        /// </summary>
        public static int[] QuantizeBackingVocals(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IReadOnlyList<int> selected, Func<double, double> snap)
        {
            var line = hitObject.Line;
            var words = line.BackingVocals.ToArray();

            foreach (int head in selected.Select(i => BackingVocals.RunStart(words, i)).Distinct())
            {
                int tail = BackingVocals.RunEnd(words, head);
                double start = snap(words[head].StartTime), end = snap(words[tail].EndTime);

                if (start < line.StartTime)
                    start = words[head].StartTime;

                if (end > line.EndTime)
                    end = words[tail].EndTime;

                if (end - start < BackingVocals.MIN_SPAN_MS * (tail - head + 1))
                    continue;

                // The dividers go where a typed word's subdivisions would.
                var unit = new TimedUnit
                {
                    Text = string.Concat(words[head..(tail + 1)].Select(w => w.Text)),
                    StartTime = words[head].StartTime,
                    EndTime = words[tail].EndTime,
                    SyllableBoundaries = words[(head + 1)..(tail + 1)].Select(w => w.StartTime).ToArray(),
                };
                double[] edges = quantizeSubdivisions(unit, retime(unit, start, end), snap).SyllableBoundaries.Prepend(start).Append(end).ToArray();

                if (edges.Length != tail - head + 2)
                    continue;

                for (int i = head; i <= tail; i++)
                    words[i] = words[i] with { StartTime = edges[i - head], EndTime = edges[i - head + 1] };
            }

            int[] positions = commitBacking(editorBeatmap, hitObject, words);
            return selected.Select(i => movedTo(positions, i)).ToArray();
        }

        /// <summary>
        /// "subdivide" on a backing word (backlog 452): one piece of it is cut in two, the second half
        /// popping up at the cut with its own anchor on the default place. A caret inside a piece with
        /// the room for it cuts there, anything else bisects the widest piece, so pressing again keeps
        /// splitting. The letters are shared out by where the cut falls in the piece. False when no
        /// piece can be cut: one letter long, or too short to leave both halves
        /// <see cref="BackingVocals.MIN_SPAN_MS"/>. A word sung over this one (backlog 460) is no wall:
        /// the words are ordered by where each WORD starts, so a cut changes no order.
        /// </summary>
        public static bool SubdivideBackingVocal(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index, double? caretTime)
        {
            var line = hitObject.Line;

            if (index < 0 || index >= line.BackingVocals.Count)
                return false;

            var words = line.BackingVocals.ToList();
            int head = BackingVocals.RunStart(words, index);
            int tail = BackingVocals.RunEnd(words, index);

            double latestCut(int piece) => words[piece].EndTime;

            int target = -1;
            double cut = 0;

            if (caretTime is double caret)
            {
                for (int i = head; i <= tail && target < 0; i++)
                {
                    if (words[i].Text.Length >= 2 && caret - words[i].StartTime >= BackingVocals.MIN_SPAN_MS
                                                  && words[i].EndTime - caret >= BackingVocals.MIN_SPAN_MS && caret <= latestCut(i))
                    {
                        target = i;
                        cut = caret;
                    }
                }
            }

            if (target < 0)
            {
                double widest = 0;

                for (int i = head; i <= tail; i++)
                {
                    double width = latestCut(i) - words[i].StartTime;

                    if (words[i].Text.Length >= 2 && width >= BackingVocals.MIN_SPAN_MS * 2 && width > widest)
                    {
                        widest = width;
                        target = i;
                        cut = words[i].StartTime + width / 2;
                    }
                }
            }

            if (target < 0)
                return false;

            var piece = words[target];
            int letters = Math.Clamp((int)Math.Round(piece.Text.Length * (cut - piece.StartTime) / (piece.EndTime - piece.StartTime), MidpointRounding.AwayFromZero), 1, piece.Text.Length - 1);

            // Never between the two halves of one character.
            if (char.IsLowSurrogate(piece.Text[letters]))
                letters = letters + 1 < piece.Text.Length ? letters + 1 : letters - 1;

            if (letters <= 0)
                return false;

            words[target] = piece with { Text = piece.Text[..letters], EndTime = cut };
            words.Insert(target + 1, new BackingVocal(piece.Text[letters..], cut, piece.EndTime, null, true));

            commitBacking(editorBeatmap, hitObject, words);
            return true;
        }

        /// <summary>
        /// "unsubdivide" on a backing word (backlog 452): the inverse press, merging its narrowest
        /// adjacent pair of pieces, so a word subdivided N times comes back after N presses. False for a
        /// word in one piece.
        /// </summary>
        public static bool UnsubdivideBackingVocal(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index)
        {
            var words = hitObject.Line.BackingVocals;

            if (index < 0 || index >= words.Count)
                return false;

            int head = BackingVocals.RunStart(words, index);
            int tail = BackingVocals.RunEnd(words, index);

            if (tail == head)
                return false;

            int narrowest = head + 1;

            for (int i = head + 2; i <= tail; i++)
            {
                if (words[i].EndTime - words[i - 1].StartTime < words[narrowest].EndTime - words[narrowest - 1].StartTime)
                    narrowest = i;
            }

            RemoveBackingSubdivision(editorBeatmap, hitObject, narrowest);
            return true;
        }

        /// <summary>
        /// Moves the divider in front of piece <paramref name="index"/> (the dotted line's drag), which
        /// is when that piece pops up: the two pieces either side keep at least
        /// <see cref="BackingVocals.MIN_SPAN_MS"/>. Another word sung over this one is no wall (see
        /// <see cref="SubdivideBackingVocal"/>).
        /// </summary>
        public static void SetBackingSubdivision(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index, double time)
        {
            var words = hitObject.Line.BackingVocals.ToArray();

            if (index <= 0 || index >= words.Length || !words[index].Joined)
                return;

            double low = words[index - 1].StartTime + BackingVocals.MIN_SPAN_MS;
            double high = words[index].EndTime - BackingVocals.MIN_SPAN_MS;

            if (high < low)
                return;

            double cut = Math.Clamp(time, low, high);

            words[index - 1] = words[index - 1] with { EndTime = cut };
            words[index] = words[index] with { StartTime = cut };

            commitBacking(editorBeatmap, hitObject, words);
        }

        /// <summary>Takes the divider in front of piece <paramref name="index"/> back out: that piece's letters and time go to the piece before it, whose anchor stays.</summary>
        public static void RemoveBackingSubdivision(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index)
        {
            var words = hitObject.Line.BackingVocals.ToList();

            if (index <= 0 || index >= words.Count || !words[index].Joined)
                return;

            words[index - 1] = words[index - 1] with { Text = words[index - 1].Text + words[index].Text, EndTime = words[index].EndTime };
            words.RemoveAt(index);

            commitBacking(editorBeatmap, hitObject, words);
        }

        /// <summary>
        /// Places backing word <paramref name="index"/>'s pop-up point across the line: a fraction of the
        /// line's width (0 its left edge, 1 its right edge), or null to put it back on its default place.
        /// </summary>
        public static void SetBackingVocalAnchor(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index, double? anchor)
        {
            var line = hitObject.Line;

            if (index < 0 || index >= line.BackingVocals.Count)
                return;

            replaceBacking(editorBeatmap, hitObject, index, line.BackingVocals[index] with { Anchor = anchor is double a ? BackingVocals.RoundAnchor(a) : null });
        }

        /// <summary>How long a backing word added by "add word" is, where its line has the room.</summary>
        public const double NEW_BACKING_WORD_MS = 400;

        /// <summary>
        /// "add word" on the backing track: a new backing word (<see cref="NEW_WORD_TEXT"/>, renamed in
        /// the line's text like any new word) starting at <paramref name="time"/> when that falls inside
        /// the line, else right after the line's last backing word (at its start for the first one),
        /// <see cref="NEW_BACKING_WORD_MS"/> long where the line has the room. Returns the new word's
        /// index in the line's (start-ordered) backing words, or -1 when nothing was added.
        /// </summary>
        public static int AddBackingVocal(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double time, string text = NEW_WORD_TEXT)
        {
            var line = hitObject.Line;
            string clean = BackingVocals.CleanText(text);

            if (clean.Length == 0 || clean.Contains(' ') || line.EndTime <= line.StartTime)
                return -1;

            var words = line.BackingVocals;
            double start = time >= line.StartTime && time < line.EndTime
                ? time
                : words.Count > 0 ? words[^1].EndTime : line.StartTime;

            start = Math.Clamp(start, line.StartTime, Math.Max(line.StartTime, line.EndTime - BackingVocals.MIN_SPAN_MS));

            // Inside a subdivided word it is a word of its own, listed after all of that word's
            // pieces and drawn on a track of its own (backlog 460).
            double end = Math.Min(line.EndTime, start + NEW_BACKING_WORD_MS);

            // Placed AFTER any word that starts at the same moment (Fit's ordering is stable), so it
            // is the last of them, and found there again by its start.
            var fitted = BackingVocals.Fit(words.Append(new BackingVocal(clean, start, end)).ToArray(), line.StartTime, line.EndTime);
            int index = -1;

            for (int i = 0; i < fitted.Count; i++)
            {
                if (fitted[i].StartTime == start && fitted[i].Text == clean)
                    index = i;
            }

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, withBacking(line, fitted));
            editorBeatmap.EndChange();
            return index;
        }

        /// <summary>Removes backing word <paramref name="index"/>.</summary>
        public static void RemoveBackingVocal(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index)
            => RemoveBackingVocals(editorBeatmap, hitObject, new[] { index });

        /// <summary>Removes the backing words at <paramref name="indices"/>, as one undo step.</summary>
        public static void RemoveBackingVocals(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IEnumerable<int> indices)
        {
            var line = hitObject.Line;
            var gone = BackingVocals.ExpandRuns(line.BackingVocals, indices).ToHashSet();

            if (gone.Count == 0)
                return;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, withBacking(line, line.BackingVocals.Where((_, i) => !gone.Contains(i)).ToArray()));
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// Moves the backing words at <paramref name="indices"/> of <paramref name="original"/> (the
        /// line's words when a group drag began) RIGIDLY by <paramref name="delta"/>: every one by the
        /// same distance, the distance held back so none leaves the line. The words outside the group
        /// stay as they were in <paramref name="original"/>, and the group may pass them, which reorders
        /// the list (backlog 460). Computed from <paramref name="original"/> every time, so a drag can
        /// pass back and forth without the indices it holds going stale. Returns where each of the
        /// group's entries went, in the order of <paramref name="indices"/> (empty when nothing moved).
        /// </summary>
        public static int[] MoveBackingVocals(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IReadOnlyList<BackingVocal> original,
                                              IReadOnlyList<int> indices, double delta)
        {
            var line = hitObject.Line;

            if (indices.Count == 0 || indices.Any(i => i < 0 || i >= original.Count))
                return Array.Empty<int>();

            var words = original.ToArray();
            double low = double.NegativeInfinity, high = double.PositiveInfinity;

            foreach (int i in indices)
            {
                double length = Math.Max(BackingVocals.MIN_SPAN_MS, original[i].EndTime - original[i].StartTime);
                double ceiling = line.EndTime - Math.Min(length, line.EndTime - line.StartTime);

                low = Math.Max(low, line.StartTime - original[i].StartTime);
                high = Math.Min(high, ceiling - original[i].StartTime);
            }

            double applied = Math.Clamp(delta, Math.Min(low, 0), Math.Max(high, 0));

            foreach (int i in indices)
            {
                double start = original[i].StartTime + applied;
                words[i] = original[i] with { StartTime = start, EndTime = Math.Min(line.EndTime, start + Math.Max(0, original[i].EndTime - original[i].StartTime)) };
            }

            int[] positions = commitBacking(editorBeatmap, hitObject, words);
            return indices.Select(i => movedTo(positions, i)).ToArray();
        }

        /// <summary>
        /// Moves one edge of each of the backing words at <paramref name="indices"/> of <paramref name="original"/> by the same
        /// <paramref name="delta"/> (<see cref="EditUnitGroup"/>'s resize for the backing track), measured from the drag's start
        /// as <see cref="MoveBackingVocals"/> is. The distance is held back so that every word keeps
        /// <see cref="BackingVocals.MIN_SPAN_MS"/>, stays in the line and does not pass its own dividers. Returns where each of
        /// the group's entries went, in the order of <paramref name="indices"/> (empty when nothing can move).
        /// </summary>
        public static int[] ResizeBackingVocals(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IReadOnlyList<BackingVocal> original,
                                                IReadOnlyList<int> indices, double delta, bool end)
        {
            var line = hitObject.Line;

            if (indices.Count == 0 || indices.Any(i => i < 0 || i >= original.Count))
                return Array.Empty<int>();

            // The piece whose edge is the word's.
            int[] pieces = indices.Select(i => end ? BackingVocals.RunEnd(original, i) : BackingVocals.RunStart(original, i)).Distinct().ToArray();
            double low = double.NegativeInfinity, high = double.PositiveInfinity;

            foreach (int i in pieces)
            {
                low = Math.Max(low, end ? original[i].StartTime + BackingVocals.MIN_SPAN_MS - original[i].EndTime : line.StartTime - original[i].StartTime);
                high = Math.Min(high, end ? line.EndTime - original[i].EndTime : original[i].EndTime - BackingVocals.MIN_SPAN_MS - original[i].StartTime);
            }

            // An imported word may be shorter than one can be made.
            if (low > high)
                return Array.Empty<int>();

            double applied = Math.Clamp(delta, low, high);
            var words = original.ToArray();

            foreach (int i in pieces)
                words[i] = end ? original[i] with { EndTime = original[i].EndTime + applied } : original[i] with { StartTime = original[i].StartTime + applied };

            int[] positions = commitBacking(editorBeatmap, hitObject, words);
            return indices.Select(i => movedTo(positions, i)).ToArray();
        }

        /// <summary>
        /// Moves the edge two touching backing words share, the end of <paramref name="left"/> and the start of
        /// <paramref name="right"/> (<see cref="SetSharedUnitBoundary"/> for the backing track). Returns where the two went.
        /// </summary>
        public static (int Left, int Right) SetSharedBackingBoundary(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int left, int right, double time)
        {
            var words = hitObject.Line.BackingVocals.ToArray();

            if (left < 0 || right < 0 || left >= words.Length || right >= words.Length)
                return (left, right);

            int leftEnd = BackingVocals.RunEnd(words, left), rightStart = BackingVocals.RunStart(words, right);
            double low = words[leftEnd].StartTime + BackingVocals.MIN_SPAN_MS;
            double high = words[rightStart].EndTime - BackingVocals.MIN_SPAN_MS;

            if (low > high)
                return (left, right);

            double boundary = Math.Clamp(time, low, high);
            words[leftEnd] = words[leftEnd] with { EndTime = boundary };
            words[rightStart] = words[rightStart] with { StartTime = boundary };

            int[] positions = commitBacking(editorBeatmap, hitObject, words);
            return (movedTo(positions, left), movedTo(positions, right));
        }

        /// <summary>
        /// Joins two backing words into one (<see cref="MergeWords"/> for the backing track): where the second began becomes a
        /// subdivision, which the first is held until, and the pieces keep their anchors. Returns the joined word's index, or
        /// -1 when there are no two such words or the first still sounds when the second begins.
        /// </summary>
        public static int MergeBackingVocals(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int left, int right)
        {
            var words = hitObject.Line.BackingVocals;

            if (left < 0 || right < 0 || left >= words.Count || right >= words.Count)
                return -1;

            int leftStart = BackingVocals.RunStart(words, left), leftEnd = BackingVocals.RunEnd(words, left);
            int rightStart = BackingVocals.RunStart(words, right), rightEnd = BackingVocals.RunEnd(words, right);

            if (leftEnd >= rightStart || words[leftEnd].EndTime > words[rightStart].StartTime)
                return -1;

            // A word sung over the two is listed after both, as over any subdivided word.
            var merged = new List<BackingVocal>(words.Count);

            for (int i = 0; i <= leftEnd; i++)
                merged.Add(i == leftEnd ? words[i] with { EndTime = words[rightStart].StartTime } : words[i]);

            for (int i = rightStart; i <= rightEnd; i++)
                merged.Add(words[i] with { Joined = true });

            merged.AddRange(words.Where((_, i) => i > leftEnd && (i < rightStart || i > rightEnd)));

            return movedTo(commitBacking(editorBeatmap, hitObject, merged), leftStart);
        }

        /// <summary>
        /// Copies the backing words at <paramref name="indices"/>: each word whole (text, span, placed
        /// anchor) timed from the FIRST one's start, and that start's own offset into its line, so a
        /// paste can put the run down at the same place in another line. Null for no word.
        /// </summary>
        public static LyricTimingClipboard.BackingTimingsPayload? CopyBackingVocals(TypeBeatHitObject hitObject, IEnumerable<int> indices)
        {
            var line = hitObject.Line;
            var picked = BackingVocals.ExpandRuns(line.BackingVocals, indices).Select(i => line.BackingVocals[i]).ToList();

            if (picked.Count == 0)
                return null;

            double first = picked[0].StartTime;

            return new LyricTimingClipboard.BackingTimingsPayload
            {
                LineOffset = first - line.StartTime,
                Words = picked.Select(w => new LyricTimingClipboard.BackingSpan
                {
                    Text = w.Text,
                    Start = w.StartTime - first,
                    End = w.EndTime - first,
                    Anchor = w.Anchor,
                    Joined = w.Joined,
                }).ToList(),
            };
        }

        /// <summary>
        /// Pastes copied backing words into <paramref name="hitObject"/>'s line, beside the ones it has:
        /// the run starts at <paramref name="playhead"/> when that is inside the line, else at the
        /// offset into the line it was copied from, and keeps its spacing, lengths and placed anchors.
        /// A word that would START past the line's end does not fit, and then nothing is pasted (null);
        /// otherwise the pasted words' indices among the line's backing words, ascending.
        /// </summary>
        public static int[]? PasteBackingVocals(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double playhead, LyricTimingClipboard.BackingTimingsPayload payload)
        {
            var line = hitObject.Line;
            var copied = payload.Words.Select(w => (Word: w, Text: BackingVocals.CleanText(w.Text))).Where(w => w.Text.Length > 0).ToList();

            if (copied.Count == 0)
                return Array.Empty<int>();

            double origin = playhead >= line.StartTime && playhead < line.EndTime ? playhead : line.StartTime + payload.LineOffset;

            var pasted = copied.Select(c => new BackingVocal(c.Text, origin + c.Word.Start, origin + Math.Max(c.Word.Start, c.Word.End),
                c.Word.Anchor is double anchor ? BackingVocals.RoundAnchor(anchor) : null, c.Word.Joined)).ToArray();

            if (pasted.Any(w => w.StartTime < line.StartTime || w.StartTime >= line.EndTime))
                return null;

            // The pasted words go AFTER any already there at the same moment (Fit is stable), so each
            // is found again as the last word with its own text and start.
            var fitted = BackingVocals.Fit(line.BackingVocals.Concat(pasted).ToArray(), line.StartTime, line.EndTime);
            var at = new List<int>();

            foreach (var word in pasted)
            {
                for (int i = fitted.Count - 1; i >= 0; i--)
                {
                    if (fitted[i].Text == word.Text && fitted[i].StartTime == word.StartTime && !at.Contains(i))
                    {
                        at.Add(i);
                        break;
                    }
                }
            }

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, withBacking(line, fitted));
            editorBeatmap.EndChange();

            return at.OrderBy(i => i).ToArray();
        }

        /// <summary>
        /// The backing vocals of a line as the text the editor shows: the words joined by single spaces, a subdivided word's
        /// pieces by '|', and a mark in a word escaped where it would not read back as part of it.
        /// </summary>
        public static string BackingVocalText(LyricLine line) => LyricEscapes.Escape(BackingVocals.SpellOut(line.BackingVocals));

        /// <summary>
        /// How the line list shows a line's backing vocals: in round brackets after its text
        /// (" (yeah yeah)"), or nothing at all for a line without any.
        /// </summary>
        public static string BackingSuffix(LyricLine line) => line.BackingVocals.Count == 0 ? string.Empty : $" ({BackingVocalText(line)})";

        /// <summary>
        /// Splits a line row's edited text back into the line's own text and its backing vocals: a
        /// trailing round-bracketed group is the backing text (an import's convention, so typing
        /// "(oh oh)" after a line gives it backing vocals). Backing is null when the edit says nothing
        /// about them, and empty when it removed them (the line had some and no group is left).
        ///
        /// <para>A bracket is also a literal lyric mark (backlog 255), so a line whose own text ends in
        /// one and has no backing vocals keeps that group as its text; and a group with nothing in
        /// front of it is the line itself, not a backing part.</para>
        ///
        /// <para>Words written BEHIND the brackets a row showed go on with the line's own text: the last
        /// group stays the backing text while there are more groups than the line's own text has. Wide
        /// brackets count as round ones (<see cref="BackingVocals.RoundBrackets"/>).</para>
        /// </summary>
        /// <param name="text">The row's committed text, its escapes already read.</param>
        /// <param name="lineText">The line's own text as the row shows it (its pipe form), without the backing suffix, its escapes read too.</param>
        /// <param name="lineHasBacking">Whether the line has backing vocals now (so the row showed them).</param>
        public static (string Main, string? Backing) SplitBackingSuffix(string text, string lineText, bool lineHasBacking)
        {
            string trimmed = text.TrimEnd();
            string? unchanged = lineHasBacking ? string.Empty : null;

            if (trimmed == lineText.TrimEnd())
                return (text, unchanged);

            // One character for one, so the places in it are the places in the text.
            string round = BackingVocals.RoundBrackets(trimmed);
            string roundLine = BackingVocals.RoundBrackets(lineText.TrimEnd());

            if (!round.EndsWith(')'))
            {
                var groups = bracketGroups(round);

                if (!lineHasBacking || groups.Count <= bracketGroups(roundLine).Count)
                    return (text, unchanged);

                var (from, to) = groups[^1];
                string before = trimmed[..from].TrimEnd(), after = trimmed[(to + 1)..];

                if (before.Length == 0)
                    return (text, unchanged);

                // A mark written straight after the bracket belongs to the word before it.
                bool attached = !char.IsWhiteSpace(after[0]) && !char.IsLetterOrDigit(after[0]);
                return (before + (attached ? string.Empty : " ") + after.TrimStart(), round[(from + 1)..to]);
            }

            int depth = 0;
            int open = -1;

            for (int i = round.Length - 1; i >= 0; i--)
            {
                if (round[i] == ')')
                    depth++;
                else if (round[i] == '(' && --depth == 0)
                {
                    open = i;
                    break;
                }
            }

            if (open <= 0 || trimmed[..open].Trim().Length == 0)
                return (text, unchanged);

            if (!lineHasBacking && roundLine.EndsWith(')'))
                return (text, null);

            return (trimmed[..open].TrimEnd(), round[(open + 1)..^1]);
        }

        /// <summary>The outermost round bracketed groups of a text, in order: where each opens and closes.</summary>
        private static List<(int Open, int Close)> bracketGroups(string text)
        {
            var groups = new List<(int, int)>();
            int depth = 0, open = 0;

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '(' && depth++ == 0)
                    open = i;
                else if (text[i] == ')' && depth > 0 && --depth == 0)
                    groups.Add((open, i));
            }

            return groups;
        }

        /// <summary>
        /// Where the backing word whose first piece is <paramref name="head"/> may start, moved whole:
        /// inside the line, with its last piece starting inside it too. The other words are no walls
        /// (backlog 460): passing one reorders them.
        /// </summary>
        private static (double Floor, double Ceiling) backingStartRange(LyricLine line, int head)
        {
            var words = line.BackingVocals;
            int tail = BackingVocals.RunEnd(words, head);
            return (line.StartTime, Math.Max(line.StartTime, line.EndTime - (words[tail].StartTime - words[head].StartTime)));
        }

        /// <summary>Where entry <paramref name="index"/> of an edit's list went (its <see cref="commitBacking"/> positions), or the index itself when it was dropped.</summary>
        private static int movedTo(int[] positions, int index) => index < positions.Length && positions[index] >= 0 ? positions[index] : index;

        /// <summary>
        /// A word's pieces spelled anew over the span it already has: pieces that still exist keep their
        /// starts and anchors, the last one reaching the word's end, and pieces beyond the old count
        /// share out what the last old piece covered by their letters.
        /// </summary>
        private static IEnumerable<BackingVocal> respell(IReadOnlyList<BackingVocal> words, int head, int tail, string[] pieces)
        {
            int kept = Math.Min(tail - head + 1, pieces.Length);
            double end = words[tail].EndTime;
            double[] starts = new double[pieces.Length + 1];

            for (int i = 0; i < kept; i++)
                starts[i] = words[head + i].StartTime;

            int sharing = pieces.Skip(kept - 1).Sum(p => p.Length);

            for (int i = kept; i < pieces.Length; i++)
                starts[i] = starts[i - 1] + (end - starts[kept - 1]) * pieces[i - 1].Length / sharing;

            starts[pieces.Length] = end;

            for (int i = 0; i < pieces.Length; i++)
            {
                yield return new BackingVocal(pieces[i], starts[i], starts[i + 1], i < kept ? words[head + i].Anchor : null, i > 0);
            }
        }

        /// <summary>
        /// Commits <paramref name="words"/> as the line's backing words, fitted into the line and put in
        /// order (see <see cref="BackingVocals.Fit(IReadOnlyList{BackingVocal}?, double, double, out int[])"/>),
        /// and returns where each given entry went, so an edit that reordered the words can follow its own.
        /// </summary>
        private static int[] commitBacking(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IReadOnlyList<BackingVocal> words)
        {
            var line = hitObject.Line;
            var fitted = BackingVocals.Fit(words, line.StartTime, line.EndTime, out int[] positions);

            if (fitted.SequenceEqual(line.BackingVocals))
                return positions;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, withBacking(line, fitted));
            editorBeatmap.EndChange();
            return positions;
        }

        private static void replaceBacking(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index, BackingVocal word)
        {
            var words = hitObject.Line.BackingVocals.ToArray();
            words[index] = word;

            commitBacking(editorBeatmap, hitObject, words);
        }

        private static LyricLine withBacking(LyricLine line, IReadOnlyList<BackingVocal> words) => BackingVocals.With(line, words);
    }
}
