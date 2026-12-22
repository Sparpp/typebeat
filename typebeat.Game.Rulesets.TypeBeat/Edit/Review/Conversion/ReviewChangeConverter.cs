// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Storyboards;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// Compares one difficulty's uploaded chart with a reviewer's edited copy of it and writes each difference as a
    /// review flag anchored on the UPLOADED lines, telling the owner what to change so their map matches the copy. Pure.
    /// </summary>
    /// <remarks>
    /// <para>What the reviewer did to many lines in one go is asked for in one flag, on the whole difficulty or on the lines
    /// it was done to, and the copy is compared with the uploaded lines after it (<see cref="ReviewBase"/>), so a word is only
    /// flagged for what was done to it besides. Every other change is a flag of its own, where it is (owner decisions,
    /// 2026-12-21).</para>
    /// <para>Lines and words are paired by <see cref="LyricAlignment"/>. Every timed point of a pair (a line's start and
    /// sung end; a word's start, end and subdivision boundaries) is covered by exactly one flag.</para>
    /// <para>Moves are grouped by the amount most points share (owner decision, 2026-12-13): when at least half of every
    /// timed point in the map moved by the same amount, the whole map is said to move by it once, unless saying which lines
    /// moved takes fewer flags, and only what still differs from the upload moved by that amount is flagged, with the copy's
    /// own (absolute) times as targets. Inside a line the same rule makes one "move this line" flag, shared by neighbouring
    /// lines that moved alike, when that takes fewer flags than saying what moved on it.</para>
    /// <para>Only the words take a line's own move. Its start and sung end, which a group move of its words leaves where
    /// they are, and its backing vocals, which never vote, are unchanged when they stayed where they were or moved with the
    /// line. Whether a flag says early or late is always judged against the upload as the owner sees it.</para>
    /// <para>What an edit carries along needs no flag of its own, since the flag that asks for the edit brings it: a
    /// word's subdivision cuts, rests and holds are compared with the word as its own flag has the owner re-time it (moved
    /// whole, or its edges dragged; <see cref="TypeBeatEditorOperations.Retimed"/>), a line's sung end follows its last
    /// word, and a line whose next line now starts earlier is compared with what moving that start does to it
    /// (<see cref="TypeBeatEditorOperations.ClampedBefore"/>).</para>
    /// </remarks>
    public static class ReviewChangeConverter
    {
        /// <summary>Two times this close are the same time.</summary>
        public const double TOLERANCE_MS = 0.5;

        /// <summary>Ticks past this many are not written out one by one.</summary>
        private const int max_ticks_written = 4;

        /// <summary>
        /// What differs on one difficulty. Both charts are decoded maps of this ruleset; their lines are taken in the
        /// editor's order (<see cref="TypeBeatEditorOperations.OrderedLines(IEnumerable{Rulesets.Objects.HitObject})"/>), which is
        /// the order the anchors count in.
        /// </summary>
        public static ReviewDifficultyChanges Convert(IBeatmap upload, Storyboard? uploadStoryboard, IBeatmap copy, Storyboard? copyStoryboard)
        {
            var pass = new Pass(upload, copy);
            pass.Run();

            return new ReviewDifficultyChanges(pass.Up, pass.Flags, ReviewSettingChange.Between(upload, uploadStoryboard, copy, copyStoryboard).ToArray());
        }

        internal static bool Moved(double delta) => Math.Abs(delta) > TOLERANCE_MS;

        /// <summary>
        /// Early or late for a thing the owner sees at <paramref name="uploadMs"/> and should move to <paramref name="targetMs"/>;
        /// when the two are the same (it only has to come back after a move the same review asks for), as against
        /// <paramref name="movedMs"/>, where that move takes it.
        /// </summary>
        private static ReviewFlagKind kindOf(double uploadMs, double movedMs, double targetMs)
        {
            var kind = ReviewFlagDetail.SuggestKind(uploadMs, targetMs);
            return kind != ReviewFlagKind.Unknown ? kind : ReviewFlagDetail.SuggestKind(movedMs, targetMs);
        }

        private sealed class Pass
        {
            /// <summary>The uploaded lines, which every flag is on.</summary>
            public readonly IReadOnlyList<LyricLine> Up;

            public readonly List<APIMapReviewFlag> Flags = new List<APIMapReviewFlag>();

            // What the copy is compared with: the uploaded lines after what was done to many of them in one go.
            private readonly ReviewBase based;
            private readonly IReadOnlyList<LyricLine> copy;
            private readonly BeatmapMetadata metadata;

            private readonly bool[] removed;
            private readonly bool[] retimed;
            private readonly Dictionary<int, IReadOnlyDictionary<int, int>> uploadedWords = new Dictionary<int, IReadOnlyDictionary<int, int>>();

            private double mapShift;
            private bool originalsAdded;

            public Pass(IBeatmap upload, IBeatmap copy)
            {
                Up = TypeBeatEditorOperations.OrderedLines(upload.HitObjects).Select(h => h.Line).ToArray();
                based = ReviewBase.For(upload, copy);
                this.copy = based.Compared.Copy;
                metadata = copy.Metadata;

                removed = new bool[Up.Count];

                foreach (var match in based.Compared.Matches.Where(m => m.Run.Kind == AlignmentKind.Removed))
                    Array.Fill(removed, true, match.Run.Upload, match.Run.UploadCount);

                retimed = Enumerable.Range(0, Up.Count).Select(i => based.Edits.Any(e => e.Edit is ReviewRetime && e.IsOn(i))).ToArray();
            }

            public void Run()
            {
                var matches = based.Compared.Matches;

                settleMoves();
                flagWholeEdits();

                var moves = runsOf(i => !removed[i], ownMoveOf).ToDictionary(run => run.First, run => run.Count);

                for (int m = 0; m < matches.Count; m++)
                {
                    var run = matches[m].Run;

                    switch (run.Kind)
                    {
                        case AlignmentKind.Removed:
                            lineNote(run.Upload, run.UploadCount, run.UploadCount == 1 ? "Remove this line" : "Remove these lines");
                            break;

                        case AlignmentKind.Added:
                            for (int i = 0; i < run.LocalCount; i++)
                                addedLine(run.Upload, run.Local + i);
                            break;

                        default:
                            if (moves.TryGetValue(run.Upload, out int count))
                                flagMove(matches[m], count);

                            compare(matches[m], m + 1 < matches.Count && matches[m + 1].IsPair ? matches[m + 1] : null);
                            break;
                    }
                }

                var backing = matches.Where(backingMoved).SelectMany(m => Enumerable.Range(m.Run.Upload, m.Run.UploadCount)).ToHashSet();
                flagLines(i => based.Lines[i].BackingVocals.Count > 0, backing.Contains, _ => "Re-time the backing vocals");
            }

            #region Many lines at once

            /// <summary>Finds how far the whole map, and each line of it, moved: whatever takes the fewest flags to say.</summary>
            private void settleMoves()
            {
                int flags = settleLines();
                var points = based.Compared.Matches.SelectMany(m => m.Points).ToArray();

                if (ReviewComparison.Dominant(points) is not { Shift: not 0 } map || map.Count * 2 < points.Length)
                    return;

                mapShift = map.Shift;

                if (settleLines() + 1 > flags)
                {
                    mapShift = 0;
                    settleLines();
                }
            }

            /// <summary>
            /// Finds how far each line moved beyond the whole map's move. From the last line back, since a line is compared with
            /// what moving the next line's start does to it. Returns how many flags the lines then take.
            /// </summary>
            private int settleLines()
            {
                int total = 0;
                ReviewMatch? next = null;

                foreach (var match in based.Compared.Matches.Reverse())
                {
                    if (match.IsPair)
                    {
                        match.OwnShift = 0;
                        int flags = flagsOn(match, next);

                        if (match.WordRuns != null && ReviewComparison.Dominant(match.Points, mapShift) is { Shift: not 0 } own && own.Count * 2 >= match.Points.Count)
                        {
                            match.OwnShift = own.Shift;
                            int moved = flagsOn(match, next) + (next?.OwnShift == own.Shift ? 0 : 1);

                            if (moved < flags)
                                flags = moved;
                            else
                                match.OwnShift = 0;
                        }

                        total += flags;
                    }

                    next = match.IsPair ? match : null;
                }

                return total;
            }

            private int flagsOn(ReviewMatch match, ReviewMatch? next)
            {
                int before = Flags.Count;
                compare(match, next);
                int added = Flags.Count - before;

                Flags.RemoveRange(before, added);
                return added + (backingMoved(match) ? 1 : 0);
            }

            /// <summary>One flag for each thing done to many lines in one go, in the order they were done.</summary>
            private void flagWholeEdits()
            {
                var edits = based.Edits;

                // The last edit that placed every line: a move of the whole map made by hand since adds to an offset, and
                // is part of timing the whole map again.
                int placed = edits.ToList().FindLastIndex(e => e.Edit is ReviewOffset or ReviewQuantize || (e.Edit is ReviewRetime && e.On == null));
                bool shiftSaid = mapShift == 0;

                var grids = new HashSet<int>();
                bool retimeSaid = false;

                for (int i = 0; i < edits.Count; i++)
                {
                    switch (edits[i].Edit)
                    {
                        case ReviewOffset offset:
                            double shift = offset.Ms;

                            if (i == placed)
                            {
                                shift += mapShift;
                                shiftSaid = true;
                            }

                            if (Moved(shift))
                                difficultyNote($"Move the whole map {ReviewChangeText.Shift(shift)}");

                            break;

                        case ReviewQuantize quantize when grids.Add(quantize.Grid):
                            flagLines(_ => true, line => edits.Any(e => e.Edit is ReviewQuantize other && other.Grid == quantize.Grid && e.IsOn(line)),
                                lines => $"Snap {lines} to {TimingMenuItems.NoteFraction(quantize.Grid)}");
                            break;

                        case ReviewRetime when !retimeSaid:
                            flagLines(_ => true, line => retimed[line], lines => $"Re-time {lines}");
                            retimeSaid = true;
                            break;

                        case ReviewReplace replace:
                            string find = ReviewChangeText.Quote(replace.Find);

                            if (replace.WholeWord && !replace.Find.Contains(' '))
                                find = $"the word {find}";

                            difficultyNote(replace.Replacement.Length == 0 ? $"Remove {find} everywhere" : $"Replace {find} with {ReviewChangeText.Quote(replace.Replacement)} everywhere");
                            break;
                    }

                    if (i == placed && edits[i].Edit is ReviewRetime)
                        shiftSaid = true;
                }

                if (!shiftSaid)
                    difficultyNote($"Move the whole map {ReviewChangeText.Shift(mapShift)}");

                flagOriginalsAdded();
                flagGranularity();
            }

            /// <summary>
            /// The original script added to a map that had none, or to most of the lines that had none, is asked for once.
            /// </summary>
            private void flagOriginalsAdded()
            {
                var without = based.Compared.Matches.Where(m => m.IsPair && uploadLinesOf(m).All(l => originalOf(l) == null)).ToArray();
                int added = without.Count(m => copyLinesOf(m).Any(l => originalOf(l) != null));

                originalsAdded = added >= 2 && (added * 2 >= without.Length || based.Lines.All(l => originalOf(l) == null));

                if (originalsAdded)
                    difficultyNote("Add the original script");
            }

            /// <summary>
            /// A map times words or whole lines, never both. The words of a line-timed map are spread over their line by the
            /// loader, so their times are only a change where the copy's are not the same.
            /// </summary>
            private void flagGranularity()
            {
                bool uploadByLine = Enumerable.Range(0, Up.Count).Any(i => !based.TimesWords(i));

                if (!based.CopyTimesWords)
                {
                    if (Up.Count > 0 && !uploadByLine)
                        difficultyNote("Timing should be by whole line, not by word");
                }
                else if (based.Compared.Matches.Any(match => !match.TimesWords && match.Words.Any(pair =>
                         {
                             var from = based.Lines[pair.UploadLine].Units[pair.UploadWord];
                             var to = copy[pair.CopyLine].Units[pair.CopyWord];
                             double shift = mapShift + match.OwnShift;

                             return Moved(to.StartTime - from.StartTime - shift) || Moved(to.EndTime - from.EndTime - shift);
                         })))
                {
                    difficultyNote("Timing should be by word, not by whole line");
                }
            }

            /// <summary>How far a line moved by itself, and whether it was timed again besides; null for no move.</summary>
            private (double Shift, bool Retimed)? ownMoveOf(int line)
                => based.Compared.Matches.FirstOrDefault(m => m.IsPair && m.Run.Upload == line) is { OwnShift: not 0 } match ? (match.OwnShift, retimed[line]) : null;

            /// <summary>The line of <paramref name="match"/>, and as many lines from it on as <paramref name="count"/>, moved by themselves.</summary>
            private void flagMove(ReviewMatch match, int count)
            {
                int first = match.Run.Upload;
                var line = based.Lines[first];
                double from = line.StartTime + mapShift;
                double to = from + match.OwnShift;

                if (!retimed[first])
                {
                    lineFlag(first, count, ReviewFlagDetail.SuggestKind(from, to), to, $"Move {(count == 1 ? "this line" : "these lines")} {ReviewChangeText.Shift(match.OwnShift)}");
                    return;
                }

                // On a line timed again "50 ms later" would be later than times the owner can't see, so only the new time is
                // said: where the first word starts, when the line's start did not move with its words.
                if (Moved(copy[match.Run.Local].StartTime - to) && line.Units.Count > 0)
                    (from, to) = (line.Units[0].StartTime + mapShift, line.Units[0].StartTime + mapShift + match.OwnShift);

                lineFlag(first, count, kindOf(Up[first].StartTime, from, to), to);
            }

            /// <summary>
            /// One flag for each run of neighbouring lines <paramref name="on"/> holds for, or one on the whole difficulty when
            /// it holds for every line that <paramref name="counts"/>.
            /// </summary>
            private void flagLines(Func<int, bool> counts, Func<int, bool> on, Func<string, string> text)
            {
                bool counting(int line) => !removed[line] && counts(line);

                var lines = Enumerable.Range(0, Up.Count).Where(counting).ToArray();

                if (lines.Length > 1 && lines.All(on))
                {
                    difficultyNote(text("the whole map"));
                    return;
                }

                foreach (var (first, count) in runsOf<bool>(counting, line => on(line) ? true : null))
                    lineNote(first, count, text(count == 1 ? "this line" : "these lines"));
            }

            /// <summary>Neighbouring lines that <paramref name="of"/> gives the same for, unless it gives null. Lines that don't count, like ones the copy doesn't have, part no run.</summary>
            private IEnumerable<(int First, int Count)> runsOf<T>(Func<int, bool> counts, Func<int, T?> of)
                where T : struct
            {
                int first = -1;
                int last = -1;
                T? run = null;

                foreach (int line in Enumerable.Range(0, Up.Count).Where(counts))
                {
                    var here = of(line);

                    if (!EqualityComparer<T?>.Default.Equals(run, here))
                    {
                        if (run != null)
                            yield return (first, last - first + 1);

                        first = line;
                    }

                    run = here;
                    last = line;
                }

                if (run != null)
                    yield return (first, last - first + 1);
            }

            #endregion

            #region Pairs of lines

            private IEnumerable<LyricLine> uploadLinesOf(ReviewMatch match) => based.Lines.Skip(match.Run.Upload).Take(match.Run.UploadCount);

            private IEnumerable<LyricLine> copyLinesOf(ReviewMatch match) => copy.Skip(match.Run.Local).Take(match.Run.LocalCount);

            /// <summary>
            /// Whether the first line of a pair gets a flag on its start: a group move of its words leaves it in place, so it is
            /// unchanged when it stayed as well as when it moved with the line.
            /// </summary>
            private bool startFlagged(ReviewMatch match)
            {
                double moved = copy[match.Run.Local].StartTime - based.Lines[match.Run.Upload].StartTime - mapShift;
                return Moved(moved) && Moved(moved - match.OwnShift);
            }

            /// <param name="match">The pair.</param>
            /// <param name="next">The pair right after it on both sides, or null.</param>
            private void compare(ReviewMatch match, ReviewMatch? next)
            {
                var run = match.Run;
                double shift = mapShift + match.OwnShift;

                int firstLine = run.Upload;
                int lastLine = run.Upload + run.UploadCount - 1;
                var lastCopy = copy[run.Local + run.LocalCount - 1];

                // What each line is compared with: moved by the whole map's move and the line's own, and, for the last line of
                // the pair, cut short where the next line now starts when that start gets a flag, as moving it does (the words
                // and sung end it clamps need no flag of their own).
                var expected = uploadLinesOf(match).Select(line => TypeBeatEditorOperations.ShiftLine(line, shift)).ToArray();

                if (next != null && startFlagged(next) && copy[next.Run.Local].StartTime is double nextStart && nextStart < expected[^1].EndTime - TOLERANCE_MS)
                    expected[^1] = TypeBeatEditorOperations.ClampedBefore(expected[^1], based.GranularityOf(lastLine), nextStart) ?? expected[^1];

                double start = copy[run.Local].StartTime;
                double startBefore = based.Lines[firstLine].StartTime + mapShift;
                bool startMoved = startFlagged(match);

                if (startMoved)
                    lineFlag(firstLine, 1, kindOf(Up[firstLine].StartTime, startBefore, start), start);

                double end = lastCopy.SingEndTime;
                double endBefore = based.Lines[lastLine].SingEndTime + mapShift;

                if (Moved(end - expected[^1].SingEndTime) && Moved(end - endBefore) && !followsLastWord(match))
                    lineFlag(lastLine, 1, kindOf(Up[lastLine].SingEndTime, endBefore, end), end, $"End of the line should be at {ReviewChangeText.Time(end)}");

                // The words of a copy timed by whole lines are the loader's, not anyone's timing.
                foreach (var pair in based.CopyTimesWords ? match.Words : Array.Empty<ReviewWordPair>())
                {
                    var word = expected[pair.UploadLine - firstLine].Units[pair.UploadWord];
                    var to = copy[pair.CopyLine].Units[pair.CopyWord];

                    // The line's first word starting where the line now starts is said by the line's own flag (owner decision,
                    // 2026-12-13): its start gets no flag of its own unless it moved by something else.
                    bool startWithLine = startMoved && pair.UploadLine == firstLine && pair.UploadWord == 0 && pair.CopyLine == run.Local && pair.CopyWord == 0
                                         && !Moved(to.StartTime - (based.Lines[firstLine].Units[0].StartTime + mapShift) - (start - startBefore));

                    compareWord(pair, word, to, shift, startWithLine, match.TimesWords);
                }

                compareOriginals(match);
                compareBacking(match);

                switch (run.Kind)
                {
                    case AlignmentKind.Split:
                        var pieces = copyLinesOf(match).ToArray();
                        var after = pieces.SkipLast(1).Select(p => ReviewChangeText.Quote(p.Units.Count > 0 ? p.Units[^1].Text : p.RawText)).ToArray();

                        lineNote(firstLine, 1, $"Split after {ReviewChangeText.And(after)}: {ReviewChangeText.QuoteLines(pieces.Select(p => p.RawText))}");
                        break;

                    case AlignmentKind.Merged:
                        lineNote(firstLine, run.UploadCount, $"Join into one line: {ReviewChangeText.Quote(lastCopy.RawText)}");
                        break;

                    default:
                        compareText(firstLine, lastCopy, match.WordRuns!);
                        break;
                }
            }

            /// <summary>
            /// Whether a pair's sung end is where its last word now ends, and that word's end moved: since backlog 246 a line's
            /// sung end follows its last word whenever the word is re-timed, so the flag on the word, or on the line it moved
            /// with, says it (the end twin of the owner's 2026-12-13 rule for a line's start and its first word).
            /// </summary>
            private bool followsLastWord(ReviewMatch match)
            {
                int line = match.Run.Upload + match.Run.UploadCount - 1;
                int copyLine = match.Run.Local + match.Run.LocalCount - 1;
                var before = based.Lines[line].Units;
                var words = copy[copyLine].Units;

                if (!match.TimesWords || before.Count == 0 || words.Count == 0
                    || !match.Words.Any(p => p.UploadLine == line && p.UploadWord == before.Count - 1 && p.CopyLine == copyLine && p.CopyWord == words.Count - 1))
                    return false;

                return Moved(words[^1].EndTime - before[^1].EndTime - mapShift) && !Moved(copy[copyLine].SingEndTime - words[^1].EndTime);
            }

            /// <summary>
            /// The text of a pair of lines: one changed word on the word, anything more, or a word split or joined, as the
            /// whole line's new text.
            /// </summary>
            private void compareText(int line, LyricLine to, IReadOnlyList<AlignedRun> words)
            {
                var changed = words.Where(w => w.Kind != AlignmentKind.Same).ToArray();

                if (changed.Length == 0)
                    return;

                var only = changed[0];
                var units = based.Lines[line].Units;

                bool one = changed.Length == 1 && only.Kind != AlignmentKind.Split && only.Kind != AlignmentKind.Merged && only.UploadCount <= 1;

                // A word the upload doesn't have on its own, as it only is one after a replace, can't be flagged.
                if (!one || (only.UploadCount == 1 && uploadedWord(line, only.Upload) == null))
                {
                    lineNote(line, 1, $"Should read {ReviewChangeText.Quote(to.RawText)}");
                    return;
                }

                switch (only.Kind)
                {
                    case AlignmentKind.Changed:
                        wordFlag(line, only.Upload, ReviewFlagKind.Other, text: $"Should read {ReviewChangeText.Quote(to.Units[only.Local].Text)}");
                        break;

                    case AlignmentKind.Removed:
                        wordFlag(line, only.Upload, ReviewFlagKind.Other, text: "Remove this word");
                        break;

                    case AlignmentKind.Added:
                        string added = $"Add {ReviewChangeText.Quote(string.Join(' ', to.Units.Skip(only.Local).Take(only.LocalCount).Select(u => u.Text)))}";

                        if (only.Upload > 0)
                            added += $" after {ReviewChangeText.Quote(units[only.Upload - 1].Text)}";
                        else if (units.Count > 0)
                            added += $" before {ReviewChangeText.Quote(units[0].Text)}";

                        lineNote(line, 1, added);
                        break;
                }
            }

            /// <summary>
            /// A line the copy has and the upload does not, said on the nearest upload line before it that stays (after
            /// the nearest one after it when there is none before; on the difficulty when the upload has no lines).
            /// </summary>
            private void addedLine(int before, int copyLine)
            {
                var line = copy[copyLine];
                string what = $"at {ReviewChangeText.Time(line.StartTime)}: {ReviewChangeText.Quote(line.RawText)}";

                if (Up.Count == 0)
                {
                    difficultyNote($"Add a line {what}");
                    return;
                }

                int stays = Enumerable.Range(0, before).LastOrDefault(i => !removed[i], -1);

                if (stays < 0)
                    stays = Enumerable.Range(before, Up.Count - before).FirstOrDefault(i => !removed[i], Math.Max(0, before - 1));

                lineNote(stays, 1, stays < before ? $"Add a line after this one {what}" : $"Add a line before this one {what}");
            }

            /// <summary>
            /// The original script of a pair, as the editor captions the lines. Lines that were split or joined have the same
            /// one however it is cut into lines, spaces aside.
            /// </summary>
            private void compareOriginals(ReviewMatch match)
            {
                var from = uploadLinesOf(match).ToArray();
                var to = copyLinesOf(match).ToArray();
                string?[] before = from.Select(originalOf).ToArray();
                string?[] after = to.Select(originalOf).ToArray();

                if (originalsAdded && before.All(o => o == null))
                    return;

                if (match.WordRuns == null && (before.Concat(after).All(o => o == null) || script(before, from) == script(after, to)))
                    return;

                if (match.WordRuns != null && (before[0] == after[0] || originalFollowsWords(match, from[0], to[0])))
                {
                    // The same script linked to its romanised words at other letters, which shows where it is cut.
                    if (match.Words.All(p => linkedAlike(from[0].Units[p.UploadWord], to[0].Units[p.CopyWord])))
                        return;

                    string? language = LyricOriginals.RomanisationLanguage(metadata.Language, new[] { after[0] });
                    string? cut = TypeBeatEditorOperations.OriginalPipeDisplayText(to[0], language);

                    if (cut == null || cut == TypeBeatEditorOperations.OriginalPipeDisplayText(from[0], language))
                        return;

                    after[0] = cut;
                }

                lineNote(match.Run.Upload, match.Run.UploadCount, after.All(o => o == null)
                    ? "There should be no original script here"
                    : $"Original script should read {ReviewChangeText.QuoteLines(after.OfType<string>())}");

                static string script(string?[] originals, LyricLine[] lines)
                    => string.Concat(originals.Zip(lines, (original, line) => original ?? line.RawText).SelectMany(s => s.Where(c => !char.IsWhiteSpace(c))));

                // The editor keeps and drops links with the letters and cuts they are at.
                static bool linkedAlike(TimedUnit a, TimedUnit b)
                    => a.Text != b.Text || !PausedWord.Cuts(a, a.StartTime, a.EndTime).SequenceEqual(PausedWord.Cuts(b, b.StartTime, b.EndTime)) || a.OriginalSplits.SequenceEqual(b.OriginalSplits);
            }

            /// <summary>
            /// Whether a line's original script only differs by its words that were retyped, added or removed. The editor
            /// changes it with them, so their own flags bring it.
            /// </summary>
            private static bool originalFollowsWords(ReviewMatch match, LyricLine from, LyricLine to)
            {
                bool isItsWords(LyricLine line) => line.Original == null || line.Original == TypeBeatEditorOperations.JoinedOriginal(line.Units, line.UnromanisedWords);

                return isItsWords(from) && isItsWords(to)
                                        && match.Words.All(p => from.Units[p.UploadWord].Original == to.Units[p.CopyWord].Original)
                                        && match.WordRuns!.Where(w => w.Kind is AlignmentKind.Added or AlignmentKind.Split or AlignmentKind.Merged)
                                                .All(w => from.Units.Skip(w.Upload).Take(w.UploadCount).Concat(to.Units.Skip(w.Local).Take(w.LocalCount)).All(u => u.Original == null))
                                        && from.UnromanisedWords.Select(w => w.Original).SequenceEqual(to.UnromanisedWords.Select(w => w.Original));
            }

            private static string? originalOf(LyricLine line) => TypeBeatEditorOperations.OriginalCaption(line) is string caption && !string.IsNullOrWhiteSpace(caption) ? caption : null;

            /// <summary>
            /// Whether the backing vocals of a pair were timed again. They never vote on a line's move, so they are unchanged when
            /// they stayed as well as when they moved with it.
            /// </summary>
            private bool backingMoved(ReviewMatch match)
            {
                var from = uploadLinesOf(match).SelectMany(l => l.BackingVocals).ToArray();
                var to = copyLinesOf(match).SelectMany(l => l.BackingVocals).ToArray();

                bool movedBy(double shift) => from.Zip(to).All(p => !Moved(p.Second.StartTime - p.First.StartTime - shift) && !Moved(p.Second.EndTime - p.First.EndTime - shift));

                return BackingVocals.SpellOut(from) == BackingVocals.SpellOut(to) && !movedBy(mapShift) && !movedBy(mapShift + match.OwnShift);
            }

            private void compareBacking(ReviewMatch match)
            {
                var from = uploadLinesOf(match).SelectMany(l => l.BackingVocals).ToArray();
                var to = copyLinesOf(match).SelectMany(l => l.BackingVocals).ToArray();

                if (BackingVocals.SpellOut(from) != BackingVocals.SpellOut(to))
                {
                    lineNote(match.Run.Upload, match.Run.UploadCount, to.Length == 0
                        ? "There should be no backing vocals here"
                        : $"Backing vocals should read {ReviewChangeText.QuoteLines(copyLinesOf(match).Select(l => l.BackingVocals).Where(b => b.Count > 0).Select(BackingVocals.SpellOut))}");
                    return;
                }

                // Where they pop up is said again against their new line when lines are split or joined.
                if (match.WordRuns == null)
                    return;

                foreach (var (before, after) in from.Zip(to))
                {
                    if (before.Anchor is double a ? after.Anchor is double b && Math.Abs(a - b) < 1e-6 : after.Anchor == null)
                        continue;

                    lineNote(match.Run.Upload, 1, after.Anchor is double place
                        ? $"{ReviewChangeText.Quote(after.Text)} should pop up {Math.Round(place * 100):0}% from the left"
                        : $"{ReviewChangeText.Quote(after.Text)} should pop up in its default place");
                }
            }

            #endregion

            #region Pairs of words

            /// <param name="pair">The two words.</param>
            /// <param name="from">The uploaded word as it is compared: moved by any whole-map or whole-line move already said, and
            /// clamped as any flagged edit of the next line does.</param>
            /// <param name="to">The copy's word.</param>
            /// <param name="shift">The whole-map and whole-line move <paramref name="from"/> carries.</param>
            /// <param name="startWithLine">Whether the word's start moved with its line's start, which the line's flag already
            /// says: only the word's other times are then flagged.</param>
            /// <param name="timed">Whether the word's own times are compared, rather than only what is inside it.</param>
            private void compareWord(ReviewWordPair pair, TimedUnit from, TimedUnit to, double shift, bool startWithLine, bool timed)
            {
                int line = pair.UploadLine;
                int word = pair.UploadWord;

                double startDelta = to.StartTime - from.StartTime;
                double endDelta = to.EndTime - from.EndTime;
                bool startMoved = Moved(startDelta);
                bool endMoved = Moved(endDelta);

                bool whole = timed && !startWithLine && startMoved && endMoved && !Moved(endDelta - startDelta) && from.SyllableBoundaries.Count == to.SyllableBoundaries.Count
                             && from.SyllableBoundaries.Zip(to.SyllableBoundaries).All(p => !Moved(p.Second - p.First - startDelta));

                if (whole)
                    timeFlag(line, word, ReviewFlagPart.Whole, from.StartTime, to.StartTime);
                else if (timed)
                {
                    if (startMoved && !startWithLine)
                        timeFlag(line, word, ReviewFlagPart.Start, from.StartTime, to.StartTime);

                    if (endMoved)
                        timeFlag(line, word, ReviewFlagPart.End, from.EndTime, to.EndTime);
                }

                // The word as the flags above have the owner re-time it: moved whole, or its edges dragged (the line's flag
                // drags the start of a word that starts with it). What that carries along or clamps away (its cuts, rests
                // and holds) is not a change of its own.
                if (whole)
                    from = TypeBeatEditorOperations.Retimed(from, to.StartTime, to.StartTime + (from.EndTime - from.StartTime), translate: true);
                else if ((startMoved || endMoved) && to.EndTime >= to.StartTime)
                    from = TypeBeatEditorOperations.Retimed(from, startMoved ? to.StartTime : from.StartTime, endMoved ? to.EndTime : from.EndTime, translate: false);

                bool cutsLost = false;

                if (!whole && from.SyllableBoundaries.Count == to.SyllableBoundaries.Count)
                {
                    foreach (var (cut, target) in from.SyllableBoundaries.Zip(to.SyllableBoundaries).Where(c => Moved(c.Second - c.First)))
                    {
                        // Moves and drags keep every cut they do not drop at its time (shifted by any move already said), so
                        // the cut the owner sees is found by its time.
                        int index = based.Lines[line].Units[word].SyllableBoundaries.ToList().FindIndex(b => !Moved(b - (cut - shift)));

                        if (index < 0)
                        {
                            cutsLost = true;
                            break;
                        }

                        timeFlag(line, word, ReviewFlagPart.Boundary, cut, target, index);
                    }
                }

                var pauses = compareSpans(pair, from.Text, from.Pauses.Select(p => new Span(p.SplitChar, p.StartTime, p.EndTime)), to.Pauses.Select(p => new Span(p.SplitChar, p.StartTime, p.EndTime)),
                    "should have a pause", "pause", "should have no pause");

                if (cutsLost || recut(pair, from, to, pauses))
                    subdivisions(pair, to);

                compareHolds(pair, from, to);
            }

            /// <summary>
            /// Whether the word is still cut at other letters, or into another number of pieces, once its pauses are as the
            /// flags on them ask: an added one goes to the letter the editor puts it at. A retyped word's cuts are at other
            /// letters, so only its piece count is compared.
            /// </summary>
            private static bool recut(ReviewWordPair pair, TimedUnit from, TimedUnit to, IReadOnlyList<(Span? From, Span? To)> pauses)
            {
                if (from.SyllableBoundaries.Count != to.SyllableBoundaries.Count && pauses.All(p => p.From != null && p.To != null))
                    return true;

                if (pair.Retyped)
                    return false;

                var letters = pauses.Where(p => p.To != null).Select(p => p.From?.Letter ?? TypeBeatEditorOperations.RestPlaceAt(from, p.To!.Value.Start)?.Split ?? -1);

                return !SyllableSegments.SplitsFor(from).Concat(letters).ToHashSet().SetEquals(SyllableSegments.SplitsFor(to).Concat(to.Pauses.Select(p => p.SplitChar)));
            }

            /// <summary>
            /// The word should be cut differently: into the copy's letters when it is the same word and its cuts are whole,
            /// else into the copy's number of pieces.
            /// </summary>
            private void subdivisions(ReviewWordPair pair, TimedUnit to)
            {
                int pieces = to.SyllableBoundaries.Count + to.Pauses.Count + 1;
                var cuts = PausedWord.Cuts(to, to.StartTime, to.EndTime);
                bool atLetters = !pair.Retyped && pieces >= 2 && cuts.Count == pieces - 1;

                wordFlag(pair.UploadLine, pair.UploadWord, ReviewFlagKind.Subdivisions, count: atLetters ? null : pieces, split: atLetters ? withCuts(to.Text, cuts) : null);
            }

            private void compareHolds(ReviewWordPair pair, TimedUnit from, TimedUnit to)
            {
                var before = HeldWord.UsableHolds(from);
                var after = HeldWord.UsableHolds(to);

                var holds = compareSpans(pair, from.Text, before.Select(h => new Span(h.Char, h.StartTime, h.EndTime)), after.Select(h => new Span(h.Char, h.StartTime, h.EndTime)),
                    "should be held", "hold", "should not be held");

                // What typing the word's marks in the line box gives: another letter held, or a hold's ticks spread evenly.
                bool marks = false;

                foreach (var (was, now) in holds)
                {
                    if (now is not Span span)
                        continue;

                    var hold = after.First(h => h.Char == span.Letter);
                    double[] ticks = HoldTicks.UsableTicks(hold);
                    double[] ticksBefore = Array.Empty<double>();

                    if (was is Span same)
                    {
                        // Dragging a hold leaves the ticks still on it where they are.
                        ticksBefore = HoldTicks.UsableTicks(HoldPlacement.Respanned(before.First(h => h.Char == same.Letter), hold.StartTime, hold.EndTime));
                        marks |= !pair.Retyped && same.Letter != span.Letter;
                    }
                    else
                        marks |= !pair.Retyped && TypeBeatEditorOperations.DefaultHold(from, null, span.Start - TOLERANCE_MS)?.Char != span.Letter;

                    // They are whole milliseconds, however the word they are on was moved.
                    if (alike(ticks, ticksBefore, 1))
                        continue;

                    if (ticks.Length != ticksBefore.Length && alike(ticks, HoldTicks.Even(hold.StartTime, hold.EndTime, ticks.Length), HoldTicks.MIN_GAP_MS / 2))
                        marks = true;
                    else
                    {
                        string named = nameOf(from.Text, "hold", after.ToList().IndexOf(hold), after.Count);

                        wordFlag(pair.UploadLine, pair.UploadWord, ReviewFlagKind.Other, text: ticks.Length > max_ticks_written
                            ? $"Re-time the ticks on {named}"
                            : $"{named} should have ticks at {ReviewChangeText.And(ticks.Select(ReviewChangeText.Time).ToArray())}");
                    }
                }

                if (marks)
                {
                    wordFlag(pair.UploadLine, pair.UploadWord, ReviewFlagKind.Other,
                        text: $"Should read {ReviewChangeText.Quote(HoldTickMarkers.WithMarks(withCuts(to.Text, PausedWord.Cuts(to, to.StartTime, to.EndTime)), to))}");
                }

                static bool alike(double[] a, double[] b, double tolerance) => a.Length == b.Length && a.Zip(b).All(t => Math.Abs(t.First - t.Second) <= tolerance);
            }

            /// <summary>
            /// Flags each of a word's pauses, or of its holds, that should be there, should not be, or should be at another
            /// time. Returns them paired: in order when there are as many on both sides, else those at the same letter or time.
            /// </summary>
            private IReadOnlyList<(Span? From, Span? To)> compareSpans(ReviewWordPair pair, string text, IEnumerable<Span> from, IEnumerable<Span> to, string add, string name, string remove)
            {
                var before = from.ToArray();
                var after = to.ToArray();
                var spans = new List<(Span? From, Span? To)>();
                var unpaired = after.ToList();

                foreach (var span in before)
                {
                    int match = before.Length == after.Length ? 0 : unpaired.FindIndex(a => a.Letter == span.Letter || (!Moved(a.Start - span.Start) && !Moved(a.End - span.End)));

                    spans.Add((span, match < 0 ? null : unpaired[match]));

                    if (match >= 0)
                        unpaired.RemoveAt(match);
                }

                spans.AddRange(unpaired.Select(a => ((Span?)null, (Span?)a)));

                if (after.Length == 0 && before.Length > 0)
                {
                    wordFlag(pair.UploadLine, pair.UploadWord, ReviewFlagKind.Other, text: $"{text} {remove}");
                    return spans;
                }

                foreach (var (was, now) in spans)
                {
                    string? said = (was, now) switch
                    {
                        (null, Span n) => $"{text} {add} {ReviewChangeText.Span(n.Start, n.End)}",
                        (Span w, null) => $"{text} {remove} {ReviewChangeText.Span(w.Start, w.End)}",
                        (Span w, Span n) when Moved(w.Start - n.Start) || Moved(w.End - n.End)
                            => $"{nameOf(text, name, Array.IndexOf(before, w), before.Length)} should be {ReviewChangeText.Span(n.Start, n.End)}",
                        _ => null,
                    };

                    if (said != null)
                        wordFlag(pair.UploadLine, pair.UploadWord, ReviewFlagKind.Other, text: said);
                }

                return spans;
            }

            /// <summary><c>gone's pause</c>, or <c>gone's 2nd pause</c> of several.</summary>
            private static string nameOf(string word, string what, int index, int count) => count > 1 ? $"{word}'s {ReviewFlagText.Ordinal(index + 1)} {what}" : $"{word}'s {what}";

            private static string withCuts(string text, IReadOnlyList<int> cuts)
            {
                var result = new StringBuilder(text);

                foreach (int cut in cuts.OrderDescending())
                    result.Insert(cut, MapReviewWire.SPLIT_CUT);

                return result.ToString();
            }

            #endregion

            #region Flags

            private void difficultyNote(string text) => add(ReviewChangeText.Flag(ReviewAnchors.CaptureDifficulty(), ReviewFlagKind.Other, text: text));

            private void lineNote(int first, int count, string text) => lineFlag(first, count, ReviewFlagKind.Other, null, text);

            private void lineFlag(int first, int count, ReviewFlagKind kind, double? targetMs, string? text = null)
                => add(ReviewChangeText.Flag(ReviewAnchors.CaptureLines(Up, first, count), kind, targetMs, text));

            /// <summary>Part of a word should be at <paramref name="targetMs"/>, where the moves already said leave it at <paramref name="movedMs"/>.</summary>
            private void timeFlag(int line, int word, ReviewFlagPart part, double movedMs, double targetMs, int cut = -1)
            {
                double now = movedMs;

                if (uploadedWord(line, word) is int uploaded)
                {
                    var unit = Up[line].Units[uploaded];

                    if (part != ReviewFlagPart.Boundary)
                        now = part == ReviewFlagPart.End ? unit.EndTime : unit.StartTime;
                    else if (cut < unit.SyllableBoundaries.Count)
                        now = unit.SyllableBoundaries[cut];
                }

                wordFlag(line, word, kindOf(now, movedMs, targetMs), part, cut, targetMs);
            }

            /// <summary>
            /// A flag on a word of a line as it is compared. The uploaded word it is on may read, or be cut, differently before
            /// what else is asked for is done, and then can't carry a cut: that is written out on it, or on its line when it
            /// is no word of the upload.
            /// </summary>
            private void wordFlag(int line, int word, ReviewFlagKind kind, ReviewFlagPart part = ReviewFlagPart.Whole, int cut = -1, double? targetMs = null, string? text = null,
                                  int? count = null, string? split = null)
            {
                int? uploaded = uploadedWord(line, word);
                var unit = based.Lines[line].Units[word];

                if (uploaded is int same && (part != ReviewFlagPart.Boundary || Up[line].Units[same].SyllableBoundaries.Count == unit.SyllableBoundaries.Count)
                                         && (split == null || Up[line].Units[same].Text == unit.Text))
                {
                    add(ReviewChangeText.Flag(ReviewAnchors.CaptureWord(Up, line, same, part, cut), kind, targetMs, text, count, split));
                    return;
                }

                string said = ReviewFlagText.Describe(ReviewChangeText.Flag(ReviewAnchors.CaptureWord(based.Lines, line, word, part, cut), kind, targetMs, text, count, split));

                if (uploaded is int there)
                    add(ReviewChangeText.Flag(ReviewAnchors.CaptureWord(Up, line, there, ReviewFlagPart.Whole), ReviewFlagKind.Other, text: said));
                else
                    lineNote(line, 1, said);
            }

            /// <summary>Which word of the uploaded line a word of the line as it is compared is, or null for none, after a replace that made it a word.</summary>
            private int? uploadedWord(int line, int word)
            {
                if (!uploadedWords.TryGetValue(line, out var words))
                {
                    uploadedWords[line] = words = LyricAlignment.AlignWords(Up[line].Units, based.Lines[line].Units)
                                                                .Where(w => w.Kind == AlignmentKind.Same || w.Kind == AlignmentKind.Changed)
                                                                .ToDictionary(w => w.Local, w => w.Upload);
                }

                return words.TryGetValue(word, out int uploaded) ? uploaded : null;
            }

            private void add(APIMapReviewFlag flag)
            {
                if (ReviewChangeText.Sendable(flag, Up) is APIMapReviewFlag sendable)
                    Flags.Add(sendable);
            }

            #endregion

            /// <summary>A pause or a hold of a word, and the letter it is at.</summary>
            private readonly record struct Span(int Letter, double Start, double End);
        }
    }

    /// <summary>
    /// What <see cref="ReviewChangeConverter"/> found on one difficulty.
    /// </summary>
    /// <param name="UploadLines">The uploaded lines in the editor's order, which every anchor counts in.</param>
    /// <param name="Flags">The flags on the lyrics, with no difficulty stamped: what was done to many lines at once first, then line by line.</param>
    /// <param name="Settings">What differs outside the lyrics.</param>
    public sealed record ReviewDifficultyChanges(IReadOnlyList<LyricLine> UploadLines, IReadOnlyList<APIMapReviewFlag> Flags, IReadOnlyList<ReviewSettingChange> Settings);
}
