// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// Fits converted flags into the room a review has left (it holds at most 300 flags), coarsening rather than losing
    /// changes wherever it can. Pure.
    /// </summary>
    /// <remarks>
    /// <para>Notes are kept first, then line flags, then word flags, each in time order. While there are too many:</para>
    /// <list type="number">
    /// <item>a line with two or more flags gets one note listing them, the lines with the most flags first;</item>
    /// <item>a run of adjacent flagged lines gets one note on the run, the longest runs first;</item>
    /// <item>a difficulty gets one note, "N changes on lines A to B" followed by its own note, the difficulties with the
    /// most flags first;</item>
    /// <item>and as a last resort the flags at the end of that order are dropped.</item>
    /// </list>
    /// <para>A coarser note says first how many changes it holds, and nothing is ever cut out of the middle of one: a note
    /// too long for one flag lists what fits and counts the rest ("and 5 more"), and is written out in full over several
    /// flags, split between changes, wherever the room left at the end allows. A difficulty's own note is split the same
    /// way rather than shortened, so every sentence of it is in a flag unless that flag is dropped, and counted as dropped.
    /// Only a single sentence longer than a flag can carry is cut.</para>
    /// <para>A coarsened note loses the ghost line a timed flag draws; converting again replaces it.</para>
    /// </remarks>
    public static class ReviewChangeBudget
    {
        /// <summary>Between a coarser note's count and the first change it lists.</summary>
        private const string header_break = ": ";

        /// <summary>Between two changes a coarser note lists.</summary>
        private const string change_break = "; ";

        /// <summary>Between two sentences of a difficulty's note.</summary>
        private const string sentence_break = ". ";

        /// <summary>What a coarser note written out over several flags opens its later flags with.</summary>
        private const string continued = "Continued";

        /// <summary>
        /// The flags of <paramref name="changes"/> that fit <paramref name="room"/>, coarsened as needed, in the order they
        /// are kept.
        /// </summary>
        /// <param name="changes">Every converted flag, each with its <see cref="ReviewChange.Difficulty"/>.</param>
        /// <param name="uploadLines">A difficulty's uploaded lines in the editor's order, to anchor a coarser note on.</param>
        /// <param name="room">How many flags fit.</param>
        public static ReviewBudgetResult Fit(IReadOnlyList<ReviewChange> changes, Func<int, IReadOnlyList<LyricLine>> uploadLines, int room)
        {
            var list = changes.ToList();
            room = Math.Max(0, room);

            if (list.Count > room)
                mergeLines(list, uploadLines, room);

            if (list.Count > room)
                mergeRuns(list, uploadLines, room);

            if (list.Count > room)
                mergeDifficulties(list, room);

            var ordered = list.OrderBy(c => c.Level)
                              .ThenBy(c => c.Level == ReviewChangeLevel.Note ? c.Difficulty : 0)
                              .ThenBy(c => c.Level == ReviewChangeLevel.Note ? 0 : c.Time)
                              .ThenBy(c => c.Difficulty)
                              .ThenBy(c => c.FirstLine)
                              .ToList();

            writeOutInFull(ordered, uploadLines, room);

            var kept = ordered.Take(room).ToList();

            return new ReviewBudgetResult(kept, kept.Sum(c => c.Absorbed), ordered.Skip(room).Sum(c => c.Changes));
        }

        /// <summary>Step 1: one note for each line with two or more flags, the busiest lines first.</summary>
        private static void mergeLines(List<ReviewChange> list, Func<int, IReadOnlyList<LyricLine>> uploadLines, int room)
        {
            var groups = list.Where(c => c.Level != ReviewChangeLevel.Note && c.FirstLine >= 0 && c.FirstLine == c.LastLine)
                             .GroupBy(c => (c.Difficulty, c.FirstLine))
                             .Where(g => g.Count() >= 2)
                             .OrderByDescending(g => g.Count())
                             .ThenBy(g => g.Key.Difficulty)
                             .ThenBy(g => g.Key.FirstLine)
                             .ToList();

            foreach (var group in groups)
            {
                if (list.Count <= room)
                    return;

                var parts = group.OrderBy(c => c.Time).ToList();
                var lines = uploadLines(group.Key.Difficulty);

                replace(list, parts, note(parts, lines, group.Key.FirstLine, group.Key.FirstLine, parts.SelectMany(c => c.Items ?? new[] { describe(c) }).ToList()));
            }
        }

        /// <summary>Step 2: one note for each run of adjacent flagged lines, the longest runs first.</summary>
        private static void mergeRuns(List<ReviewChange> list, Func<int, IReadOnlyList<LyricLine>> uploadLines, int room)
        {
            var runs = new List<List<ReviewChange>>();

            foreach (var difficulty in list.Where(c => c.Level != ReviewChangeLevel.Note && c.FirstLine >= 0).GroupBy(c => c.Difficulty))
            {
                List<ReviewChange>? run = null;
                int runEnd = int.MinValue;

                foreach (var change in difficulty.OrderBy(c => c.FirstLine).ThenBy(c => c.Time))
                {
                    if (run == null || change.FirstLine > runEnd + 1)
                    {
                        run = new List<ReviewChange>();
                        runs.Add(run);
                    }

                    run.Add(change);
                    runEnd = Math.Max(runEnd, change.LastLine);
                }
            }

            foreach (var run in runs.Where(r => r.Count >= 2).OrderByDescending(r => r.Count).ThenBy(r => r[0].Difficulty).ThenBy(r => r[0].FirstLine))
            {
                if (list.Count <= room)
                    return;

                int first = run.Min(c => c.FirstLine);
                int last = run.Max(c => c.LastLine);
                var items = run.SelectMany(c => (c.Items ?? new[] { describe(c) }).Select(item => $"{place(c)}: {item}")).ToList();

                replace(list, run, note(run, uploadLines(run[0].Difficulty), first, last, items));
            }
        }

        /// <summary>
        /// Step 3: one note for each difficulty, the difficulties with the most flags first: how many changes are on its
        /// lines and where, then its own note's sentences, over as few flags as hold them whole.
        /// </summary>
        private static void mergeDifficulties(List<ReviewChange> list, int room)
        {
            var difficulties = list.Where(c => c.Difficulty >= 0)
                                   .GroupBy(c => c.Difficulty)
                                   .OrderByDescending(g => g.Count(c => c.Level != ReviewChangeLevel.Note))
                                   .ThenBy(g => g.Key)
                                   .ToList();

            foreach (var difficulty in difficulties)
            {
                if (list.Count <= room)
                    return;

                var parts = difficulty.ToList();

                if (parts.Count < 2)
                    continue;

                var onLines = parts.Where(c => c.Level != ReviewChangeLevel.Note).ToList();
                var sentences = parts.Where(c => c.Level == ReviewChangeLevel.Note)
                                     .SelectMany(c => c.Items ?? new[] { c.Flag.Text ?? string.Empty })
                                     .Where(t => t.Length > 0)
                                     .ToList();
                int folded = onLines.Sum(c => c.Changes);
                string? count = null;

                if (onLines.Count > 0)
                {
                    var placed = onLines.Where(c => c.FirstLine >= 0).ToList();
                    count = ReviewChangeText.Count(folded);

                    if (placed.Count > 0)
                    {
                        int first = placed.Min(c => c.FirstLine) + 1;
                        int last = placed.Max(c => c.LastLine) + 1;
                        count += first == last ? $" on line {first}" : $" on lines {first} to {last}";
                    }
                }

                var texts = ReviewChangeText.Pack(count, sentences, sentence_break, sentence_break);

                // Nothing to gain: its note alone already needs as many flags.
                if (texts.Count >= parts.Count)
                    continue;

                replace(list, parts, texts.Select((text, i) => new ReviewChange
                {
                    Flag = ReviewChangeText.Flag(ReviewAnchors.CaptureDifficulty(), ReviewFlagKind.Other, text: text.Text),
                    Level = ReviewChangeLevel.Note,
                    Difficulty = difficulty.Key,
                    Changes = text.Items + (i == 0 ? folded : 0),
                    Absorbed = i == 0 ? folded : 0,
                }).ToList());
            }
        }

        /// <summary>
        /// A coarser note on lines <paramref name="first"/> to <paramref name="last"/> listing <paramref name="items"/>, its count
        /// first: in one flag when they fit, else listing what fits and counting the rest, with the full list kept for
        /// <see cref="writeOutInFull"/>.
        /// </summary>
        private static ReviewChange note(IReadOnlyList<ReviewChange> parts, IReadOnlyList<LyricLine> lines, int first, int last, IReadOnlyList<string> items)
        {
            int changes = parts.Sum(c => c.Changes);
            string count = ReviewChangeText.Count(changes);
            var full = ReviewChangeText.Pack(count, items, header_break, change_break, continued);

            return new ReviewChange
            {
                Flag = ReviewChangeText.Flag(ReviewAnchors.CaptureLines(lines, first, last - first + 1), ReviewFlagKind.Other,
                    text: full.Count == 1 ? full[0].Text : ReviewChangeText.Summarise(count, items, header_break, change_break)),
                Level = ReviewChangeLevel.Line,
                Difficulty = parts[0].Difficulty,
                FirstLine = first,
                LastLine = last,
                Time = lines[first].StartTime,
                Changes = changes,
                Absorbed = changes,
                Items = items,
                InFull = full.Count == 1 ? null : full.Select(t => t.Text).ToList(),
            };
        }

        /// <summary>
        /// Spends what room is left on writing out in full the coarser notes that had to count some of their changes, in the
        /// order they are kept: each takes as many flags as its full list needs, on the same lines.
        /// </summary>
        private static void writeOutInFull(List<ReviewChange> ordered, Func<int, IReadOnlyList<LyricLine>> uploadLines, int room)
        {
            int spare = room - ordered.Count;

            for (int i = 0; i < ordered.Count && spare > 0; i++)
            {
                var shortened = ordered[i];

                if (shortened.InFull is not { } texts || texts.Count - 1 > spare)
                    continue;

                var lines = uploadLines(shortened.Difficulty);
                var written = texts.Select((text, k) => new ReviewChange
                {
                    Flag = ReviewChangeText.Flag(ReviewAnchors.CaptureLines(lines, shortened.FirstLine, shortened.LastLine - shortened.FirstLine + 1), ReviewFlagKind.Other,
                        text: text),
                    Level = shortened.Level,
                    Difficulty = shortened.Difficulty,
                    FirstLine = shortened.FirstLine,
                    LastLine = shortened.LastLine,
                    Time = shortened.Time,
                    Changes = k == 0 ? shortened.Changes : 0,
                    Absorbed = k == 0 ? shortened.Absorbed : 0,
                }).ToList();

                ordered.RemoveAt(i);
                ordered.InsertRange(i, written);

                i += written.Count - 1;
                spare -= written.Count - 1;
            }
        }

        /// <summary>Where a flag is, for a note on a run of lines: <c>Line 4</c>, <c>Lines 4 to 6</c>.</summary>
        private static string place(ReviewChange change)
            => change.FirstLine == change.LastLine ? $"Line {change.FirstLine + 1}" : $"Lines {change.FirstLine + 1} to {change.LastLine + 1}";

        /// <summary>What a flag says, for a coarser note: its own words, after the word it is on.</summary>
        private static string describe(ReviewChange change)
        {
            var flag = change.Flag;

            if (ReviewFlags.ScopeOf(flag) == ReviewFlagScope.Word && !string.IsNullOrEmpty(flag.Text))
                return $"{ReviewChangeText.Quote(flag.WordText ?? string.Empty)}: {flag.Text}";

            return ReviewFlagText.Describe(flag);
        }

        private static void replace(List<ReviewChange> list, IReadOnlyCollection<ReviewChange> parts, ReviewChange note) => replace(list, parts, new[] { note });

        private static void replace(List<ReviewChange> list, IReadOnlyCollection<ReviewChange> parts, IReadOnlyList<ReviewChange> notes)
        {
            int at = list.IndexOf(parts.First());
            list.RemoveAll(parts.Contains);
            list.InsertRange(Math.Min(at, list.Count), notes);
        }
    }

    /// <summary>What <see cref="ReviewChangeBudget.Fit"/> kept.</summary>
    /// <param name="Kept">The flags, in order.</param>
    /// <param name="Merged">How many line and word changes the kept flags fold into coarser notes: each is listed in one of
    /// them, or counted there with the line or lines it is on.</param>
    /// <param name="Dropped">How many changes were left out.</param>
    public sealed record ReviewBudgetResult(IReadOnlyList<ReviewChange> Kept, int Merged, int Dropped);
}
