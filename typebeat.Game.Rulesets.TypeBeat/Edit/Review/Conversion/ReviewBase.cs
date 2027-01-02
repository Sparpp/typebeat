// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// The uploaded lines with what the reviewer did to their copy in one go (<see cref="ReviewEditLog"/>) done to them, and
    /// the copy compared with those, so a word is only flagged on its own for what was done to it besides.
    /// </summary>
    internal sealed class ReviewBase
    {
        /// <summary>One for each uploaded line, in the same order.</summary>
        public readonly IReadOnlyList<LyricLine> Lines;

        /// <summary>The edits the copy still shows, in the order they were made.</summary>
        public readonly IReadOnlyList<ReviewEditDone> Edits;

        /// <summary><see cref="Lines"/> against the copy's.</summary>
        public readonly ReviewComparison Compared;

        /// <summary>Whether the copy times words, rather than whole lines.</summary>
        public readonly bool CopyTimesWords;

        private readonly TimingGranularity[] granularity;

        private ReviewBase(IReadOnlyList<TypeBeatHitObject> lines, IReadOnlyList<ReviewEditDone> edits, IReadOnlyList<TypeBeatHitObject> copy, bool history = false)
        {
            Lines = lines.Select(h => h.Line).ToArray();
            Edits = edits;
            granularity = lines.Select(h => h.Granularity).ToArray();
            CopyTimesWords = copy.All(h => h.Granularity != TimingGranularity.Line);
            Compared = new ReviewComparison(Lines, copy.Select(h => h.Line).ToArray(), i => CopyTimesWords && TimesWords(i), history);
        }

        public TimingGranularity GranularityOf(int index) => granularity[index];

        /// <summary>Whether the words of line <paramref name="index"/> are timed, rather than spread over the line by the loader.</summary>
        public bool TimesWords(int index) => granularity[index] != TimingGranularity.Line;

        /// <summary>
        /// The lines of <paramref name="upload"/> with every edit noted in <paramref name="copy"/> that brings them closer to
        /// the copy's. The others were taken back by hand since, or are in the upload already. For <paramref name="history"/>
        /// none of them, since a noted edit would be said once for all the lines it was on.
        /// </summary>
        public static ReviewBase For(IBeatmap upload, IBeatmap copy, bool history = false)
        {
            if (history)
                return new ReviewBase(TypeBeatEditorOperations.OrderedLines(upload.HitObjects), Array.Empty<ReviewEditDone>(), TypeBeatEditorOperations.OrderedLines(copy.HitObjects), true);

            var edits = ReviewEditLog.Read(copy.ReviewEdits).ToList();
            var best = replay(upload, edits, copy);

            for (int i = edits.Count - 1; i >= 0; i--)
            {
                var others = edits.Where((_, j) => j != i).ToList();
                var without = replay(upload, others, copy);

                if (without.Compared.Agreement() >= best.Compared.Agreement())
                    (edits, best) = (others, without);
            }

            return best;
        }

        private static ReviewBase replay(IBeatmap upload, IReadOnlyList<ReviewEdit> edits, IBeatmap copy)
        {
            var uploaded = TypeBeatEditorOperations.OrderedLines(upload.HitObjects);
            var copied = TypeBeatEditorOperations.OrderedLines(copy.HitObjects);

            if (edits.Count == 0)
                return new ReviewBase(uploaded, Array.Empty<ReviewEditDone>(), copied);

            var beatmap = new EditorBeatmap(new Beatmap
            {
                BeatmapInfo = upload.BeatmapInfo,
                HitObjects = uploaded.Select((h, i) => new TypeBeatHitObject { StartTime = h.StartTime, LineIndex = i, Line = h.Line, Granularity = h.Granularity }).ToList<HitObject>(),
            });

            var lines = TypeBeatEditorOperations.OrderedLines(beatmap);

            return new ReviewBase(lines, edits.Select(edit => new ReviewEditDone(edit, redo(beatmap, lines, edit, copy.ControlPointInfo))).ToArray(), copied);
        }

        /// <summary>Does <paramref name="edit"/> to <paramref name="lines"/>. Returns the lines it was on, or null for all.</summary>
        private static IReadOnlyList<int>? redo(EditorBeatmap beatmap, IReadOnlyList<TypeBeatHitObject> lines, ReviewEdit edit, ControlPointInfo timing)
        {
            switch (edit)
            {
                case ReviewOffset offset:
                    foreach (var line in lines)
                        place(line, TypeBeatEditorOperations.ShiftLine(line.Line, offset.Ms));

                    return null;

                case ReviewQuantize quantize:
                {
                    var on = quantize.Sheet is ReviewSheet sheet ? linesOn(sheet, LyricAlignment.AlignLines(lines.Select(h => h.Line).ToArray(), sheet.Lines)) : null;

                    TypeBeatEditorOperations.QuantizeLines(beatmap, on?.Select(i => lines[i]).ToArray() ?? lines,
                        time => EditorTimingSettings.SnapTo(time, timing, quantize.Grid), quantize.LineStarts);
                    return on;
                }

                case ReviewReplace replace:
                    replaceAll(beatmap, lines, replace);
                    return null;

                case ReviewRetime retime:
                    return retimeAs(lines, retime.Sheet);

                default:
                    throw new ArgumentOutOfRangeException(nameof(edit), edit, null);
            }
        }

        private static void place(TypeBeatHitObject hitObject, LyricLine line)
        {
            hitObject.Line = line;
            hitObject.StartTime = line.StartTime;
        }

        private static void replaceAll(EditorBeatmap beatmap, IReadOnlyList<TypeBeatHitObject> lines, ReviewReplace replace)
        {
            if (LyricTextSearch.Compile(replace.Find, replace.MatchCase, replace.WholeWord, useRegex: false) is not Regex regex)
                return;

            beatmap.BeginChange();

            foreach (var line in lines)
            {
                string box = TypeBeatEditorOperations.LineBoxText(beatmap, line.Line, replace.Original);

                try
                {
                    var found = LyricTextSearch.MatchesIn(regex, LyricTextSearch.ShownTextOf(box));
                    string replaced = LyricTextSearch.ReplaceMatches(box, found, m => LyricTextSearch.ReplacementFor(m, replace.Replacement, useRegex: false, replace.PreserveCase));

                    if (replaced != box)
                        TypeBeatEditorOperations.SetLineBoxText(beatmap, line, replaced, replace.Original);
                }
                catch (RegexMatchTimeoutException)
                {
                    // Left as it is, and so flagged on its own.
                }
            }

            beatmap.EndChange();
        }

        /// <summary>Which lines of a map are the ones an edit was on, from how the map's lines pair with the edit's sheet.</summary>
        private static IReadOnlyList<int>? linesOn(ReviewSheet sheet, IReadOnlyList<AlignedRun> runs)
            => sheet.On == null ? null : runs.Where(run => isOn(sheet, run)).SelectMany(run => Enumerable.Range(run.Upload, run.UploadCount)).ToArray();

        private static bool isOn(ReviewSheet sheet, AlignedRun run)
            => run.LocalCount > 0 && (sheet.On == null || Enumerable.Range(run.Local, run.LocalCount).Any(sheet.On.Contains));

        #region Timing lines as a sheet has them

        /// <summary>Gives <paramref name="lines"/> the timing <paramref name="sheet"/> has for them. Returns which lines, or null for all.</summary>
        private static IReadOnlyList<int>? retimeAs(IReadOnlyList<TypeBeatHitObject> lines, ReviewSheet sheet)
        {
            var before = lines.Select(h => h.Line).ToArray();
            var runs = LyricAlignment.AlignLines(before, sheet.Lines);
            bool[] timed = new bool[lines.Count];

            foreach (var run in runs.Where(run => run.UploadCount > 0 && isOn(sheet, run)))
            {
                var words = ReviewComparison.WordsOf(run, before, sheet.Lines, out _).ToLookup(w => w.UploadLine);

                for (int i = run.Upload; i < run.Upload + run.UploadCount; i++)
                {
                    place(lines[i], timedAs(before[i], sheet.Lines, run, words[i].ToDictionary(w => w.UploadWord, w => sheet.Lines[w.CopyLine].Units[w.CopyWord]), i));
                    lines[i].Granularity = sheet.Granularity;
                    timed[i] = true;
                }
            }

            // A line lasts until the next one starts, and one that was not timed again is cut short there like the editor does it.
            for (int i = 0; i < lines.Count - 1; i++)
            {
                var line = lines[i].Line;
                double end = Math.Max(line.StartTime, lines[i + 1].Line.StartTime);

                place(lines[i], (!timed[i] && end < line.EndTime ? TypeBeatEditorOperations.ClampedBefore(line, lines[i].Granularity, end) : null)
                                ?? TypeBeatEditorOperations.Timed(line, line.StartTime, end, line.SingEndTime, line.Units, line.BackingVocals));
            }

            return linesOn(sheet, runs);
        }

        private static LyricLine timedAs(LyricLine line, IReadOnlyList<LyricLine> sheet, AlignedRun run, IReadOnlyDictionary<int, TimedUnit> words, int index)
        {
            var first = sheet[run.Local];
            var last = sheet[run.Local + run.LocalCount - 1];
            bool isFirst = index == run.Upload;
            bool isLast = index == run.Upload + run.UploadCount - 1;

            // The start and end of joined lines in between are only told by their words.
            double start = isFirst || words.Count == 0 ? first.StartTime : words.MinBy(w => w.Key).Value.StartTime;
            double singEnd = isLast || words.Count == 0 ? last.SingEndTime : words.MaxBy(w => w.Key).Value.EndTime;

            var units = new TimedUnit[line.Units.Count];

            for (int i = 0; i < units.Length; i++)
            {
                double at = i > 0 ? units[i - 1].EndTime : start;

                // A word the sheet doesn't have was gone from the copy by then, so its timing is never compared.
                units[i] = words.TryGetValue(i, out var word) ? timedAs(line.Units[i], word) : TypeBeatEditorOperations.Retimed(line.Units[i], at, at, translate: false);
            }

            var backing = BackingVocals.Shift(line.BackingVocals, start - line.StartTime);

            // Timed again with the line, but where each pops up is not timing.
            if (isFirst && isLast && BackingVocals.SpellOut(line.BackingVocals) == BackingVocals.SpellOut(first.BackingVocals))
                backing = first.BackingVocals.Zip(line.BackingVocals, (timing, place) => timing with { Anchor = place.Anchor }).ToArray();

            return TypeBeatEditorOperations.Timed(line, start, Math.Max(last.EndTime, start), singEnd, units, backing);
        }

        private static TimedUnit timedAs(TimedUnit word, TimedUnit timing) => new TimedUnit
        {
            Text = word.Text,
            Original = word.Original,
            OriginalSplits = word.OriginalSplits,
            StartTime = timing.StartTime,
            EndTime = timing.EndTime,
            Source = timing.Source,
            Confidence = timing.Confidence,
            SyllableBoundaries = timing.SyllableBoundaries,
            SyllableSplits = timing.SyllableSplits,
            Pauses = timing.Pauses,
            Objects = timing.Objects.ForOriginal(timing.Original ?? timing.Text, word.Original ?? word.Text),
        };

        #endregion
    }

    /// <summary>An edit done to the uploaded lines again, and which of them it was on (null for all).</summary>
    internal readonly record struct ReviewEditDone(ReviewEdit Edit, IReadOnlyList<int>? On)
    {
        public bool IsOn(int line) => On == null || On.Contains(line);
    }
}
