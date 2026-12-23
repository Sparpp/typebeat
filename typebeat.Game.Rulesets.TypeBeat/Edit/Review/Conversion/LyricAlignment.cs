// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// Pairs the lines of an uploaded chart with the lines of an edited copy of it, and the words of a pair of lines, so a
    /// line that was edited is told apart from one that was added, removed, split or joined. Pure.
    /// </summary>
    /// <remarks>
    /// <para>Lines are paired by a global alignment that maximises a score: the same text scores
    /// <see cref="SAME_SCORE"/> less a little for every 10 ms between the two starts (so of two identical chorus lines the
    /// nearer one pairs), a different text whose words are at least <see cref="MIN_SIMILARITY"/> alike scores less, and
    /// leaving a line unpaired scores 0. Above <see cref="MAX_CELLS"/> the alignment keeps to a band around the diagonal.</para>
    /// <para>What is left between two pairs is read in order: one line against consecutive lines whose text, joined and
    /// without spaces, is the same is a split (the reverse a join); a line against one whose time it overlaps is the same
    /// line retyped; anything else was added or removed.</para>
    /// <para>Words are paired the same way, by text alone; what is left between two pairs is read the same way, a word
    /// split or joined by spaces in place of a line split or join, except that as many words left on each side pair in
    /// order as words retyped wherever they are sung, so a word both retyped and moved off its old time keeps its timing.
    /// Lines left between two pairs keep the time rule: a line elsewhere is a line added or removed.</para>
    /// </remarks>
    public static class LyricAlignment
    {
        /// <summary>Above this many cells the alignment keeps to a band around the diagonal, so memory stays bounded.</summary>
        public const long MAX_CELLS = 4_000_000;

        /// <summary>How alike two different lines' words must be (their longest common run of words over the longer line) to pair.</summary>
        public const double MIN_SIMILARITY = 0.5;

        public const double SAME_SCORE = 1000;

        public const double SIMILAR_SCORE = 400;

        /// <summary>
        /// The upload's lines against the local copy's, both in the editor's line order, as runs in order.
        /// </summary>
        public static IReadOnlyList<AlignedRun> AlignLines(IReadOnlyList<LyricLine> upload, IReadOnlyList<LyricLine> local)
        {
            var a = Side.Of(upload);
            var b = Side.Of(local);
            string[][] wordsA = upload.Select(l => tokens(l.RawText)).ToArray();
            string[][] wordsB = local.Select(l => tokens(l.RawText)).ToArray();

            var pairs = align(upload.Count, local.Count, (i, j) =>
            {
                double nearness = Math.Min(SAME_SCORE - 1, Math.Abs(a.Start[i] - b.Start[j]) / 10);

                if (string.Equals(a.Text[i], b.Text[j], StringComparison.Ordinal))
                    return SAME_SCORE - nearness;

                double similarity = Similarity(wordsA[i], wordsB[j]);
                return similarity < MIN_SIMILARITY ? 0 : SIMILAR_SCORE * similarity - Math.Min(SIMILAR_SCORE - 1, Math.Abs(a.Start[i] - b.Start[j]) / 10);
            });

            return resolve(a, b, pairs, false);
        }

        /// <summary>
        /// One line's words in the upload against the paired line's words in the local copy, as runs in order. A pair of
        /// different words standing in the same place is <see cref="AlignmentKind.Changed"/> (retyped).
        /// With <paramref name="ignorePunctuation"/> a word that also lost or gained punctuation is still split or joined.
        /// </summary>
        public static IReadOnlyList<AlignedRun> AlignWords(IReadOnlyList<TimedUnit> upload, IReadOnlyList<TimedUnit> local, bool ignorePunctuation = false)
        {
            var a = Side.Of(upload, ignorePunctuation);
            var b = Side.Of(local, ignorePunctuation);

            var pairs = align(upload.Count, local.Count, (i, j) => string.Equals(a.Text[i], b.Text[j], StringComparison.Ordinal)
                ? SAME_SCORE - Math.Min(SAME_SCORE - 1, Math.Abs(a.Start[i] - b.Start[j]) / 10)
                : 0);

            return resolve(a, b, pairs, true);
        }

        /// <summary>
        /// How alike two word lists are: the length of their longest common run of words (in order, not necessarily
        /// adjacent) over the length of the longer list. 1 for two empty lists.
        /// </summary>
        public static double Similarity(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            int longer = Math.Max(a.Count, b.Count);

            if (longer == 0)
                return 1;

            // The common run can be no longer than the shorter list.
            if ((double)Math.Min(a.Count, b.Count) / longer < MIN_SIMILARITY)
                return 0;

            int[] previous = new int[b.Count + 1];
            int[] current = new int[b.Count + 1];

            for (int i = 1; i <= a.Count; i++)
            {
                for (int j = 1; j <= b.Count; j++)
                {
                    current[j] = string.Equals(a[i - 1], b[j - 1], StringComparison.Ordinal)
                        ? previous[j - 1] + 1
                        : Math.Max(previous[j], current[j - 1]);
                }

                (previous, current) = (current, previous);
            }

            return (double)previous[b.Count] / longer;
        }

        private static string[] tokens(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        private const byte from_pair = 1;
        private const byte from_upload = 2;
        private const byte from_local = 3;

        /// <summary>
        /// The pairs of a global alignment of <paramref name="n"/> against <paramref name="m"/> items that maximises the sum
        /// of <paramref name="score"/> over its pairs; a score of 0 or less means the two may not pair. In order.
        /// </summary>
        private static List<(int A, int B)> align(int n, int m, Func<int, int, double> score)
        {
            var result = new List<(int, int)>();

            if (n == 0 || m == 0)
                return result;

            // The band: every cell when there are few enough, else a diagonal strip wide enough to stay connected.
            int width = (long)n * m <= MAX_CELLS ? m : (int)Math.Max(MAX_CELLS / (2L * n), m / n + 2);

            int[] first = new int[n + 1];
            int[] last = new int[n + 1];
            byte[][] direction = new byte[n + 1][];

            double[] previous = new double[m + 1];
            double[] current = new double[m + 1];

            for (int i = 0; i <= n; i++)
            {
                int centre = (int)((long)i * m / n);
                first[i] = i == 0 ? 0 : Math.Max(0, centre - width);
                last[i] = i == n ? m : Math.Min(m, centre + width);
                direction[i] = new byte[last[i] - first[i] + 1];

                for (int j = first[i]; j <= last[i]; j++)
                {
                    if (i == 0 && j == 0)
                    {
                        current[0] = 0;
                        continue;
                    }

                    double best = double.NegativeInfinity;
                    byte from = 0;

                    if (i > 0 && j >= first[i - 1] && j <= last[i - 1])
                    {
                        best = previous[j];
                        from = from_upload;
                    }

                    if (j > first[i] && current[j - 1] > best)
                    {
                        best = current[j - 1];
                        from = from_local;
                    }

                    if (i > 0 && j > 0 && j - 1 >= first[i - 1] && j - 1 <= last[i - 1] && !double.IsNegativeInfinity(previous[j - 1]))
                    {
                        double pair = score(i - 1, j - 1);

                        if (pair > 0 && previous[j - 1] + pair >= best)
                        {
                            best = previous[j - 1] + pair;
                            from = from_pair;
                        }
                    }

                    current[j] = best;
                    direction[i][j - first[i]] = from;
                }

                (previous, current) = (current, previous);
                Array.Fill(current, double.NegativeInfinity);
            }

            int a = n;
            int b = m;

            while (a > 0 || b > 0)
            {
                switch (direction[a][b - first[a]])
                {
                    case from_pair:
                        result.Add((a - 1, b - 1));
                        a--;
                        b--;
                        break;

                    case from_upload:
                        a--;
                        break;

                    default:
                        b--;
                        break;
                }
            }

            result.Reverse();
            return result;
        }

        /// <summary>
        /// The runs of an alignment: each pair with the same text, and what lies between two of them read as splits, joins,
        /// changed items, additions and removals. A pair of different texts the alignment found is only a hint there, so a
        /// line that is half of a split is still read as the split.
        /// </summary>
        /// <param name="a">The upload's side.</param>
        /// <param name="b">The local copy's side.</param>
        /// <param name="pairs">The alignment's pairs, in order.</param>
        /// <param name="pairByPosition">Whether what is left between two pairs pairs in order when both sides have as many.</param>
        private static IReadOnlyList<AlignedRun> resolve(Side a, Side b, List<(int A, int B)> pairs, bool pairByPosition)
        {
            var runs = new List<AlignedRun>();
            var similar = new HashSet<(int, int)>();
            int nextA = 0;
            int nextB = 0;

            foreach (var (i, j) in pairs)
            {
                if (!string.Equals(a.Text[i], b.Text[j], StringComparison.Ordinal))
                {
                    similar.Add((i, j));
                    continue;
                }

                resolveGap(a, b, nextA, i, nextB, j, similar, pairByPosition, runs);
                runs.Add(new AlignedRun(AlignmentKind.Same, i, 1, j, 1));

                nextA = i + 1;
                nextB = j + 1;
            }

            resolveGap(a, b, nextA, a.Count, nextB, b.Count, similar, pairByPosition, runs);
            return joinRuns(runs);
        }

        private static void resolveGap(Side a, Side b, int i, int endA, int j, int endB, HashSet<(int, int)> similar, bool pairByPosition, List<AlignedRun> runs)
        {
            while (i < endA && j < endB)
            {
                if (joinedEquals(a, i, b, j, endB, out int splitInto))
                {
                    runs.Add(new AlignedRun(AlignmentKind.Split, i, 1, j, splitInto));
                    i++;
                    j += splitInto;
                    continue;
                }

                if (joinedEquals(b, j, a, i, endA, out int joinedFrom))
                {
                    runs.Add(new AlignedRun(AlignmentKind.Merged, i, joinedFrom, j, 1));
                    i += joinedFrom;
                    j++;
                    continue;
                }

                if (similar.Contains((i, j)) || overlaps(a, i, b, j) || (pairByPosition && endA - i == endB - j))
                {
                    runs.Add(new AlignedRun(AlignmentKind.Changed, i, 1, j, 1));
                    i++;
                    j++;
                    continue;
                }

                if (b.Start[j] < a.Start[i])
                    runs.Add(new AlignedRun(AlignmentKind.Added, i, 0, j++, 1));
                else
                    runs.Add(new AlignedRun(AlignmentKind.Removed, i++, 1, j, 0));
            }

            while (i < endA)
                runs.Add(new AlignedRun(AlignmentKind.Removed, i++, 1, j, 0));

            while (j < endB)
                runs.Add(new AlignedRun(AlignmentKind.Added, i, 0, j++, 1));
        }

        /// <summary>
        /// Whether <paramref name="one"/>'s item <paramref name="i"/>, without spaces, is two or more consecutive items of
        /// <paramref name="many"/> from <paramref name="j"/> joined without spaces; <paramref name="count"/> is how many.
        /// </summary>
        private static bool joinedEquals(Side one, int i, Side many, int j, int end, out int count)
        {
            string target = one.Compact[i];
            int matched = 0;
            count = 0;

            for (int k = j; k < end && matched < target.Length; k++)
            {
                string piece = many.Compact[k];

                // A piece that is only punctuation may stand between two others.
                if ((piece.Length == 0 && (matched == 0 || string.IsNullOrWhiteSpace(many.Text[k]))) || matched + piece.Length > target.Length || string.CompareOrdinal(target, matched, piece, 0, piece.Length) != 0)
                    return false;

                matched += piece.Length;
                count = k - j + 1;
            }

            return matched == target.Length && target.Length > 0 && count >= 2;
        }

        /// <summary>Whether the two items' spans overlap, or they start together.</summary>
        private static bool overlaps(Side a, int i, Side b, int j)
            => (a.Start[i] < b.End[j] && b.Start[j] < a.End[i]) || Math.Abs(a.Start[i] - b.Start[j]) <= ReviewChangeConverter.TOLERANCE_MS;

        /// <summary>Consecutive additions, and consecutive removals, become one run each.</summary>
        private static IReadOnlyList<AlignedRun> joinRuns(List<AlignedRun> runs)
        {
            var joined = new List<AlignedRun>(runs.Count);

            foreach (var run in runs)
            {
                if (joined.Count > 0 && joined[^1] is var last && last.Kind == run.Kind)
                {
                    if (run.Kind == AlignmentKind.Removed && last.Upload + last.UploadCount == run.Upload)
                    {
                        joined[^1] = last with { UploadCount = last.UploadCount + 1 };
                        continue;
                    }

                    if (run.Kind == AlignmentKind.Added && last.Local + last.LocalCount == run.Local)
                    {
                        joined[^1] = last with { LocalCount = last.LocalCount + 1 };
                        continue;
                    }
                }

                joined.Add(run);
            }

            return joined;
        }

        /// <summary>One side of an alignment: each item's text, its text without spaces, and its span.</summary>
        private sealed class Side
        {
            public required string[] Text { get; init; }
            public required string[] Compact { get; init; }
            public required double[] Start { get; init; }
            public required double[] End { get; init; }

            public int Count => Text.Length;

            public static Side Of(IReadOnlyList<LyricLine> lines) => new Side
            {
                Text = lines.Select(l => l.RawText).ToArray(),
                Compact = lines.Select(l => compact(l.RawText)).ToArray(),
                Start = lines.Select(l => l.StartTime).ToArray(),
                End = lines.Select(l => Math.Max(l.SingEndTime, l.StartTime)).ToArray(),
            };

            public static Side Of(IReadOnlyList<TimedUnit> units, bool ignorePunctuation) => new Side
            {
                Text = units.Select(u => u.Text).ToArray(),
                Compact = units.Select(u => compact(u.Text, ignorePunctuation)).ToArray(),
                Start = units.Select(u => u.StartTime).ToArray(),
                End = units.Select(u => Math.Max(u.EndTime, u.StartTime)).ToArray(),
            };

            private static string compact(string text, bool ignorePunctuation = false)
                => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && !(ignorePunctuation && Typeability.IsPunctuation(c))));
        }
    }

    /// <summary>What happened to a run of lines (or words) between the upload and the local copy.</summary>
    public enum AlignmentKind
    {
        /// <summary>One item, the same text on both sides.</summary>
        Same,

        /// <summary>One item, its text changed.</summary>
        Changed,

        /// <summary>Upload items with no counterpart. <see cref="AlignedRun.Local"/> is where they stood in the local copy.</summary>
        Removed,

        /// <summary>Local items with no counterpart. <see cref="AlignedRun.Upload"/> is the upload item they come before.</summary>
        Added,

        /// <summary>One upload item became several consecutive local ones with the same text between them.</summary>
        Split,

        /// <summary>Several consecutive upload items became one local one with the same text.</summary>
        Merged,
    }

    /// <summary>
    /// A run of an alignment: <paramref name="UploadCount"/> items from <paramref name="Upload"/> in the upload against
    /// <paramref name="LocalCount"/> items from <paramref name="Local"/> in the local copy. A count of 0 leaves its index
    /// as the position the run sits at on that side.
    /// </summary>
    public readonly record struct AlignedRun(AlignmentKind Kind, int Upload, int UploadCount, int Local, int LocalCount);
}
