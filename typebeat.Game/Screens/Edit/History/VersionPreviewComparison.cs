// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>What a before and after preview shows of a change: the part of the song it is in, and which words differ there.</summary>
    public static class VersionPreviewComparison
    {
        /// <summary>Two times this close are the same time.</summary>
        private const double tolerance_ms = 0.5;

        private const double padding_ms = 1000;

        /// <summary>A line further than this from a time says nothing about it.</summary>
        private const double near_ms = 3000;

        /// <summary>The lines the change is on, its times, and the lines at those in either version, with some room on both sides.</summary>
        public static (double Start, double End) RangeOf(VersionPreviewItem item)
        {
            var flag = item.Change.Flag;
            var spans = new List<(double Start, double End)>();

            // an added line's flag has no older time: the line it counts is only the one beside it.
            var counted = flag is { LineIndex: int first, AnchorMs: not null } ? item.Before.Skip(first).Take(flag.LineCount ?? 1).ToArray() : [];
            spans.AddRange(counted.Select(spanOf));

            foreach (double? time in new[] { flag.AnchorMs, flag.NewerMs, flag.TargetMs })
            {
                if (time is not double at)
                    continue;

                spans.Add((at, at));
                addNearest(item.Before, at);
                addNearest(item.After, at);
            }

            // where each line of a run that moved is now.
            if (counted.Length > 1 && (flag.NewerMs ?? flag.TargetMs) - flag.AnchorMs is double shift)
            {
                foreach (var line in counted)
                    addNearest(item.After, line.StartTime + shift);
            }

            return spans.Count == 0 ? (0, padding_ms) : (Math.Max(0, spans.Min(s => s.Start) - padding_ms), spans.Max(s => s.End) + padding_ms);

            void addNearest(IReadOnlyList<VersionPreviewLine> lane, double at)
            {
                // from the last, as a line often starts right where the one before it ends.
                var nearest = lane.Reverse().MinBy(away);

                if (nearest != null && away(nearest) <= near_ms)
                    spans.Add(spanOf(nearest));

                double away(VersionPreviewLine l) => Math.Max(0, Math.Max(l.StartTime - at, at - spanOf(l).End));
            }

            // not for as long as it stays up, as that can be a whole instrumental break. Backing vocals may go on after its words.
            static (double Start, double End) spanOf(VersionPreviewLine line)
                => (line.StartTime, line.Words.Select(w => w.EndTime).Append(line.SungEndTime).Max());
        }

        /// <summary>The words of either version that are not the same in the other, and where those that moved were and are now.</summary>
        public static (IReadOnlySet<VersionPreviewWord> Changed, IReadOnlyList<(VersionPreviewWord Before, VersionPreviewWord After)> Moved) Compare(
            IReadOnlyList<VersionPreviewLine> before, IReadOnlyList<VersionPreviewLine> after)
        {
            var changed = new HashSet<VersionPreviewWord>();
            var moved = new List<(VersionPreviewWord, VersionPreviewWord)>();

            foreach (bool backing in new[] { false, true })
            {
                var was = before.SelectMany(l => l.Words).Where(w => w.Backing == backing).ToArray();
                var now = after.SelectMany(l => l.Words).Where(w => w.Backing == backing).ToArray();

                // words that stayed the same keep those on either side of them apart.
                foreach (var (left, right) in changedRuns(was, now).Zip(changedRuns(now, was)))
                {
                    changed.UnionWith(left);
                    changed.UnionWith(right);
                    match(left, right, moved);
                }
            }

            return (changed, moved);
        }

        /// <summary>The lines of either version that no line of the other starts and stops being sung with.</summary>
        public static IReadOnlySet<VersionPreviewLine> ChangedLines(IReadOnlyList<VersionPreviewLine> before, IReadOnlyList<VersionPreviewLine> after)
        {
            return before.Where(l => !isIn(after, l)).Concat(after.Where(l => !isIn(before, l))).ToHashSet();

            static bool isIn(IReadOnlyList<VersionPreviewLine> lane, VersionPreviewLine line)
                => lane.Any(l => near(l.StartTime, line.StartTime) && near(l.SungEndTime, line.SungEndTime));
        }

        private static List<List<VersionPreviewWord>> changedRuns(VersionPreviewWord[] words, VersionPreviewWord[] others)
        {
            var byText = others.ToLookup(w => w.Text);
            var runs = new List<List<VersionPreviewWord>> { new List<VersionPreviewWord>() };

            foreach (var word in words)
            {
                if (byText[word.Text].Any(o => same(word, o)))
                    runs.Add(new List<VersionPreviewWord>());
                else
                    runs[^1].Add(word);
            }

            return runs;
        }

        private static bool same(VersionPreviewWord a, VersionPreviewWord b)
            => near(a.StartTime, b.StartTime) && near(a.EndTime, b.EndTime) && a.Marks.Count == b.Marks.Count && a.Marks.Zip(b.Marks).All(m => near(m.First, m.Second))
               && a.Spans.Count == b.Spans.Count && a.Spans.Zip(b.Spans).All(s => same(s.First, s.Second));

        private static bool same(VersionPreviewSpan a, VersionPreviewSpan b)
            => a.Hold == b.Hold && a.Char == b.Char && near(a.StartTime, b.StartTime) && near(a.EndTime, b.EndTime);

        private static bool near(double a, double b) => Math.Abs(a - b) <= tolerance_ms;

        /// <summary>Pairs the most words of the same text in order, and among repeated words those that moved the least.</summary>
        // shortcut: quadratic in the changed words, trim equal ends if very large maps get slow.
        private static void match(List<VersionPreviewWord> was, List<VersionPreviewWord> now, List<(VersionPreviewWord, VersionPreviewWord)> moved)
        {
            double[,] best = new double[was.Count + 1, now.Count + 1];

            for (int i = was.Count - 1; i >= 0; i--)
            {
                for (int j = now.Count - 1; j >= 0; j--)
                    best[i, j] = Math.Max(paired(i, j), Math.Max(best[i + 1, j], best[i, j + 1]));
            }

            for (int i = 0, j = 0; i < was.Count && j < now.Count;)
            {
                if (best[i, j] == paired(i, j))
                {
                    if (!near(was[i].StartTime, now[j].StartTime))
                        moved.Add((was[i], now[j]));

                    i++;
                    j++;
                }
                else if (best[i, j] == best[i + 1, j])
                    i++;
                else
                    j++;
            }

            double paired(int i, int j) => was[i].Text == now[j].Text ? 1e9 - Math.Abs(was[i].StartTime - now[j].StartTime) + best[i + 1, j + 1] : -1;
        }
    }
}
