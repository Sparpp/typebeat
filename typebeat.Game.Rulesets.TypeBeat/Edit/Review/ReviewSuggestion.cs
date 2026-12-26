// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Timing;
using static typebeat.Game.Rulesets.TypeBeat.Edit.TypeBeatEditorOperations;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Does what a flag suggests to a throwaway copy of the map, with the operations the mapper's own edit would use. Of what
    /// a flag says in words, it reads the sentences <see cref="ReviewChangeConverter"/> writes. An operation that stops short
    /// of what was asked counts as refused.
    /// </summary>
    public sealed class ReviewSuggestion
    {
        // A word as it is named at the start of a sentence, which flags sent by older versions do not quote.
        private const string named = @"^(?:""(?<word>.+)""|(?<word>.+?))";
        private const string nth = @"(?:(?<n>\d+)(?:st|nd|rd|th) )?";
        private const string at = @"(?<at>[\d:]+)$";
        private const string span = @"from (?<from>[\d:]+) to (?<to>[\d:]+)$";

        private static readonly Regex shared_edge = sentence(named + @" should end and (?:""(?<next>.+)""|(?<next>.+?)) should start at " + at);
        private static readonly Regex word_end = sentence(named + " should end at " + at);
        private static readonly Regex cut_at = sentence(named + @"'s (?<n>\d+)(?:st|nd|rd|th) cut should be at " + at);
        private static readonly Regex split_as = sentence(named + @" should be split as ""(?<text>.+)""$");
        private static readonly Regex pieces = sentence(named + @" should have (?<n>\d+) pieces?$");
        private static readonly Regex span_added = sentence(named + " should (?:have a pause|be (?<hold>held)) " + span);
        private static readonly Regex span_moved = sentence(named + "'s " + nth + "(?:pause|(?<hold>hold)) should be " + span);
        private static readonly Regex span_removed = sentence(named + " should (?:have no pause|not be (?<hold>held))(?: " + span + "|$)");
        private static readonly Regex ticks_at = sentence(named + "'s " + nth + "hold should have ticks at (?<times>.+)$");
        // Not with more sentences after it, which a reviewer added.
        private static readonly Regex should_read = sentence(@"^Should read ""(?<text>(?:(?!""\. ).)+)""$");
        private static readonly Regex remove_word = sentence("^Remove this word$");
        private static readonly Regex remove_lines = sentence("^Remove (?:this line|these lines)$");
        private static readonly Regex add_words = sentence(@"^Add ""(?<text>.+)"" (?<side>after|before) ""(?<word>.+)""$");
        private static readonly Regex add_line = sentence(@"^Add a line (?:after|before) this one at (?<at>[\d:]+): ""(?<text>.+)""$");
        private static readonly Regex split_line = sentence(@"^Split after "".+"": ""(?<text>.+)""$");
        private static readonly Regex join_lines = sentence(@"^Join into one line: ""(?<text>.+)""$");
        private static readonly Regex move_lines = sentence(@"^Move (?:this line|these lines) (?<ms>[0-9]+) ms (?<way>later|earlier)$");
        private static readonly Regex line_end = sentence("^End of the line should be at " + at);
        private static readonly Regex snap_lines = sentence(@"^Snap (?:this line|these lines) to 1/(?<n>\d+)$");
        private static readonly Regex backing_text = sentence(@"^Backing vocals should read ""(?<text>.+)""$");
        private static readonly Regex no_backing = sentence("^There should be no backing vocals here$");

        private readonly APIMapReviewFlag flag;
        private readonly EditorBeatmap map;

        /// <summary>The flagged lines, or the flagged word's.</summary>
        private readonly TypeBeatHitObject[] lines;

        private readonly int unitIndex;
        private readonly int boundaryIndex;

        private TypeBeatHitObject line => lines[0];

        private ReviewSuggestion(APIMapReviewFlag flag, ResolvedAnchor anchor, EditorBeatmap map)
        {
            this.flag = flag;
            this.map = map;

            lines = OrderedLines(map).Skip(anchor.LineIndex).Take(anchor.LineCount).ToArray();
            unitIndex = anchor.UnitIndex;
            boundaryIndex = anchor.BoundaryIndex;
        }

        /// <summary>
        /// The map's lines in the editor's order with what the flag suggests done to them, or null when it suggests nothing
        /// that can be shown, its place is gone, or the map already is that way. A line nothing was done to is the map's own.
        /// </summary>
        public static IReadOnlyList<LyricLine>? LinesOf(APIMapReviewFlag flag, ResolvedAnchor anchor, EditorBeatmap editorBeatmap)
        {
            var current = OrderedLines(editorBeatmap);

            if (!isThere(flag, anchor, current) || (flag.TargetMs is double target && !double.IsFinite(target)))
                return null;

            var scratch = new EditorBeatmap(new Beatmap
            {
                BeatmapInfo = editorBeatmap.BeatmapInfo,
                ControlPointInfo = editorBeatmap.ControlPointInfo,
                HitObjects = current.Select((h, i) => new TypeBeatHitObject { StartTime = h.StartTime, LineIndex = i, Line = h.Line, Granularity = h.Granularity }).ToList<HitObject>(),
            });

            SetTrackLengthSource(scratch, () => TrackLengthOf(editorBeatmap));

            if (!new ReviewSuggestion(flag, anchor, scratch).apply())
                return null;

            var suggested = OrderedLines(scratch).Select(h => h.Line).ToArray();
            return suggested.Length == current.Count && suggested.Zip(current).All(l => isSame(l.First, l.Second.Line)) ? null : suggested;
        }

        /// <summary>What the flag suggests, to see and hear against the map as it is, or null when <see cref="LinesOf"/> is.</summary>
        public static VersionPreview? PreviewOf(APIMapReviewFlag flag, ResolvedAnchor anchor, EditorBeatmap editorBeatmap)
        {
            if (LinesOf(flag, anchor, editorBeatmap) is not IReadOnlyList<LyricLine> suggested)
                return null;

            var current = OrderedLines(editorBeatmap).Select(h => h.Line).ToArray();

            // Only words that would be cut elsewhere say where, as on the others the marks read as part of what is asked for.
            var cuts = current.SelectMany(l => l.Units).ToLookup(cutText);
            var recut = suggested.SelectMany(l => l.Units).GroupBy(cutText).Where(g => g.Count() > cuts[g.Key].Count()).Select(g => g.First().Text).ToHashSet();

            var before = current.Select(l => previewOf(l, recut)).ToArray();
            var after = suggested.Select(l => previewOf(l, recut)).ToArray();
            var changed = VersionPreviewComparison.ChangedLines(before, after);

            // The place it opens at: the flagged lines as they are now, and the lines there would be.
            var place = new APIMapReviewFlag
            {
                LineIndex = anchor.LineIndex,
                LineCount = anchor.LineCount,
                AnchorMs = before[anchor.LineIndex].StartTime,
                NewerMs = after.FirstOrDefault(changed.Contains)?.StartTime,
                TargetMs = after.LastOrDefault(changed.Contains)?.StartTime,
            };

            var change = new VersionChange(null, ReviewFlagText.Place(flag), ReviewFlagText.Describe(flag), place);
            return new VersionPreview(null, null, new[] { new VersionPreviewItem(change, editorBeatmap.BeatmapInfo.DifficultyName, before, after) }, false);
        }

        private static string cutText(TimedUnit unit) => string.Join(MapReviewWire.SPLIT_CUT, SyllableSegments.SegmentTexts(unit.Text, SyllableSegments.SplitsFor(unit)));

        /// <summary>A line with where the letters of <paramref name="recut"/> are cut, and escaped marks as the line box shows them.</summary>
        private static VersionPreviewLine previewOf(LyricLine line, IReadOnlySet<string> recut)
        {
            var shown = TypeBeatReviewChangeConverter.PreviewOf(line);

            return shown with
            {
                Words = shown.Words.Select((word, i) => word.Backing
                    ? word
                    : word with
                    {
                        Text = LyricEscapes.Escape(recut.Contains(word.Text) ? cutText(line.Units[i]) : word.Text),
                    }).ToArray(),
            };
        }

        /// <summary>
        /// Whether the flagged thing itself is still in the map. The resolver also gives whatever now stands where it was,
        /// which, when the thing was removed, is a neighbour the flag says nothing about.
        /// </summary>
        private static bool isThere(APIMapReviewFlag flag, ResolvedAnchor anchor, IReadOnlyList<TypeBeatHitObject> current)
        {
            if (!anchor.IsPlaced || anchor.LineCount < 1 || anchor.LineIndex + anchor.LineCount > current.Count)
                return false;

            var units = current[anchor.LineIndex].Line.Units;

            if (anchor.UnitIndex >= units.Count)
                return false;

            // The flagged line still stands there with another text, and this is only the next one that reads as it did.
            if (anchor.State == ReviewAnchorState.Moved && flag.LineIndex is int index && index < current.Count && index != anchor.LineIndex
                && (flag.WordStartMs ?? flag.AnchorMs) is double time
                && current[index].StartTime <= time + ReviewAnchorResolver.OVERLAP_MS && current[index].Line.EndTime > time
                && Math.Abs((anchor.UnitIndex < 0 ? current[anchor.LineIndex].StartTime : units[anchor.UnitIndex].StartTime) - time) > ReviewAnchorResolver.OVERLAP_MS)
                return false;

            return anchor.State != ReviewAnchorState.Changed
                   || (anchor.LineIndex == flag.LineIndex
                       && (anchor.UnitIndex < 0 || (units[anchor.UnitIndex].StartTime < flag.WordEndMs && units[anchor.UnitIndex].EndTime > flag.WordStartMs)));
        }

        private static bool isSame(LyricLine a, LyricLine b)
        {
            if (ReferenceEquals(a, b))
                return true;

            return a.RawText == b.RawText && a.Units.Count == b.Units.Count && a.Units.Zip(b.Units).All(u => IsSame(u.First, u.Second))
                   && BackingVocals.SpellOut(a.BackingVocals) == BackingVocals.SpellOut(b.BackingVocals) && allNear(timesOf(a), timesOf(b));
        }

        /// <summary>Whether two words read the same, are cut the same and have all the same times.</summary>
        public static bool IsSame(TimedUnit a, TimedUnit b)
            => a.Text == b.Text && cutsOf(a).SequenceEqual(cutsOf(b)) && allNear(timesOf(a), timesOf(b));

        private static bool allNear(IEnumerable<double> a, IEnumerable<double> b)
        {
            double[] times = a.ToArray();
            double[] others = b.ToArray();

            return times.Length == others.Length && times.Zip(others).All(t => near(t.First, t.Second));
        }

        private static IEnumerable<int> cutsOf(TimedUnit unit)
            => SyllableSegments.SplitsFor(unit).Append(-1).Concat(unit.Pauses.Select(p => p.SplitChar)).Append(-1).Concat(unit.Objects.Holds.Select(h => h.Char));

        private static IEnumerable<double> timesOf(LyricLine line)
            => new[] { line.StartTime, line.SingEndTime, line.EndTime }.Concat(line.BackingVocals.SelectMany(b => new[] { b.StartTime, b.EndTime }));

        private static IEnumerable<double> timesOf(TimedUnit unit)
            => new[] { unit.StartTime, unit.EndTime }.Concat(unit.SyllableBoundaries)
                                                     .Concat(unit.Pauses.SelectMany(p => new[] { p.StartTime, p.EndTime }))
                                                     .Concat(unit.Objects.Holds.SelectMany(h => HoldTicks.UsableTicks(h).Prepend(h.EndTime).Prepend(h.StartTime)));

        /// <summary>Does what the flag suggests. False when it suggests nothing, or it can't be done just as it says.</summary>
        private bool apply()
        {
            if (flag.Text?.Trim() is string text && applyText(LyricEscapes.Parse(text)) is bool done)
                return done;

            if (flag.TargetMs is double target)
            {
                if (unitIndex >= 0)
                    return retime(unitIndex, ReviewFlags.PartOf(flag), boundaryIndex, target);

                if (lines.Length > 1)
                    return shiftLines(target - line.Line.StartTime);

                // One line's time is its start handle's, which leaves the words where they are.
                SetLineStart(map, line, target);
                return near(line.Line.StartTime, target);
            }

            if (unitIndex < 0)
                return false;

            if (flag.TargetSplit is string split)
                return splitAs(unitIndex, split);

            return flag.TargetCount is int count && cutInto(unitIndex, count);
        }

        /// <summary>Does what a sentence of the game's says, or returns null for any other text.</summary>
        private bool? applyText(string text)
        {
            bool onWord = unitIndex >= 0;
            bool oneLine = !onWord && lines.Length == 1;

            if (should_read.Match(text) is { Success: true } read)
                return onWord ? readWord(read.Groups["text"].Value) : oneLine && readLine(read.Groups["text"].Value);

            if (onWord && remove_word.IsMatch(text))
                return isFlaggedWord() && RemoveWord(map, line, unitIndex);

            return applyToSpan(text) ?? applyToWord(text) ?? (onWord ? null : applyToLines(text));
        }

        private bool? applyToWord(string text)
        {
            if (shared_edge.Match(text) is { Success: true } shared)
            {
                if (wordIn(shared) is not int left || !timeIn(shared, "at", out double edge) || left + 1 >= line.Line.Units.Count || line.Line.Units[left + 1].Text != shared.Groups["next"].Value)
                    return false;

                SetSharedUnitBoundary(map, line, left, edge);
                return near(line.Line.Units[left].EndTime, edge) && near(line.Line.Units[left + 1].StartTime, edge);
            }

            // About no word of the line, these two are a comment on the time the flag has.
            if (word_end.Match(text) is { Success: true } end)
                return wordIn(end) is int ending ? timeIn(end, "at", out double endAt) && retime(ending, ReviewFlagPart.End, -1, endAt) : null;

            if (cut_at.Match(text) is { Success: true } cut)
                return wordIn(cut) is int divided ? timeIn(cut, "at", out double cutAt) && retime(divided, ReviewFlagPart.Boundary, numberIn(cut) - 1, cutAt) : null;

            if (split_as.Match(text) is { Success: true } split)
                return wordIn(split) is int whole && splitAs(whole, split.Groups["text"].Value);

            if (pieces.Match(text) is { Success: true } count)
                return wordIn(count) is int word && cutInto(word, numberIn(count));

            return null;
        }

        private bool applyToLines(string text)
        {
            if (remove_lines.IsMatch(text))
            {
                // The next line with the same text is found in place of one that is gone.
                if (flag.AnchorMs is not double was || Math.Abs(line.Line.StartTime - was) > ReviewAnchorResolver.OVERLAP_MS)
                    return false;

                // shortcut: a flag has only its first line's text, so if a later one is gone the line after them counts as flagged, until flags store every line's.
                DeleteLines(map, lines);
                return true;
            }

            if (move_lines.Match(text) is { Success: true } move)
            {
                double ms = double.Parse(move.Groups["ms"].Value, CultureInfo.InvariantCulture);

                // Nothing after the last line stops it, and a time too large to draw closes the editor.
                if (ms > ReviewFlagDetail.MAX_TIME_MS)
                    return false;

                return shiftLines(flag.TargetMs - line.Line.StartTime ?? (move.Groups["way"].Value == "later" ? ms : -ms));
            }

            if (line_end.Match(text) is { Success: true } end)
            {
                if (!timeIn(end, "at", out double endAt))
                    return false;

                SetSingEnd(map, lines[^1], endAt);
                return near(lines[^1].Line.SingEndTime, endAt);
            }

            if (add_words.Match(text) is { Success: true } words)
                return lines.Length == 1 && addWords(words.Groups["text"].Value, words.Groups["word"].Value, words.Groups["side"].Value == "after");

            if (add_line.Match(text) is { Success: true } added)
                return timeIn(added, "at", out double start) && addLine(start, added.Groups["text"].Value);

            if (split_line.Match(text) is { Success: true } split)
                return lines.Length == 1 && splitLine(textsIn(split));

            if (join_lines.Match(text) is { Success: true } join)
            {
                if (lines.Length < 2 || string.Join(' ', lines.Select(l => l.Line.RawText)) != join.Groups["text"].Value)
                    return false;

                for (int i = 1; i < lines.Length; i++)
                    MergeWithNext(map, line);

                return true;
            }

            if (snap_lines.Match(text) is { Success: true } snap)
            {
                int fraction = numberIn(snap);

                // The options TimingMenuItems.NoteFraction writes.
                if (fraction is not (1 or 2) && (fraction < 4 || fraction % 4 != 0))
                    return false;

                int grid = fraction < 4 ? -4 / fraction : fraction / 4;
                return QuantizeLines(map, lines, time => EditorTimingSettings.SnapTo(time, map.ControlPointInfo, grid));
            }

            if (backing_text.Match(text) is { Success: true } backing)
            {
                string[] texts = textsIn(backing);
                return texts.Length == lines.Length && lines.Zip(texts).Select(l => SetBackingVocalText(map, l.First, l.Second)).ToArray().Contains(true);
            }

            return no_backing.IsMatch(text) && lines.Select(l => SetBackingVocalText(map, l, null)).ToArray().Contains(true);
        }

        #region Times

        private bool retime(int unit, ReviewFlagPart part, int cut, double target)
        {
            var before = line.Line.Units[unit];

            switch (part)
            {
                case ReviewFlagPart.Start:
                    SetUnitTiming(map, line, unit, target, before.EndTime);
                    return near(line.Line.Units[unit].StartTime, target) && near(line.Line.Units[unit].EndTime, before.EndTime);

                case ReviewFlagPart.End:
                    SetUnitEnd(map, line, unit, before.StartTime, target);
                    return near(line.Line.Units[unit].EndTime, target);

                case ReviewFlagPart.Boundary:
                    SetSyllableBoundary(map, line, unit, cut, target);
                    return cut >= 0 && cut < before.SyllableBoundaries.Count && near(line.Line.Units[unit].SyllableBoundaries[cut], target);

                default:
                    MoveUnit(map, line, unit, target);
                    return near(line.Line.Units[unit].StartTime, target);
            }
        }

        /// <summary>Moves the flagged lines whole. The line before them, and the last of them, end where the next one now starts, as moving a line's start leaves them.</summary>
        private bool shiftLines(double delta)
        {
            var ordered = OrderedLines(map);
            int first = ordered.IndexOf(line);
            var previous = first > 0 ? ordered[first - 1] : null;
            var next = ordered.ElementAtOrDefault(first + lines.Length);

            double start = line.Line.StartTime + delta;
            var moved = lines.Select(l => ShiftLine(l.Line, delta)).ToArray();
            var before = previous == null ? null : ClampedBefore(previous.Line, previous.Granularity, start);
            var last = next == null ? moved[^1] : ClampedBefore(moved[^1], lines[^1].Granularity, next.Line.StartTime);

            if (start < 0 || last == null || (previous != null && before == null))
                return false;

            moved[^1] = last;

            for (int i = 0; i < lines.Length; i++)
                RestoreLine(map, lines[i], moved[i], moved[i].StartTime, lines[i].LineIndex);

            if (before != null)
                RestoreLine(map, previous!, before, before.StartTime, previous!.LineIndex);

            return true;
        }

        #endregion

        #region Text

        private bool readWord(string text)
        {
            if (text == line.Line.Units[unitIndex].Text)
                return false;

            // Only the line box takes marks on held letters, several words, or another script.
            if (!text.Contains(' ') && !text.Contains(HoldTickMarkers.HOLD_MARKER) && !Romaniser.NeedsRomanising(text))
                return setWord(unitIndex, text);

            string[] words = wordsShown();

            if (unitIndex >= words.Length)
                return false;

            words[unitIndex] = text;
            return setLine(words);
        }

        /// <summary>Gives the line another text, in which a word that stays keeps the marks the line box shows on it.</summary>
        private bool readLine(string text)
        {
            string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] before = wordsShown();

            if (before.Length == line.Line.Units.Count)
            {
                var units = words.Select(w => new TimedUnit { Text = w, StartTime = 0, EndTime = 0, Source = TimingSource.Explicit }).ToArray();

                foreach (var run in LyricAlignment.AlignWords(line.Line.Units, units).Where(r => r.Kind == AlignmentKind.Same))
                    words[run.Local] = before[run.Upload];
            }

            return setLine(words);
        }

        private bool addWords(string text, string beside, bool after)
        {
            var words = wordsShown().ToList();
            var units = line.Line.Units;
            string[] added = text.Split(' ');

            // The flag does not say which of several.
            if (words.Count != units.Count || units.Count(u => u.Text == beside) != 1)
                return false;

            int place = units.ToList().FindIndex(u => u.Text == beside) + (after ? 1 : 0);
            var there = after ? units.Skip(place) : units.Take(place).TakeLast(added.Length);

            if (there.Take(added.Length).Select(u => u.Text).SequenceEqual(added))
                return false;

            words.InsertRange(place, added);
            return setLine(words);
        }

        private bool addLine(double start, string text)
        {
            if (OrderedLines(map).Any(l => l.Line.RawText == text && Math.Abs(l.Line.StartTime - start) <= ReviewAnchorResolver.OVERLAP_MS))
                return false;

            // A new line is not read for freestyle marks, which its text is then given with.
            return AddLine(map, start, text) is TypeBeatHitObject added && (added.Line.RawText == text || SetLineText(map, added, text));
        }

        private bool splitLine(string[] texts)
        {
            if (string.Join(' ', texts) != line.Line.RawText)
                return false;

            for (int i = texts.Length - 1; i > 0; i--)
            {
                int first = texts.Take(i).Sum(t => t.Split(' ').Length);

                if (!CanSplitLine(line, first))
                    return false;

                SplitLine(map, line, first);
            }

            return true;
        }

        private bool splitAs(int unit, string split) => ReviewFlagDetail.IsSplitOf(split, line.Line.Units[unit].Text) && setWord(unit, split);

        /// <summary>Cuts a word into <paramref name="count"/> pieces, its letters and its time split evenly.</summary>
        private bool cutInto(int unit, int count)
        {
            var before = line.Line.Units[unit];
            int[] letters = Enumerable.Range(0, before.Text.Length).Where(i => !Typeability.IsPunctuation(before.Text[i])).ToArray();

            if (count < 1 || count > letters.Length || piecesOf(before) == count)
                return false;

            // Cuts that stay keep their times, so all of them go first.
            if (before.SyllableBoundaries.Count > 0 && !setWord(unit, before.Text))
                return false;

            string split = before.Text;

            for (int i = count - 1; i > 0; i--)
                split = split.Insert(letters[(int)Math.Round((double)i * letters.Length / count)], MapReviewWire.SPLIT_CUT.ToString());

            return (count == 1 || setWord(unit, split)) && piecesOf(line.Line.Units[unit]) == count;

            static int piecesOf(TimedUnit unit) => unit.SyllableBoundaries.Count + unit.Pauses.Count + 1;
        }

        private bool setWord(int unit, string text) => SetWordText(map, line, WordSlots(line.Line).ToList().FindIndex(s => s.UnitIndex == unit), text);

        private bool setLine(IEnumerable<string> words)
        {
            bool refused = false;
            var untyped = line.Line.UnromanisedWords.Select(w => w.Original).ToHashSet();

            // A word that can't be typed is not shown, which would read as removed.
            return SetLineText(map, line, string.Join(' ', words), () => refused = true) && !refused && line.Line.UnromanisedWords.All(w => untyped.Contains(w.Original));
        }

        /// <summary>The line's words as its box shows them, with their marks.</summary>
        private string[] wordsShown() => PipeDisplayText(line.Line, OriginalSubdivisionLanguage(map, line.Line)).Split(' ');

        #endregion

        #region Pauses and holds

        private bool? applyToSpan(string text)
        {
            if (span_added.Match(text) is { Success: true } added)
                return wordIn(added) is int unit && spanIn(added, out double from, out double to) && addSpan(unit, isHold(added), from, to);

            if (span_moved.Match(text) is { Success: true } moved)
            {
                return wordIn(moved) is int unit && spanIn(moved, out double from, out double to)
                                                 && nthSpan(moved, unit, isHold(moved)) is int index && setSpan(unit, isHold(moved), index, from, to);
            }

            if (span_removed.Match(text) is { Success: true } removed)
            {
                if (wordIn(removed) is not int unit)
                    return false;

                var spans = spansOf(unit, isHold(removed));
                var gone = Enumerable.Range(0, spans.Length);

                if (removed.Groups["from"].Success)
                {
                    if (!spanIn(removed, out double from, out double to))
                        return false;

                    gone = gone.Where(i => near(spans[i].Start, from) && near(spans[i].End, to));
                }

                int[] indices = gone.Reverse().ToArray();

                foreach (int i in indices)
                {
                    if (isHold(removed))
                        RemoveHold(map, line, unit, i);
                    else
                        RemoveWordPause(map, line, unit, i);
                }

                return indices.Length > 0;
            }

            if (ticks_at.Match(text) is { Success: true } ticks)
                return wordIn(ticks) is int unit && nthSpan(ticks, unit, true) is int hold && setTicks(unit, hold, ticks.Groups["times"].Value.Replace(" and ", ", ", StringComparison.Ordinal).Split(", "));

            return null;

            static bool isHold(Match match) => match.Groups["hold"].Success;
        }

        private bool addSpan(int unit, bool hold, double from, double to)
        {
            if (hold)
            {
                // On the letter a hold started there goes to, as the converter looks for it.
                return AddHold(map, line, unit, null, from - ReviewChangeConverter.TOLERANCE_MS) is WordHold added
                       && setSpan(unit, true, line.Line.Units[unit].Objects.Holds.ToList().FindIndex(h => h.Char == added.Char), from, to);
            }

            // One that starts or ends at a subdivision is that subdivision opened, which it takes the place of.
            int cut = line.Line.Units[unit].SyllableBoundaries.ToList().FindIndex(b => near(b, from) || near(b, to));

            if (cut >= 0)
                return ExtendSubdivisionIntoPause(map, line, unit, cut, from, to) && spansOf(unit, false).Any(p => near(p.Start, from) && near(p.End, to));

            return InsertWordPause(map, line, unit, from) is WordPause pause && setSpan(unit, false, line.Line.Units[unit].Pauses.ToList().IndexOf(pause), from, to);
        }

        private bool setSpan(int unit, bool hold, int index, double from, double to)
        {
            if (index < 0)
                return false;

            // Twice, since each edge stops at where the other one was.
            for (int i = 0; i < 2; i++)
            {
                if (hold)
                {
                    SetHoldStart(map, line, unit, index, from);
                    SetHoldEnd(map, line, unit, index, to);
                }
                else
                {
                    SetWordPauseStart(map, line, unit, index, from);
                    SetWordPauseEnd(map, line, unit, index, to);
                }
            }

            var now = spansOf(unit, hold)[index];
            return near(now.Start, from) && near(now.End, to);
        }

        private bool setTicks(int unit, int hold, string[] times)
        {
            while (RemoveHoldTick(map, line, unit, hold, 0))
            {
            }

            var wanted = new List<double>();

            foreach (string written in times)
            {
                if (!ReviewFlagText.TryParseTime(written, out double time) || AddHoldTickAt(map, line, unit, time) != HoldTickPlacement.Added)
                    return false;

                wanted.Add(time);
            }

            double[] ticks = HoldTicks.UsableTicks(line.Line.Units[unit].Objects.Holds[hold]);
            return ticks.Length == wanted.Count && ticks.Zip(wanted.Order()).All(t => near(t.First, t.Second));
        }

        private (double Start, double End)[] spansOf(int unit, bool hold)
            => hold
                ? line.Line.Units[unit].Objects.Holds.Select(h => (h.StartTime, h.EndTime)).ToArray()
                : line.Line.Units[unit].Pauses.Select(p => (p.StartTime, p.EndTime)).ToArray();

        /// <summary>Which pause or hold a sentence is about: the one it counts to, or the only one.</summary>
        private int? nthSpan(Match match, int unit, bool hold)
        {
            int count = spansOf(unit, hold).Length;

            if (!match.Groups["n"].Success)
                return count == 1 ? 0 : null;

            int n = numberIn(match);
            return n >= 1 && n <= count ? n - 1 : null;
        }

        #endregion

        #region Reading a sentence

        private static Regex sentence(string pattern) => new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline);

        /// <summary>The word a sentence names: the flagged one, or on a line the only one that reads so.</summary>
        private int? wordIn(Match match)
        {
            string text = match.Groups["word"].Value;
            var units = line.Line.Units;

            if (unitIndex >= 0)
                return text == flag.WordText || text == units[unitIndex].Text ? unitIndex : null;

            return lines.Length == 1 && units.Count(u => u.Text == text) == 1 ? units.ToList().FindIndex(u => u.Text == text) : null;
        }

        /// <summary>A written time, or the flag's own where that is the same one before it was rounded.</summary>
        private bool timeIn(Match match, string group, out double time)
        {
            if (!ReviewFlagText.TryParseTime(match.Groups[group].Value, out time))
                return false;

            if (flag.TargetMs is double target && near(target, time))
                time = target;

            return true;
        }

        private bool spanIn(Match match, out double from, out double to)
        {
            to = 0;
            return timeIn(match, "from", out from) && timeIn(match, "to", out to) && from < to;
        }

        private static int numberIn(Match match) => int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;

        private static string[] textsIn(Match match) => match.Groups["text"].Value.Split("\" / \"");

        /// <summary>Whether the word found is not another one that reads the same, in place of the flagged one when that is gone.</summary>
        private bool isFlaggedWord()
            => (flag.LineText is string text && ReviewAnchors.LineTextMatches(line.Line, text))
               || (flag.WordStartMs is double start && near(line.Line.Units[unitIndex].StartTime, start) && line.Line.Units[unitIndex].Text == flag.WordText);

        /// <summary>Whether two times are the same as they are written, to the millisecond.</summary>
        private static bool near(double a, double b) => Math.Abs(a - b) < 1;

        #endregion
    }
}
