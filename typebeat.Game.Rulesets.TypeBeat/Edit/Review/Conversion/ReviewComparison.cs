// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// The lines of an uploaded chart paired with the lines of an edited copy of it (<see cref="LyricAlignment"/>), each pair
    /// with its words and every time the two can be compared at.
    /// </summary>
    internal sealed class ReviewComparison
    {
        public readonly IReadOnlyList<LyricLine> Upload;
        public readonly IReadOnlyList<LyricLine> Copy;

        /// <summary>One for each run of lines, in order.</summary>
        public readonly IReadOnlyList<ReviewMatch> Matches;

        /// <param name="upload">The upload's lines, in the editor's order.</param>
        /// <param name="copy">The copy's lines, in the editor's order.</param>
        /// <param name="timesWords">Whether the words of an uploaded line are timed on both sides, rather than spread over the line by the loader.</param>
        public ReviewComparison(IReadOnlyList<LyricLine> upload, IReadOnlyList<LyricLine> copy, Func<int, bool> timesWords)
        {
            Upload = upload;
            Copy = copy;
            Matches = LyricAlignment.AlignLines(upload, copy).Select(run => match(run, timesWords)).ToArray();
        }

        /// <summary>
        /// The amount most of <paramref name="points"/> moved by, beyond <paramref name="baseShift"/>, to the nearest
        /// millisecond, and how many moved by it. A tie goes to the smaller amount, so "unchanged" wins a tie.
        /// </summary>
        public static (double Shift, int Count)? Dominant(IReadOnlyList<(double Upload, double Copy)> points, double baseShift = 0)
        {
            if (points.Count == 0)
                return null;

            var counts = new Dictionary<double, int>();

            foreach (var (upload, copy) in points)
            {
                double key = Math.Round(copy - upload - baseShift);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            var best = counts.OrderByDescending(c => c.Value).ThenBy(c => Math.Abs(c.Key)).ThenBy(c => c.Key).First();
            return (best.Key, best.Value);
        }

        /// <summary>
        /// How much of the two charts is the same: words, original script and backing vocals that read alike, and times that
        /// are equal. Times that are all off by one amount count too, but for less than if they were equal.
        /// </summary>
        public int Agreement()
        {
            var points = Matches.SelectMany(m => m.Points).ToArray();
            int inPlace = points.Count(p => !ReviewChangeConverter.Moved(p.Copy - p.Upload));
            int movedAlike = Dominant(points) is { } shift ? shift.Count - 1 : 0;

            return Math.Max(inPlace, movedAlike) + Matches.Where(m => m.WordRuns != null).Sum(match =>
            {
                var upload = Upload[match.Run.Upload];
                var copy = Copy[match.Run.Local];

                return match.WordRuns!.Count(w => w.Kind == AlignmentKind.Same)
                       + (TypeBeatEditorOperations.OriginalCaption(upload) == TypeBeatEditorOperations.OriginalCaption(copy) ? 1 : 0)
                       + (BackingVocals.SpellOut(upload.BackingVocals) == BackingVocals.SpellOut(copy.BackingVocals) ? 1 : 0);
            });
        }

        private ReviewMatch match(AlignedRun run, Func<int, bool> timesWords)
        {
            if (run.UploadCount == 0 || run.LocalCount == 0)
                return new ReviewMatch(run, Array.Empty<ReviewWordPair>(), null, false, Array.Empty<(double, double)>());

            var words = WordsOf(run, Upload, Copy, out var wordRuns);
            bool compareWords = Enumerable.Range(run.Upload, run.UploadCount).All(timesWords);

            return new ReviewMatch(run, words, wordRuns, compareWords, points(run, compareWords ? words : Array.Empty<ReviewWordPair>()));
        }

        /// <summary>
        /// The words of a run of paired lines, paired. Of lines that were split or joined, only when both sides hold the same
        /// words in the same order.
        /// </summary>
        /// <param name="run">The run.</param>
        /// <param name="upload">The upload's lines.</param>
        /// <param name="copy">The copy's lines.</param>
        /// <param name="wordRuns">How one line's words became the other's, or null for lines that were split or joined.</param>
        public static IReadOnlyList<ReviewWordPair> WordsOf(AlignedRun run, IReadOnlyList<LyricLine> upload, IReadOnlyList<LyricLine> copy, out IReadOnlyList<AlignedRun>? wordRuns)
        {
            wordRuns = null;

            if (run.UploadCount == 1 && run.LocalCount == 1)
            {
                wordRuns = LyricAlignment.AlignWords(upload[run.Upload].Units, copy[run.Local].Units);

                return wordRuns.Where(w => w.Kind == AlignmentKind.Same || w.Kind == AlignmentKind.Changed)
                               .Select(w => new ReviewWordPair(run.Upload, w.Upload, run.Local, w.Local, w.Kind == AlignmentKind.Changed)).ToArray();
            }

            var from = wordsOf(upload, run.Upload, run.UploadCount);
            var to = wordsOf(copy, run.Local, run.LocalCount);

            if (from.Count != to.Count || from.Zip(to).Any(p => upload[p.First.Line].Units[p.First.Word].Text != copy[p.Second.Line].Units[p.Second.Word].Text))
                return Array.Empty<ReviewWordPair>();

            return from.Zip(to).Select(p => new ReviewWordPair(p.First.Line, p.First.Word, p.Second.Line, p.Second.Word, false)).ToArray();
        }

        private static List<(int Line, int Word)> wordsOf(IReadOnlyList<LyricLine> lines, int first, int count)
            => Enumerable.Range(first, count).SelectMany(l => Enumerable.Range(0, lines[l].Units.Count).Select(w => (l, w))).ToList();

        /// <summary>Every time of a run, as it is in the upload and in the copy.</summary>
        private List<(double Upload, double Copy)> points(AlignedRun run, IReadOnlyList<ReviewWordPair> words)
        {
            var points = new List<(double, double)>
            {
                (Upload[run.Upload].StartTime, Copy[run.Local].StartTime),
                (Upload[run.Upload + run.UploadCount - 1].SingEndTime, Copy[run.Local + run.LocalCount - 1].SingEndTime),
            };

            foreach (var pair in words)
            {
                var a = Upload[pair.UploadLine].Units[pair.UploadWord];
                var b = Copy[pair.CopyLine].Units[pair.CopyWord];

                points.Add((a.StartTime, b.StartTime));
                points.Add((a.EndTime, b.EndTime));

                if (a.SyllableBoundaries.Count == b.SyllableBoundaries.Count)
                    points.AddRange(a.SyllableBoundaries.Zip(b.SyllableBoundaries));

                if (a.Pauses.Count == b.Pauses.Count)
                {
                    foreach (var (first, second) in a.Pauses.Zip(b.Pauses))
                    {
                        points.Add((first.StartTime, second.StartTime));
                        points.Add((first.EndTime, second.EndTime));
                    }
                }

                var holdsA = HeldWord.UsableHolds(a);
                var holdsB = HeldWord.UsableHolds(b);

                if (holdsA.Count != holdsB.Count || holdsA.Zip(holdsB).Any(h => h.First.Char != h.Second.Char))
                    continue;

                foreach (var (first, second) in holdsA.Zip(holdsB))
                {
                    points.Add((first.StartTime, second.StartTime));
                    points.Add((first.EndTime, second.EndTime));

                    if (first.Ticks.Count == second.Ticks.Count)
                        points.AddRange(first.Ticks.Zip(second.Ticks));
                }
            }

            return points;
        }
    }

    /// <summary>Two words that are the same one on both sides, <paramref name="Retyped"/> when their text differs.</summary>
    internal readonly record struct ReviewWordPair(int UploadLine, int UploadWord, int CopyLine, int CopyWord, bool Retyped);

    /// <summary>What became of a run of lines.</summary>
    /// <param name="run">The lines on each side.</param>
    /// <param name="words">Their words, paired. None for lines only one side has.</param>
    /// <param name="wordRuns">How one line's words became the other's, or null when the run is not one line on each side.</param>
    /// <param name="timesWords">Whether the words' times are compared.</param>
    /// <param name="points">Every time compared, in the upload and in the copy.</param>
    internal sealed class ReviewMatch(AlignedRun run, IReadOnlyList<ReviewWordPair> words, IReadOnlyList<AlignedRun>? wordRuns, bool timesWords,
                                      IReadOnlyList<(double Upload, double Copy)> points)
    {
        public readonly AlignedRun Run = run;
        public readonly IReadOnlyList<ReviewWordPair> Words = words;
        public readonly IReadOnlyList<AlignedRun>? WordRuns = wordRuns;
        public readonly bool TimesWords = timesWords;
        public readonly IReadOnlyList<(double Upload, double Copy)> Points = points;

        public bool IsPair => Run.UploadCount > 0 && Run.LocalCount > 0;

        /// <summary>How far most of the line's points moved beyond the whole map's move; 0 for no move of its own.</summary>
        public double OwnShift;
    }
}
