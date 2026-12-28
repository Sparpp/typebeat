// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// Finds the other words of a mapset with the mistake a flag was placed on.
    /// <list type="bullet">
    /// <item>How a word is split: every copy of the word that is split as the flagged one is now.</item>
    /// <item>How it is timed: the word in every line with the same words, when it is timed alike there, and the same word at
    /// the same moment of another difficulty, whatever else is in its line.</item>
    /// </list>
    /// Capitals and the marks round a word make no difference.
    /// </summary>
    internal static class ReviewRepeatFinder
    {
        /// <summary>Two timings this close are the same.</summary>
        public const double SAME_MS = 10;

        public static ReviewRepeats? Find(APIMapReviewFlag flag, IReadOnlyList<ReviewChangeDifficulty> difficulties, IReadOnlyList<APIMapReviewFlag> said, CancellationToken cancellationToken)
        {
            var kind = ReviewFlags.KindOf(flag);

            if (ReviewFlags.ScopeOf(flag) != ReviewFlagScope.Word || kind == ReviewFlagKind.Other || ReviewFlagDetail.Refusal(flag) != null)
                return null;

            var charts = new List<Chart>(difficulties.Count);

            foreach (var difficulty in difficulties.OrderBy(d => d.OnlineId == flag.BeatmapId ? 0 : 1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                charts.Add(new Chart(difficulty, TypeBeatReviewChangeConverter.HitObjectsOf(difficulty.UploadedText).Select(h => h.Line).ToArray()));
            }

            if (flaggedWord(flag, charts) is not Word flagged || flagged.Core.Length == 0)
                return null;

            var others = charts.SelectMany(wordsOf).Where(w => w != flagged && w.Core == flagged.Core).ToArray();

            // A cut can be at the wrong time as well as at the wrong letter.
            bool split = kind == ReviewFlagKind.Subdivisions && flag.TargetMs == null && flag.Text == null;
            var copies = split ? splitAlike(flag, flagged, others) : timedAlike(flag, flagged, others);

            var flags = copies.Where(c => ReviewFlagDetail.Refusal(c.Flag) == null && !said.Any(f => saysAlready(f, c.Flag, split)))
                              .OrderBy(c => charts.IndexOf(c.Word.Chart)).ThenBy(c => c.Word.LineIndex).ThenBy(c => c.Word.UnitIndex)
                              .Select(c => c.Flag).ToArray();

            string mistake = split
                ? $"split {flag.TargetCount} {(flag.TargetSplit is string asked ? string.Join(',', cutsIn(asked, flagged)) : null)} {flagged.Core}"
                : $"{flag.Kind} {edgeOf(flag)} {flag.BoundaryIndex} {flagged.Core}";

            return flags.Length == 0 ? null : new ReviewRepeats(mistake, flags);
        }

        /// <summary>The copies of a word cut at the same letters as it is now, asked to be cut as it should be.</summary>
        private static IEnumerable<(Word Word, APIMapReviewFlag Flag)> splitAlike(APIMapReviewFlag flag, Word flagged, IEnumerable<Word> others)
        {
            int pieces = flagged.Unit.SyllableBoundaries.Count + 1;
            int[] now = cutsOf(flagged);
            int[]? asked = flag.TargetSplit is string split ? cutsIn(split, flagged) : null;

            // A word that is as the flag asks for has nothing wrong with it, nor have its copies.
            if (flag.TargetCount == pieces || asked?.SequenceEqual(now) == true)
                yield break;

            foreach (var word in others)
            {
                if (word.Unit.SyllableBoundaries.Count + 1 != pieces || !cutsOf(word).SequenceEqual(now))
                    continue;

                var copy = copyOf(flag, word, flag.BoundaryIndex ?? -1);
                copy.TargetCount = flag.TargetCount;

                if (asked != null)
                {
                    // A cut beside a mark that this copy does not have has nowhere to go.
                    if (asked.Any(c => word.CoreStart + c <= 0 || word.CoreStart + c >= word.Unit.Text.Length))
                        continue;

                    var text = new StringBuilder(word.Unit.Text);

                    for (int i = asked.Length - 1; i >= 0; i--)
                        text.Insert(word.CoreStart + asked[i], MapReviewWire.SPLIT_CUT);

                    copy.TargetSplit = text.ToString();
                }

                yield return (word, copy);
            }
        }

        /// <summary>The copies of a word whose flagged edge is at the same wrong time, asked to be where it should be.</summary>
        private static IEnumerable<(Word Word, APIMapReviewFlag Flag)> timedAlike(APIMapReviewFlag flag, Word flagged, IReadOnlyList<Word> others)
        {
            var part = ReviewFlags.PartOf(flag);
            var next = flagged.Next;

            // One flag for the edge two words share names them both.
            bool shared = part == ReviewFlagPart.End && next != null && flag.TargetMs is double met && flag.Text == ReviewChangeText.SharedEdge(flagged.Unit.Text, next.Value.Unit.Text, met);

            var source = new Timing(flagged, flag.BoundaryIndex ?? -1, spotsOf(flagged.Unit, part).ElementAt(flag.BoundaryIndex ?? 0), flag.TargetMs, flag.Text);
            var found = new List<Timing>();

            foreach (var word in others)
            {
                if ((atTheSameMoment(word, source) ?? inTheSameLine(word)) is Timing timing)
                    found.Add(timing);
            }

            // Another difficulty may have a shorter line where one of these is.
            var sung = found.ToArray();

            foreach (var word in others.Except(sung.Select(f => f.Word)))
            {
                if (sung.Select(f => atTheSameMoment(word, f)).FirstOrDefault(t => t != null) is Timing timing)
                    found.Add(timing);
            }

            foreach (var timing in found)
            {
                var copy = copyOf(flag, timing.Word, timing.Cut);
                copy.TargetMs = timing.Target;
                copy.Text = shared ? ReviewChangeText.SharedEdge(timing.Word.Unit.Text, timing.Word.Next!.Value.Unit.Text, timing.Target!.Value) : timing.Text;
                yield return (timing.Word, copy);
            }

            Timing? atTheSameMoment(Word word, Timing other)
                => word.Chart != other.Word.Chart && same(word.Unit.StartTime, other.Word.Unit.StartTime) ? timedAs(word, other.Spot, other.Target, other.Text) : null;

            Timing? inTheSameLine(Word word)
            {
                if (word.UnitIndex != flagged.UnitIndex || !word.Line.Units.Select(u => coreOf(u.Text).Text).SequenceEqual(flagged.Line.Units.Select(u => coreOf(u.Text).Text)))
                    return null;

                double later = measuredFrom(word, part) - measuredFrom(flagged, part);

                if (flag.TargetMs is not double target)
                    return timedAs(word, source.Spot + later, null, flag.Text);

                target = Math.Round(target + later);

                string? text = shared || flag.Text == null ? null : ReviewFlagText.WithTime(flag.Text, target);

                // Which of several times in a comment would move along is not known.
                return !shared && flag.Text != null && text == null ? null : timedAs(word, source.Spot + later, target, text);
            }

            // The word, when it has the flagged edge where the same mistake puts it.
            Timing? timedAs(Word word, double mistake, double? target, string? text)
            {
                var spots = spotsOf(word.Unit, part).Select((time, cut) => (Time: time, Cut: cut)).OrderBy(s => Math.Abs(s.Time - mistake)).ToArray();

                if (spots.Length == 0 || !same(spots[0].Time, mistake))
                    return null;

                // Nearer to where it should be than to the mistake, on a small correction.
                if (target is double right && Math.Abs(spots[0].Time - right) < Math.Abs(spots[0].Time - mistake))
                    return null;

                if (shared && (word.Next is not Word after || after.Core != next!.Value.Core || !same(after.Unit.StartTime - word.Unit.EndTime, next.Value.Unit.StartTime - flagged.Unit.EndTime)))
                    return null;

                return new Timing(word, part == ReviewFlagPart.Boundary ? spots[0].Cut : -1, spots[0].Time, target, text);
            }
        }

        /// <summary>
        /// What a word's edge is timed against within its line: the word before it for its start (the one after it for the first
        /// word, its own end when it is alone), and its own start for its end and its cuts.
        /// </summary>
        private static double measuredFrom(Word word, ReviewFlagPart part)
        {
            var units = word.Line.Units;

            if (part is ReviewFlagPart.End or ReviewFlagPart.Boundary)
                return word.Unit.StartTime;

            if (word.UnitIndex > 0)
                return units[word.UnitIndex - 1].StartTime;

            return units.Count > 1 ? units[1].StartTime : word.Unit.EndTime;
        }

        private static IReadOnlyList<double> spotsOf(TimedUnit unit, ReviewFlagPart part)
        {
            switch (part)
            {
                case ReviewFlagPart.End: return new[] { unit.EndTime };
                case ReviewFlagPart.Boundary: return unit.SyllableBoundaries;
                default: return new[] { unit.StartTime };
            }
        }

        private static bool same(double a, double b) => Math.Abs(a - b) <= SAME_MS;

        /// <summary>Whether <paramref name="said"/> is on the same word and already covers what <paramref name="copy"/> would say.</summary>
        private static bool saysAlready(APIMapReviewFlag said, APIMapReviewFlag copy, bool split)
        {
            if (said.BeatmapId != copy.BeatmapId || said.LineIndex != copy.LineIndex || said.UnitIndex != copy.UnitIndex)
                return false;

            switch (ReviewFlags.KindOf(said))
            {
                case ReviewFlagKind.Subdivisions:
                    return split || edgeOf(copy) == ReviewFlagPart.Boundary;

                case ReviewFlagKind.Early:
                case ReviewFlagKind.Late:
                    return !split && edgeOf(said) == edgeOf(copy) && said.BoundaryIndex == copy.BoundaryIndex;

                default:
                    return false;
            }
        }

        /// <summary>The part of a word a timing flag is about: a whole word is timed by its start.</summary>
        private static ReviewFlagPart edgeOf(APIMapReviewFlag flag) => ReviewFlags.PartOf(flag) is var part && part == ReviewFlagPart.Whole ? ReviewFlagPart.Start : part;

        /// <summary>What <paramref name="flag"/> says without its detail, on <paramref name="word"/>.</summary>
        private static APIMapReviewFlag copyOf(APIMapReviewFlag flag, Word word, int cut)
        {
            var copy = ReviewAnchors.CaptureWord(word.Chart.Lines, word.LineIndex, word.UnitIndex, ReviewFlags.PartOf(flag), cut);

            copy.BeatmapId = word.Chart.Difficulty.OnlineId;
            copy.BeatmapMd5 = word.Chart.Difficulty.Md5.ToLowerInvariant();
            copy.Kind = flag.Kind;
            copy.Severity = flag.Severity;

            // As though it had been picked there, so a kind changed later goes back onto it.
            copy.PickedPart = copy.Part;
            copy.PickedBoundaryIndex = copy.BoundaryIndex;
            copy.PickedAnchorMs = copy.AnchorMs;
            return copy;
        }

        /// <summary>The word <paramref name="flag"/> is on, or null when its difficulty does not have it there.</summary>
        private static Word? flaggedWord(APIMapReviewFlag flag, IReadOnlyList<Chart> charts)
        {
            if (charts.Count == 0 || charts[0].Difficulty.OnlineId != flag.BeatmapId)
                return null;

            var word = new Word(charts[0], flag.LineIndex!.Value, flag.UnitIndex!.Value);
            bool there = word.LineIndex < word.Chart.Lines.Count && word.UnitIndex < word.Line.Units.Count && word.Unit.Text == flag.WordText
                         && (flag.BoundaryIndex ?? -1) < word.Unit.SyllableBoundaries.Count;

            return there ? word : null;
        }

        private static IEnumerable<Word> wordsOf(Chart chart) => chart.Lines.SelectMany((line, l) => line.Units.Select((_, u) => new Word(chart, l, u)));

        /// <summary>The word without the marks round it, in lower case, and where in the text it starts.</summary>
        private static (string Text, int Start) coreOf(string text)
        {
            int start = 0;
            int end = text.Length;

            while (start < end && Typeability.IsPunctuation(text[start]))
                start++;

            while (end > start && Typeability.IsPunctuation(text[end - 1]))
                end--;

            return (text.Substring(start, end - start).ToLowerInvariant(), start);
        }

        /// <summary>Where a word is cut now, counted from its first letter.</summary>
        private static int[] cutsOf(Word word) => SyllableSegments.SplitsFor(word.Unit).Select(c => c - word.CoreStart).ToArray();

        /// <summary>Where <paramref name="split"/> cuts <paramref name="word"/>, counted from its first letter.</summary>
        private static int[] cutsIn(string split, Word word)
        {
            var cuts = new List<int>();
            int letters = 0;

            foreach (char c in split)
            {
                if (c == MapReviewWire.SPLIT_CUT)
                    cuts.Add(letters - word.CoreStart);
                else
                    letters++;
            }

            return cuts.ToArray();
        }

        private sealed class Chart(ReviewChangeDifficulty difficulty, IReadOnlyList<LyricLine> lines)
        {
            public readonly ReviewChangeDifficulty Difficulty = difficulty;
            public readonly IReadOnlyList<LyricLine> Lines = lines;
        }

        private readonly record struct Word(Chart Chart, int LineIndex, int UnitIndex)
        {
            public LyricLine Line => Chart.Lines[LineIndex];
            public TimedUnit Unit => Line.Units[UnitIndex];
            public Word? Next => UnitIndex + 1 < Line.Units.Count ? this with { UnitIndex = UnitIndex + 1 } : null;
            public string Core => coreOf(Unit.Text).Text;
            public int CoreStart => coreOf(Unit.Text).Start;
        }

        /// <summary>A word with the mistake: where its flagged edge is, and what a flag there says it should be.</summary>
        private sealed record Timing(Word Word, int Cut, double Spot, double? Target, string? Text);
    }
}
