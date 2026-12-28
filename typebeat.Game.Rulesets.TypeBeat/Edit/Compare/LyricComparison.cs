// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Compare
{
    /// <summary>How a word differs between two compared difficulties.</summary>
    public enum WordChange
    {
        /// <summary>The other difficulty sings the same word at the same time.</summary>
        None,

        /// <summary>Freestyle characters stand in for the other difficulty's words, over the same time.</summary>
        Freestyle,

        /// <summary>Any other difference: the text, the time, the marks, or a word the other difficulty hasn't got.</summary>
        Other,
    }

    /// <summary>One word of a compared difficulty.</summary>
    public sealed class ComparedWord
    {
        /// <summary>The line it is on, as an index into <see cref="ComparedSide.Lines"/>.</summary>
        public required int Line { get; init; }

        /// <summary>
        /// Its index among the line's words, or that of its first piece among the line's backing vocals. -1 stands for a line
        /// with no words to type, which is compared whole.
        /// </summary>
        public required int Index { get; init; }

        /// <summary>The text as it is typed, freestyle markers included.</summary>
        public required string Text { get; init; }

        public required double StartTime { get; init; }

        public required double EndTime { get; init; }

        public WordChange Change { get; internal set; }

        internal TimedUnit? Unit { get; init; }

        internal IReadOnlyList<BackingVocal> Pieces { get; init; } = Array.Empty<BackingVocal>();
    }

    /// <summary>One of the two compared difficulties.</summary>
    public sealed class ComparedSide
    {
        private readonly ComparedWord[][] onLine;

        public IReadOnlyList<LyricLine> Lines { get; }

        /// <summary>Every word, in the order they are sung.</summary>
        public IReadOnlyList<ComparedWord> Words { get; }

        /// <summary>The words of a line, in the line's own order.</summary>
        public IReadOnlyList<ComparedWord> WordsOf(int line) => onLine[line];

        internal ComparedSide(IReadOnlyList<LyricLine> lines, bool backingVocals)
        {
            Lines = lines;
            onLine = lines.Select((line, i) => (backingVocals ? backingWords(line, i) : typedWords(line, i)).ToArray()).ToArray();
            Words = onLine.SelectMany(words => words).OrderBy(word => word.StartTime).ThenBy(word => word.EndTime).ToArray();
        }

        private static IEnumerable<ComparedWord> typedWords(LyricLine line, int index)
        {
            if (line.Units.Count == 0)
            {
                return new[]
                {
                    new ComparedWord { Line = index, Index = -1, Text = line.Original ?? line.RawText, StartTime = line.StartTime, EndTime = line.EndTime }
                };
            }

            return line.Units.Select((unit, i) => new ComparedWord
            {
                Line = index,
                Index = i,
                Text = unit.Text,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Unit = unit,
            });
        }

        private static IEnumerable<ComparedWord> backingWords(LyricLine line, int index)
        {
            var words = line.BackingVocals;

            for (int head = 0; head < words.Count;)
            {
                int tail = BackingVocals.RunEnd(words, head);
                var pieces = words.Skip(head).Take(tail - head + 1).ToArray();

                yield return new ComparedWord
                {
                    Line = index,
                    Index = head,
                    Text = string.Concat(pieces.Select(piece => piece.Text)),
                    StartTime = pieces[0].StartTime,
                    EndTime = pieces[^1].EndTime,
                    Pieces = pieces,
                };

                head = tail + 1;
            }
        }
    }

    /// <summary>
    /// Lines of the two difficulties that belong together, however each one breaks them up. Either list can be empty.
    /// </summary>
    /// <param name="Open">Indices into the open difficulty's lines.</param>
    /// <param name="Other">Indices into the other difficulty's lines.</param>
    /// <param name="Changed">Whether any of their words differs.</param>
    /// <param name="StartTime">When the first of the lines starts.</param>
    public sealed record ComparedLines(IReadOnlyList<int> Open, IReadOnlyList<int> Other, bool Changed, double StartTime);

    /// <summary>
    /// What differs between two difficulties of a song, word by word. Words are paired by when they are sung, so where a line
    /// starts, ends or breaks makes no difference.
    /// </summary>
    public sealed class LyricComparison
    {
        /// <summary>How far apart two times can be and still count as the same.</summary>
        public const double TOLERANCE_MS = 30;

        /// <summary>How long two words must overlap to be taken as standing in the same place.</summary>
        private const double min_overlap_ms = 15;

        public ComparedSide Open { get; }

        public ComparedSide Other { get; }

        public bool ComparesBackingVocals { get; }

        /// <summary>The lines of both difficulties, in the order they are sung.</summary>
        public IReadOnlyList<ComparedLines> Lines { get; }

        /// <param name="open">The open difficulty's lines, in order.</param>
        /// <param name="other">The other difficulty's lines, in order.</param>
        /// <param name="backingVocals">Whether to compare the backing vocals rather than the typed words.</param>
        /// <param name="originals">Whether a word written differently in the song's own script counts as different too.</param>
        public LyricComparison(IReadOnlyList<LyricLine> open, IReadOnlyList<LyricLine> other, bool backingVocals = false, bool originals = false)
        {
            Open = new ComparedSide(open, backingVocals);
            Other = new ComparedSide(other, backingVocals);
            ComparesBackingVocals = backingVocals;

            var links = new LineLinks(open.Count, other.Count);
            var paired = new HashSet<ComparedWord>();

            pairUnchanged(links, paired, originals);
            pairChanged(links, paired);
            groupTheRest(links, paired);

            Lines = links.Groups()
                         .Where(group => group.Open.Any(line => Open.WordsOf(line).Count > 0) || group.Other.Any(line => Other.WordsOf(line).Count > 0))
                         .Select(group => new ComparedLines(group.Open, group.Other,
                             group.Open.Any(line => Open.WordsOf(line).Any(isChanged)) || group.Other.Any(line => Other.WordsOf(line).Any(isChanged)),
                             group.Open.Select(line => open[line].StartTime).Concat(group.Other.Select(line => other[line].StartTime)).Min()))
                         .OrderBy(group => group.StartTime)
                         .ToArray();

            static bool isChanged(ComparedWord word) => word.Change != WordChange.None;
        }

        /// <summary>The lines that belong together with <paramref name="line"/> of the open difficulty, itself among them, or null when it has no such line.</summary>
        public ComparedLines? LinesWith(LyricLine line)
        {
            for (int i = 0; i < Open.Lines.Count; i++)
            {
                if (ReferenceEquals(Open.Lines[i], line))
                    return Lines.FirstOrDefault(lines => lines.Open.Contains(i));
            }

            return null;
        }

        /// <summary>Whether a word lights up, given whether the freestyle swaps are hidden.</summary>
        public static bool IsLit(WordChange change, bool hideFreestyle) => change == WordChange.Other || (change == WordChange.Freestyle && !hideFreestyle);

        /// <summary>
        /// The times to step through, in order: the start of every run of lit words with no unlit one in between.
        /// </summary>
        public IReadOnlyList<double> Stops(bool hideFreestyle)
        {
            var stops = new List<double>();

            foreach (var lines in Lines)
            {
                bool running = false;

                foreach (var word in lines.Open.SelectMany(Open.WordsOf).Concat(lines.Other.SelectMany(Other.WordsOf)).OrderBy(word => word.StartTime))
                {
                    bool lit = IsLit(word.Change, hideFreestyle);

                    if (lit && !running)
                        stops.Add(word.StartTime);

                    running = lit;
                }
            }

            stops.Sort();
            return stops;
        }

        /// <summary>Words both difficulties have, at the same time and with the same marks.</summary>
        private void pairUnchanged(LineLinks links, HashSet<ComparedWord> paired, bool originals)
        {
            int from = 0;

            foreach (var word in Open.Words)
            {
                while (from < Other.Words.Count && Other.Words[from].StartTime < word.StartTime - TOLERANCE_MS)
                    from++;

                ComparedWord? match = null;

                // A line without words goes by its text alone, as the times it has are the line's own.
                if (word.Index < 0)
                    match = Other.Words.FirstOrDefault(other => other.Index < 0 && !paired.Contains(other) && other.Text == word.Text && word.StartTime < other.EndTime && other.StartTime < word.EndTime);

                for (int i = from; word.Index >= 0 && i < Other.Words.Count && Other.Words[i].StartTime <= word.StartTime + TOLERANCE_MS; i++)
                {
                    var other = Other.Words[i];

                    if (!paired.Contains(other) && isSame(word, other, originals)
                        && (match == null || Math.Abs(other.StartTime - word.StartTime) < Math.Abs(match.StartTime - word.StartTime)))
                        match = other;
                }

                if (match == null)
                    continue;

                paired.Add(word);
                paired.Add(match);
                links.Join(word, match);
            }
        }

        /// <summary>Words both difficulties have in the same place, which are timed or marked differently.</summary>
        private void pairChanged(LineLinks links, HashSet<ComparedWord> paired)
        {
            var pairs = overlapping(paired)
                        .Where(pair => pair.Open.Text == pair.Other.Text && !isAllFreestyle(pair.Open))
                        .OrderBy(pair => Math.Abs(pair.Open.StartTime - pair.Other.StartTime) + Math.Abs(pair.Open.EndTime - pair.Other.EndTime))
                        .ToArray();

            foreach (var (open, other) in pairs)
            {
                if (paired.Contains(open) || paired.Contains(other))
                    continue;

                paired.Add(open);
                paired.Add(other);
                open.Change = other.Change = WordChange.Other;
                links.Join(open, other);
            }
        }

        /// <summary>Everything else, taken together with what the other difficulty has over the same time.</summary>
        private void groupTheRest(LineLinks links, HashSet<ComparedWord> paired)
        {
            var groups = new DisjointSets<ComparedWord>();

            foreach (var word in Open.Words.Concat(Other.Words).Where(word => !paired.Contains(word)))
                groups.Add(word);

            foreach (var (open, other) in overlapping(paired))
            {
                groups.Join(open, other);
                links.Join(open, other);
            }

            var openWords = Open.Words.ToHashSet();

            foreach (var group in groups.Sets())
            {
                var open = group.Where(openWords.Contains).ToArray();
                var other = group.Where(word => !openWords.Contains(word)).ToArray();
                var change = isFreestyleSwap(open, other) ? WordChange.Freestyle : WordChange.Other;

                foreach (var word in group)
                    word.Change = change;
            }
        }

        /// <summary>The unpaired words of the two difficulties that are sung over the same time.</summary>
        private IEnumerable<(ComparedWord Open, ComparedWord Other)> overlapping(HashSet<ComparedWord> paired)
        {
            var open = Open.Words.Where(word => !paired.Contains(word)).ToArray();
            var other = Other.Words.Where(word => !paired.Contains(word)).ToArray();

            // Voices can overlap within a difficulty, so the ends are not in order.
            double[] endsBy = new double[other.Length];

            for (int i = 0; i < other.Length; i++)
                endsBy[i] = i == 0 ? other[i].EndTime : Math.Max(endsBy[i - 1], other[i].EndTime);

            int from = 0;

            foreach (var word in open)
            {
                while (from < other.Length && endsBy[from] < word.StartTime)
                    from++;

                for (int i = from; i < other.Length && other[i].StartTime <= word.EndTime; i++)
                {
                    if (areOverlapping(word, other[i]))
                        yield return (word, other[i]);
                }
            }
        }

        private static bool areOverlapping(ComparedWord a, ComparedWord b)
        {
            double shorter = Math.Min(a.EndTime - a.StartTime, b.EndTime - b.StartTime);
            return Math.Min(a.EndTime, b.EndTime) - Math.Max(a.StartTime, b.StartTime) >= Math.Min(min_overlap_ms, shorter / 2);
        }

        private static bool isSame(ComparedWord a, ComparedWord b, bool originals)
        {
            if (b.Index < 0 || a.Text != b.Text || !isSameTime(a.StartTime, b.StartTime) || !isSameTime(a.EndTime, b.EndTime))
                return false;

            if (a.Unit == null || b.Unit == null)
                return hasSamePieces(a.Pieces, b.Pieces);

            return hasSameMarks(a.Unit, b.Unit) && (!originals || (a.Unit.Original ?? a.Text) == (b.Unit.Original ?? b.Text));
        }

        private static bool isSameTime(double a, double b) => Math.Abs(a - b) <= TOLERANCE_MS;

        private static bool hasSamePieces(IReadOnlyList<BackingVocal> a, IReadOnlyList<BackingVocal> b)
            => a.Count == b.Count && a.Zip(b).All(pair => pair.First.Text == pair.Second.Text && isSameTime(pair.First.StartTime, pair.Second.StartTime));

        private static bool hasSameMarks(TimedUnit a, TimedUnit b)
        {
            if (a.SyllableBoundaries.Count != b.SyllableBoundaries.Count || a.Pauses.Count != b.Pauses.Count)
                return false;

            if (!areSameTimes(a.SyllableBoundaries, b.SyllableBoundaries) || !SyllableSegments.SplitsFor(a).SequenceEqual(SyllableSegments.SplitsFor(b)))
                return false;

            if (!a.Pauses.Zip(b.Pauses).All(pair => pair.First.SplitChar == pair.Second.SplitChar
                                                    && isSameTime(pair.First.StartTime, pair.Second.StartTime) && isSameTime(pair.First.EndTime, pair.Second.EndTime)))
                return false;

            var holds = HeldWord.UsableHolds(a);
            var otherHolds = HeldWord.UsableHolds(b);

            return holds.Count == otherHolds.Count
                   && holds.Zip(otherHolds).All(pair => pair.First.Char == pair.Second.Char
                                                        && isSameTime(pair.First.StartTime, pair.Second.StartTime) && isSameTime(pair.First.EndTime, pair.Second.EndTime)
                                                        && areSameTimes(HoldTicks.UsableTicks(pair.First), HoldTicks.UsableTicks(pair.Second)));
        }

        private static bool areSameTimes(IReadOnlyList<double> a, IReadOnlyList<double> b) => a.Count == b.Count && a.Zip(b).All(pair => isSameTime(pair.First, pair.Second));

        private static bool isFreestyleSwap(IReadOnlyList<ComparedWord> open, IReadOnlyList<ComparedWord> other)
        {
            if (open.Count == 0 || other.Count == 0 || !open.Concat(other).Any(isFreestyle))
                return false;

            if (!isSameTime(open.Min(word => word.StartTime), other.Min(word => word.StartTime)) || !isSameTime(open.Max(word => word.EndTime), other.Max(word => word.EndTime)))
                return false;

            // The same words, so what differs is their timing, marks or punctuation.
            if (open.Select(cellsOf).SequenceEqual(other.Select(cellsOf)))
                return false;

            string openText = string.Concat(open.Select(cellsOf));
            string otherText = string.Concat(other.Select(cellsOf));

            return fits(openText, otherText) || fits(otherText, openText) || (isCovered(open, other) && isCovered(other, open));
        }

        /// <summary>What there is to type of a word, without its punctuation.</summary>
        private static string cellsOf(ComparedWord word) => string.Concat(word.Text.Where(Typeability.IsCell));

        private static bool isFreestyle(ComparedWord word) => word.Unit != null && word.Text.Any(Typeability.IsFreestyle);

        private static bool isAllFreestyle(ComparedWord word) => isFreestyle(word) && cellsOf(word).All(Typeability.IsFreestyle);

        /// <summary>Whether <paramref name="text"/> reads as <paramref name="pattern"/> with something in place of each run of freestyle characters.</summary>
        private static bool fits(string text, string pattern)
        {
            // Every position of the text that the pattern so far can end on.
            var reached = new HashSet<int> { 0 };

            for (int i = 0; i < pattern.Length; i++)
            {
                if (!Typeability.IsFreestyle(pattern[i]))
                {
                    reached = reached.Where(at => at < text.Length && text[at] == pattern[i]).Select(at => at + 1).ToHashSet();
                    continue;
                }

                while (i + 1 < pattern.Length && Typeability.IsFreestyle(pattern[i + 1]))
                    i++;

                if (reached.Count > 0)
                    reached = Enumerable.Range(reached.Min() + 1, Math.Max(0, text.Length - reached.Min())).ToHashSet();
            }

            return reached.Contains(text.Length);
        }

        /// <summary>Whether every plain word of <paramref name="words"/> has nothing but freestyle characters over it in <paramref name="other"/>.</summary>
        private static bool isCovered(IReadOnlyList<ComparedWord> words, IReadOnlyList<ComparedWord> other) => words.Where(word => !isFreestyle(word)).All(word =>
        {
            var over = other.Where(o => areOverlapping(word, o)).ToArray();

            return over.Length > 0 && over.All(isAllFreestyle)
                                   && over.Min(o => o.StartTime) <= word.StartTime + TOLERANCE_MS && over.Max(o => o.EndTime) >= word.EndTime - TOLERANCE_MS;
        });

        /// <summary>Which lines of the two difficulties go together: those that share a word, or have different ones in the same place.</summary>
        private sealed class LineLinks
        {
            private readonly DisjointSets<(bool Other, int Line)> sets = new DisjointSets<(bool, int)>();

            public LineLinks(int openLines, int otherLines)
            {
                for (int i = 0; i < openLines; i++)
                    sets.Add((false, i));

                for (int i = 0; i < otherLines; i++)
                    sets.Add((true, i));
            }

            public void Join(ComparedWord open, ComparedWord other) => sets.Join((false, open.Line), (true, other.Line));

            public IEnumerable<(IReadOnlyList<int> Open, IReadOnlyList<int> Other)> Groups()
                => sets.Sets().Select(set => ((IReadOnlyList<int>)set.Where(line => !line.Other).Select(line => line.Line).Order().ToArray(),
                    (IReadOnlyList<int>)set.Where(line => line.Other).Select(line => line.Line).Order().ToArray()));
        }

        private sealed class DisjointSets<T>
            where T : notnull
        {
            private readonly Dictionary<T, T> parents = new Dictionary<T, T>();

            public void Add(T item) => parents[item] = item;

            public void Join(T a, T b) => parents[rootOf(a)] = rootOf(b);

            public IEnumerable<IReadOnlyList<T>> Sets() => parents.Keys.ToArray().GroupBy(rootOf).Select(set => set.ToArray());

            private T rootOf(T item)
            {
                while (!EqualityComparer<T>.Default.Equals(parents[item], item))
                    item = parents[item] = parents[parents[item]];

                return item;
            }
        }
    }
}
