// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Storyboards;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// Compares one difficulty's uploaded chart with a reviewer's edited copy of it and writes each difference as a
    /// review flag anchored on the UPLOADED lines, telling the owner what to change so their map matches the copy. Pure.
    /// </summary>
    /// <remarks>
    /// <para>Lines and words are paired by <see cref="LyricAlignment"/>. Every timed point of a pair (a line's start and
    /// sung end; a word's start, end and subdivision boundaries, its pauses' edges and its holds' edges and ticks) is
    /// covered by exactly one flag or note.</para>
    /// <para>Shifts are grouped by the one most points share (owner decision, 2026-12-13): when at least half of every
    /// timed point in the map moved by the same amount, the whole map is said to move by it once, and only what still
    /// differs from the upload moved by that amount is flagged, with the copy's own (absolute) times as targets. Inside a
    /// line the same rule makes one "move everything on this line" flag. Hold ticks are timed points too, so a word with
    /// many of them can carry a line's vote on its own, and an exact half and half is a tie that "unchanged" wins: both
    /// follow from that definition and are kept.</para>
    /// <para>Only the words take a line's own move. Its start and sung end, which a group move of its words leaves where
    /// they are, and its backing vocals and unromanised words, which never vote, are unchanged when they stayed where the
    /// upload has them or moved with the line. Whether a flag says early or late is always judged against the upload as
    /// the owner sees it.</para>
    /// <para>What an edit carries along needs no flag of its own, since the flag that asks for the edit brings it: a
    /// word's subdivision cuts, rests and holds are compared with the word as its own flag has the owner re-time it (moved
    /// whole, or its edges dragged; <see cref="TypeBeatEditorOperations.Retimed"/>), a line's sung end follows its last
    /// word, and a line whose next line now starts earlier is compared with what moving that start does to it
    /// (<see cref="TypeBeatEditorOperations.ClampedBefore"/>).</para>
    /// <para>Holds, pauses, backing vocals, the original script, seal grace and the timing granularity have no flag that
    /// can say them; they are listed in the difficulty's note (<see cref="ReviewChangeSummary"/>), as is everything outside
    /// the lyric lines. That includes lines that were split or joined, compared as the split or join leaves them.</para>
    /// </remarks>
    public static class ReviewChangeConverter
    {
        /// <summary>Two times this close are the same time.</summary>
        public const double TOLERANCE_MS = 0.5;

        /// <summary>
        /// The flags and the note for one difficulty. Both charts are decoded maps of this ruleset; their lines are taken
        /// in the editor's order (<see cref="TypeBeatEditorOperations.OrderedLines(IEnumerable{HitObject})"/>),
        /// which is the order the anchors count in.
        /// </summary>
        public static ReviewDifficultyChanges Convert(IBeatmap upload, Storyboard? uploadStoryboard, IBeatmap local, Storyboard? localStoryboard)
        {
            var pass = new Pass(TypeBeatEditorOperations.OrderedLines(upload.HitObjects), TypeBeatEditorOperations.OrderedLines(local.HitObjects));

            pass.Run();
            pass.Summary.CompareSettings(upload, uploadStoryboard, local, localStoryboard);

            return new ReviewDifficultyChanges(pass.Up, pass.Changes, pass.Summary.Items, pass.Grouped);
        }

        private static bool moved(double delta) => Math.Abs(delta) > TOLERANCE_MS;

        /// <summary>
        /// The amount most of <paramref name="points"/> moved by, beyond <paramref name="baseShift"/>, to the nearest
        /// millisecond, and how many moved by it. A tie goes to the smaller amount, so "unchanged" wins a tie.
        /// </summary>
        private static (double Shift, int Count)? dominant(IReadOnlyList<(double Up, double Local)> points, double baseShift)
        {
            if (points.Count == 0)
                return null;

            var counts = new Dictionary<double, int>();

            foreach (var (up, local) in points)
            {
                double key = Math.Round(local - up - baseShift);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            var best = counts.OrderByDescending(c => c.Value).ThenBy(c => Math.Abs(c.Key)).ThenBy(c => c.Key).First();
            return (best.Key, best.Value);
        }

        /// <summary>
        /// Early or late for a thing the owner sees at <paramref name="uploadMs"/> and should move to <paramref name="targetMs"/>;
        /// when the two are the same (it only has to come back after a move the same review asks for), as against
        /// <paramref name="baseMs"/>, where that move takes it.
        /// </summary>
        private static ReviewFlagKind kindOf(double uploadMs, double baseMs, double targetMs)
        {
            var kind = ReviewFlagDetail.SuggestKind(uploadMs, targetMs);
            return kind != ReviewFlagKind.Unknown ? kind : ReviewFlagDetail.SuggestKind(baseMs, targetMs);
        }

        private sealed class Pass
        {
            public readonly LyricLine[] Up;
            public readonly LyricLine[] Lo;
            public readonly ReviewChangeSummary Summary = new ReviewChangeSummary();
            public readonly List<ReviewChange> Changes = new List<ReviewChange>();
            public int Grouped;

            private readonly TimingGranularity[] upGranularity;
            private readonly bool compareWords;
            private readonly bool[] removed;

            private double mapShift;
            private readonly Dictionary<int, LyricLine> mapBased = new Dictionary<int, LyricLine>();

            public Pass(IReadOnlyList<TypeBeatHitObject> upload, IReadOnlyList<TypeBeatHitObject> local)
            {
                Up = upload.Select(h => h.Line).ToArray();
                Lo = local.Select(h => h.Line).ToArray();
                upGranularity = upload.Select(h => h.Granularity).ToArray();
                removed = new bool[Up.Length];

                // A line-timed map's words are the loader's spread over the line, not timing anyone set, so they are only
                // compared when both sides time words.
                bool uploadByLine = upload.Any(h => h.Granularity == TimingGranularity.Line);
                bool localByLine = local.Any(h => h.Granularity == TimingGranularity.Line);

                compareWords = !uploadByLine && !localByLine;
                Summary.Granularity(uploadByLine, localByLine);
            }

            public void Run()
            {
                var runs = LyricAlignment.AlignLines(Up, Lo);
                var matches = new Match?[runs.Count];
                var points = new List<(double Up, double Local)>();

                for (int r = 0; r < runs.Count; r++)
                {
                    var run = runs[r];

                    if (run.Kind == AlignmentKind.Removed)
                    {
                        for (int i = 0; i < run.UploadCount; i++)
                            removed[run.Upload + i] = true;

                        continue;
                    }

                    if (run.Kind == AlignmentKind.Added)
                        continue;

                    var match = matchOf(run);
                    matches[r] = match;
                    collectPoints(match, points);
                }

                if (dominant(points, 0) is { } map && map.Shift != 0 && map.Count * 2 >= points.Count)
                {
                    mapShift = map.Shift;
                    Grouped += map.Count;
                    Summary.MapShift(map.Shift);
                }

                // Every line's own move is settled before any line is compared: a line is compared with what moving the
                // next line's start does to it.
                foreach (var match in matches)
                {
                    if (match == null || match.Run.UploadCount != 1 || match.Run.LocalCount != 1)
                        continue;

                    var own = new List<(double Up, double Local)>();
                    collectPoints(match, own);

                    if (dominant(own, mapShift) is { } line && line.Shift != 0 && line.Count * 2 >= own.Count)
                    {
                        match.OwnShift = line.Shift;
                        match.OwnCount = line.Count;
                    }
                }

                for (int r = 0; r < runs.Count; r++)
                {
                    var run = runs[r];

                    switch (run.Kind)
                    {
                        case AlignmentKind.Removed:
                            lineFlag(run.Upload, run.UploadCount, ReviewFlagKind.Other, text: run.UploadCount == 1 ? "Remove this line" : "Remove these lines");
                            break;

                        case AlignmentKind.Added:
                            for (int i = 0; i < run.LocalCount; i++)
                                addedLine(run.Upload, run.Local + i);
                            break;

                        default:
                            compare(matches[r]!, nextOf(runs, matches, r));
                            break;
                    }
                }
            }

            /// <summary>The pair right after run <paramref name="r"/> on both sides, if the next run is one.</summary>
            private static Match? nextOf(IReadOnlyList<AlignedRun> runs, Match?[] matches, int r)
            {
                if (r + 1 >= runs.Count || matches[r + 1] is not Match next)
                    return null;

                var run = runs[r];

                return next.Run.Upload == run.Upload + run.UploadCount && next.Run.Local == run.Local + run.LocalCount ? next : null;
            }

            #region Pairs

            private Match matchOf(AlignedRun run)
            {
                var words = new List<WordPair>();
                IReadOnlyList<AlignedRun>? wordRuns = null;

                if (run.UploadCount == 1 && run.LocalCount == 1)
                {
                    wordRuns = LyricAlignment.AlignWords(Up[run.Upload].Units, Lo[run.Local].Units);

                    foreach (var w in wordRuns)
                    {
                        if (w.Kind == AlignmentKind.Same || w.Kind == AlignmentKind.Changed)
                            words.Add(new WordPair(run.Upload, w.Upload, run.Local, w.Local, w.Kind == AlignmentKind.Changed));
                    }
                }
                else
                {
                    // A split or a join keeps the words: when both sides hold the same words in the same order, each is
                    // still compared with its counterpart.
                    var up = unitsOf(Up, run.Upload, run.UploadCount);
                    var lo = unitsOf(Lo, run.Local, run.LocalCount);

                    if (up.Count == lo.Count && up.Zip(lo).All(p => p.First.Unit.Text == p.Second.Unit.Text))
                    {
                        for (int i = 0; i < up.Count; i++)
                            words.Add(new WordPair(up[i].Line, up[i].Index, lo[i].Line, lo[i].Index, false));
                    }
                }

                return new Match(run, words, wordRuns);
            }

            private static List<(int Line, int Index, TimedUnit Unit)> unitsOf(LyricLine[] lines, int first, int count)
            {
                var units = new List<(int, int, TimedUnit)>();

                for (int l = first; l < first + count; l++)
                {
                    for (int u = 0; u < lines[l].Units.Count; u++)
                        units.Add((l, u, lines[l].Units[u]));
                }

                return units;
            }

            /// <summary>Every timed point of a pair, as (upload time, local time).</summary>
            private void collectPoints(Match match, List<(double Up, double Local)> points)
            {
                var run = match.Run;

                points.Add((Up[run.Upload].StartTime, Lo[run.Local].StartTime));
                points.Add((Up[run.Upload + run.UploadCount - 1].SingEndTime, Lo[run.Local + run.LocalCount - 1].SingEndTime));

                if (!compareWords)
                    return;

                foreach (var pair in match.Words)
                {
                    var a = Up[pair.UpLine].Units[pair.UpUnit];
                    var b = Lo[pair.LoLine].Units[pair.LoUnit];

                    points.Add((a.StartTime, b.StartTime));
                    points.Add((a.EndTime, b.EndTime));

                    if (a.SyllableBoundaries.Count == b.SyllableBoundaries.Count)
                    {
                        for (int i = 0; i < a.SyllableBoundaries.Count; i++)
                            points.Add((a.SyllableBoundaries[i], b.SyllableBoundaries[i]));
                    }

                    if (a.Pauses.Count == b.Pauses.Count)
                    {
                        for (int i = 0; i < a.Pauses.Count; i++)
                        {
                            points.Add((a.Pauses[i].StartTime, b.Pauses[i].StartTime));
                            points.Add((a.Pauses[i].EndTime, b.Pauses[i].EndTime));
                        }
                    }

                    var holdsA = HeldWord.UsableHolds(a);
                    var holdsB = HeldWord.UsableHolds(b);

                    if (holdsA.Count == holdsB.Count && holdsA.Zip(holdsB).All(h => h.First.Char == h.Second.Char))
                    {
                        for (int i = 0; i < holdsA.Count; i++)
                        {
                            points.Add((holdsA[i].StartTime, holdsB[i].StartTime));
                            points.Add((holdsA[i].EndTime, holdsB[i].EndTime));

                            if (holdsA[i].Ticks.Count == holdsB[i].Ticks.Count)
                            {
                                for (int t = 0; t < holdsA[i].Ticks.Count; t++)
                                    points.Add((holdsA[i].Ticks[t], holdsB[i].Ticks[t]));
                            }
                        }
                    }
                }
            }

            /// <summary>Uploaded line <paramref name="index"/> moved by the whole map's move, if there is one.</summary>
            private LyricLine mapBasedLine(int index)
            {
                if (mapShift == 0)
                    return Up[index];

                if (!mapBased.TryGetValue(index, out var line))
                    mapBased[index] = line = TypeBeatEditorOperations.ShiftLine(Up[index], mapShift);

                return line;
            }

            /// <summary>Whether the first line of a pair gets a flag on its start (see <see cref="compare"/>).</summary>
            private bool startFlagged(Match match)
            {
                double upload = Up[match.Run.Upload].StartTime;
                double local = Lo[match.Run.Local].StartTime;

                return moved(local - (upload + mapShift + match.OwnShift)) && moved(local - (upload + mapShift));
            }

            #endregion

            #region Comparing a pair

            /// <param name="match">The pair.</param>
            /// <param name="next">The pair right after it on both sides, or null.</param>
            private void compare(Match match, Match? next)
            {
                var run = match.Run;
                double shift = mapShift + match.OwnShift;

                int firstUp = run.Upload;
                int lastUp = run.Upload + run.UploadCount - 1;
                int lastLoIndex = run.Local + run.LocalCount - 1;
                var firstLo = Lo[run.Local];
                var lastLo = Lo[lastLoIndex];

                if (match.OwnShift != 0)
                {
                    var line = Up[firstUp];

                    Grouped += match.OwnCount;

                    lineFlag(firstUp, 1, ReviewFlagDetail.SuggestKind(line.StartTime + mapShift, line.StartTime + shift), line.StartTime + shift,
                        $"Move everything on this line {ReviewChangeText.Shift(match.OwnShift)}");
                }

                // What each uploaded line is compared with: moved by the whole map's move and the line's own, and, for the
                // last line of the pair, cut short where the next line now starts when that start gets a flag, as moving it
                // does (the words and sung end it clamps need no flag of their own).
                var expected = new Dictionary<int, LyricLine>();

                LyricLine expectedOf(int index)
                {
                    if (expected.TryGetValue(index, out var line))
                        return line;

                    line = shift == mapShift ? mapBasedLine(index) : TypeBeatEditorOperations.ShiftLine(Up[index], shift);

                    if (index == lastUp && next != null && startFlagged(next))
                    {
                        double nextStart = Lo[next.Run.Local].StartTime;

                        if (nextStart < line.EndTime - TOLERANCE_MS)
                            line = TypeBeatEditorOperations.ClampedBefore(line, upGranularity[index], nextStart) ?? line;
                    }

                    return expected[index] = line;
                }

                // The line's start and sung end: a group move of its words leaves them in place, so they are unchanged when
                // they stayed where the upload has them, as well as when they moved with the line.
                double startUp = Up[firstUp].StartTime;
                double startLo = firstLo.StartTime;
                double? lineStartShift = null;

                if (moved(startLo - (startUp + shift)) && moved(startLo - (startUp + mapShift)))
                {
                    lineFlag(firstUp, 1, kindOf(startUp, startUp + mapShift, startLo), startLo);
                    lineStartShift = startLo - (startUp + mapShift);
                }

                double endUp = Up[lastUp].SingEndTime;
                double endLo = lastLo.SingEndTime;

                if (moved(endLo - expectedOf(lastUp).SingEndTime) && moved(endLo - (endUp + mapShift)) && !followsLastWord(match, expectedOf(lastUp), lastUp, lastLoIndex))
                {
                    lineFlag(lastUp, 1, kindOf(endUp, endUp + mapShift, endLo), endLo,
                        $"End of the line should be at {ReviewChangeText.Time(endLo)}");
                }

                if (compareWords)
                {
                    foreach (var pair in match.Words)
                    {
                        var uploaded = Up[pair.UpLine].Units[pair.UpUnit];
                        var a = expectedOf(pair.UpLine).Units[pair.UpUnit];
                        var b = Lo[pair.LoLine].Units[pair.LoUnit];

                        // The line's first word starting where the line now starts is said by the line's own flag (owner
                        // decision, 2026-12-13): its start gets no flag of its own unless it moved by something else.
                        bool startWithLine = lineStartShift is double lineShift && pair.UpLine == firstUp && pair.UpUnit == 0 && pair.LoLine == run.Local
                                             && pair.LoUnit == 0 && !moved(b.StartTime - (uploaded.StartTime + mapShift) - lineShift);

                        compareWord(pair, uploaded, a, b, shift, startWithLine);
                    }
                }

                foreach (var pair in match.Words)
                {
                    var a = Up[pair.UpLine];
                    var b = Lo[pair.LoLine];

                    // A caption is spread onto its words by the editor when a map is opened, so word originals are
                    // compared only where neither line has one, and the caption alone where either does.
                    if (a.Original == null && b.Original == null && !sameOriginal(a.Units[pair.UpUnit], b.Units[pair.LoUnit]))
                        Summary.Originals(pair.UpLine);
                }

                switch (run.Kind)
                {
                    case AlignmentKind.Split:
                        split(run);
                        compareAcross(run);
                        break;

                    case AlignmentKind.Merged:
                        lineFlag(run.Upload, run.UploadCount, ReviewFlagKind.Other,
                            text: $"Join into one line: {ReviewChangeText.Quote(Lo[run.Local].RawText)}");
                        compareAcross(run);
                        break;

                    default:
                        compareLine(run.Upload, mapBasedLine(run.Upload), expectedOf(run.Upload), Lo[run.Local]);
                        textChanges(run, match.WordRuns!);
                        break;
                }
            }

            /// <summary>
            /// Whether a pair's sung end is where its last word now ends, and that word's end moved: since backlog 246 a line's
            /// sung end follows its last word whenever the word is re-timed, so the word's own flag says it (the end twin of
            /// the owner's 2026-12-13 rule for a line's start and its first word).
            /// </summary>
            private bool followsLastWord(Match match, LyricLine expectedLast, int lastUp, int lastLoIndex)
            {
                if (!compareWords || Up[lastUp].Units.Count == 0 || Lo[lastLoIndex].Units.Count == 0)
                    return false;

                int upUnit = Up[lastUp].Units.Count - 1;
                int loUnit = Lo[lastLoIndex].Units.Count - 1;

                if (!match.Words.Any(p => p.UpLine == lastUp && p.UpUnit == upUnit && p.LoLine == lastLoIndex && p.LoUnit == loUnit))
                    return false;

                double end = Lo[lastLoIndex].Units[loUnit].EndTime;

                return moved(end - expectedLast.Units[upUnit].EndTime) && !moved(Lo[lastLoIndex].SingEndTime - end);
            }

            /// <param name="pair">The two words.</param>
            /// <param name="uploaded">The uploaded word as the owner sees it.</param>
            /// <param name="a">The uploaded word as it is compared: moved by any whole-map or whole-line move already said,
            /// and clamped as any flagged edit of the next line does.</param>
            /// <param name="b">The copy's word.</param>
            /// <param name="shift">The whole-map and whole-line move <paramref name="a"/> carries.</param>
            /// <param name="startWithLine">Whether the word's start moved with its line's start, which the line's flag already
            /// says: only the word's other times are then flagged.</param>
            private void compareWord(WordPair pair, TimedUnit uploaded, TimedUnit a, TimedUnit b, double shift, bool startWithLine)
            {
                int line = pair.UpLine;
                int unit = pair.UpUnit;

                double startDelta = b.StartTime - a.StartTime;
                double endDelta = b.EndTime - a.EndTime;
                bool startMoved = moved(startDelta);
                bool endMoved = moved(endDelta);
                bool samePieces = a.SyllableBoundaries.Count == b.SyllableBoundaries.Count;

                bool whole = !startWithLine && startMoved && endMoved && !moved(endDelta - startDelta) && samePieces
                             && a.SyllableBoundaries.Zip(b.SyllableBoundaries).All(p => !moved(p.Second - p.First - startDelta));

                if (whole)
                    wordFlag(line, unit, ReviewFlagPart.Whole, -1, kindOf(uploaded.StartTime, a.StartTime, b.StartTime), b.StartTime);
                else
                {
                    if (startMoved && !startWithLine)
                        wordFlag(line, unit, ReviewFlagPart.Start, -1, kindOf(uploaded.StartTime, a.StartTime, b.StartTime), b.StartTime);

                    if (endMoved)
                        wordFlag(line, unit, ReviewFlagPart.End, -1, kindOf(uploaded.EndTime, a.EndTime, b.EndTime), b.EndTime);
                }

                // The word as the flags above have the owner re-time it: moved whole, or its edges dragged (the line's flag
                // drags the start of a word that starts with it). What that carries along or clamps away (its cuts, rests
                // and holds) is not a change of its own.
                var retimed = a;

                if (whole)
                    retimed = TypeBeatEditorOperations.Retimed(a, b.StartTime, b.StartTime + (a.EndTime - a.StartTime), translate: true);
                else if ((startMoved || endMoved) && b.EndTime >= b.StartTime)
                    retimed = TypeBeatEditorOperations.Retimed(a, startMoved ? b.StartTime : a.StartTime, endMoved ? b.EndTime : a.EndTime, translate: false);

                bool samePiecesNow = retimed.SyllableBoundaries.Count == b.SyllableBoundaries.Count;
                bool cutsUnplaced = false;

                if (!whole && samePiecesNow)
                {
                    for (int i = 0; i < retimed.SyllableBoundaries.Count; i++)
                    {
                        double from = retimed.SyllableBoundaries[i];
                        double to = b.SyllableBoundaries[i];

                        if (!moved(to - from))
                            continue;

                        // Moves and drags keep every cut they do not drop at its time (shifted by any move already said), so
                        // the upload's own cut, which the flag is anchored on, is found by its time.
                        int index = indexOf(uploaded.SyllableBoundaries, from - shift);

                        if (index < 0)
                        {
                            cutsUnplaced = true;
                            break;
                        }

                        wordFlag(line, unit, ReviewFlagPart.Boundary, index, kindOf(uploaded.SyllableBoundaries[index], from, to), to);
                    }
                }

                // A retyped word's cuts index other letters, so only its piece count is compared.
                if (cutsUnplaced || !samePiecesNow || (!pair.Retyped && retimed.SyllableBoundaries.Count > 0
                                                                     && !SyllableSegments.SplitsFor(retimed).SequenceEqual(SyllableSegments.SplitsFor(b))))
                    subdivisions(line, unit, b, pair.Retyped);

                if (!samePauses(retimed, b))
                    Summary.Pauses(line);

                if (!sameHolds(retimed, b))
                    Summary.Holds(line);
            }

            private static int indexOf(IReadOnlyList<double> times, double time)
            {
                for (int i = 0; i < times.Count; i++)
                {
                    if (!moved(times[i] - time))
                        return i;
                }

                return -1;
            }

            /// <summary>
            /// The word should be cut differently: into the copy's letters when it is the same word and its cuts are whole,
            /// else into the copy's number of pieces.
            /// </summary>
            private void subdivisions(int line, int unit, TimedUnit local, bool retyped)
            {
                int pieces = local.SyllableBoundaries.Count + 1;
                string? split = null;

                if (!retyped && pieces >= 2 && SyllableSegments.SplitsFor(local) is var cuts && cuts.Count == pieces - 1)
                    split = withCuts(local.Text, cuts);

                add(new ReviewChange
                {
                    Flag = ReviewChangeText.Flag(ReviewAnchors.CaptureWord(Up, line, unit, ReviewFlagPart.Whole), ReviewFlagKind.Subdivisions,
                        targetCount: split == null ? pieces : null, targetSplit: split),
                    Level = ReviewChangeLevel.Word,
                    FirstLine = line,
                    LastLine = line,
                    Time = Up[line].Units[unit].StartTime,
                });
            }

            /// <summary>
            /// What only a note can carry about a pair of lines: seal grace, backing vocals and the original script. Backing
            /// vocals and unromanised words never vote on a line's move, so they are unchanged when they stayed where the
            /// upload has them (<paramref name="mapBasedLine"/>) as well as when they moved with the line (<paramref name="expectedLine"/>).
            /// </summary>
            private void compareLine(int index, LyricLine mapBasedLine, LyricLine expectedLine, LyricLine local)
            {
                if (moved(expectedLine.SealGraceMs - local.SealGraceMs))
                    Summary.SealGrace(index);

                if (!sameBacking(mapBasedLine.BackingVocals, local.BackingVocals) && !sameBacking(expectedLine.BackingVocals, local.BackingVocals))
                    Summary.BackingVocals(index);

                if (!string.Equals(expectedLine.Original, local.Original, StringComparison.Ordinal)
                    || (!sameUnromanised(mapBasedLine.UnromanisedWords, local.UnromanisedWords) && !sameUnromanised(expectedLine.UnromanisedWords, local.UnromanisedWords)))
                    Summary.Originals(index);
            }

            /// <summary>
            /// What only a note can carry about lines split or joined, compared as <see cref="TypeBeatEditorOperations.SplitLine"/>
            /// and <see cref="TypeBeatEditorOperations.MergeWithNext"/> leave them: the seal grace stays on the last line (a
            /// split's other pieces get none), backing vocals and unromanised words keep their times and order (only where
            /// a backing vocal pops up is said again against its new line), and the original script is the same text however
            /// it is cut into lines.
            /// </summary>
            private void compareAcross(AlignedRun run)
            {
                var up = Enumerable.Range(run.Upload, run.UploadCount).Select(mapBasedLine).ToList();
                var lo = Lo.Skip(run.Local).Take(run.LocalCount).ToList();

                if (moved(up[^1].SealGraceMs - lo[^1].SealGraceMs) || lo.Take(lo.Count - 1).Any(l => moved(l.SealGraceMs)))
                    Summary.SealGrace(run.Upload);

                if (!sameSung(up.SelectMany(l => l.BackingVocals).ToList(), lo.SelectMany(l => l.BackingVocals).ToList()))
                    Summary.BackingVocals(run.Upload);

                if (!sameScript(up, lo) || !sameUnromanised(unromanisedAcross(up), unromanisedAcross(lo)))
                    Summary.Originals(run.Upload);
            }

            /// <summary>
            /// The text of a pair of lines: one changed word on the word, anything more, or a word split or joined, as the
            /// whole line's new text.
            /// </summary>
            private void textChanges(AlignedRun run, IReadOnlyList<AlignedRun> words)
            {
                var upLine = Up[run.Upload];
                var loLine = Lo[run.Local];

                int changes = 0;
                bool wholeLine = false;
                AlignedRun only = default;

                foreach (var word in words)
                {
                    switch (word.Kind)
                    {
                        case AlignmentKind.Changed:
                        case AlignmentKind.Added:
                            changes++;
                            only = word;
                            break;

                        case AlignmentKind.Removed:
                            changes += word.UploadCount;
                            only = word;
                            break;

                        case AlignmentKind.Split:
                        case AlignmentKind.Merged:
                            wholeLine = true;
                            break;
                    }
                }

                if (wholeLine || changes >= 2)
                {
                    lineFlag(run.Upload, 1, ReviewFlagKind.Other, text: $"Should read {ReviewChangeText.Quote(loLine.RawText)}");
                    return;
                }

                if (changes == 0)
                    return;

                switch (only.Kind)
                {
                    case AlignmentKind.Changed:
                        wordNote(run.Upload, only.Upload, $"Should read {ReviewChangeText.Quote(loLine.Units[only.Local].Text)}");
                        break;

                    case AlignmentKind.Removed:
                        wordNote(run.Upload, only.Upload, "Remove this word");
                        break;

                    case AlignmentKind.Added:
                        string added = ReviewChangeText.Quote(string.Join(' ', loLine.Units.Skip(only.Local).Take(only.LocalCount).Select(u => u.Text)));
                        string text;

                        if (only.Upload > 0)
                            text = $"Add {added} after {ReviewChangeText.Quote(upLine.Units[only.Upload - 1].Text)}";
                        else if (upLine.Units.Count > 0)
                            text = $"Add {added} before {ReviewChangeText.Quote(upLine.Units[0].Text)}";
                        else
                            text = $"Add {added}";

                        lineFlag(run.Upload, 1, ReviewFlagKind.Other, text: text);
                        break;
                }
            }

            private void split(AlignedRun run)
            {
                var pieces = Lo.Skip(run.Local).Take(run.LocalCount).ToList();
                var after = pieces.Take(pieces.Count - 1)
                                  .Select(p => ReviewChangeText.Quote(p.Units.Count > 0 ? p.Units[^1].Text : p.RawText))
                                  .ToList();

                lineFlag(run.Upload, 1, ReviewFlagKind.Other,
                    text: $"Split after {ReviewChangeText.And(after)}: {string.Join(" / ", pieces.Select(p => ReviewChangeText.Quote(p.RawText)))}");
            }

            /// <summary>
            /// A line the copy has and the upload does not, said on the nearest upload line before it that stays (after
            /// the nearest one after it when there is none before; on the difficulty when the upload has no lines).
            /// </summary>
            private void addedLine(int before, int localIndex)
            {
                var line = Lo[localIndex];
                string what = $"at {ReviewChangeText.Time(line.StartTime)}: {ReviewChangeText.Quote(line.RawText)}";

                if (Up.Length == 0)
                {
                    add(new ReviewChange
                    {
                        Flag = ReviewChangeText.Flag(ReviewAnchors.CaptureDifficulty(), ReviewFlagKind.Other, text: $"Add a line {what}"),
                        Level = ReviewChangeLevel.Note,
                        Time = line.StartTime,
                    });
                    return;
                }

                int anchor = before - 1;

                while (anchor >= 0 && removed[anchor])
                    anchor--;

                if (anchor >= 0)
                {
                    lineFlag(anchor, 1, ReviewFlagKind.Other, text: $"Add a line after this one {what}", time: line.StartTime);
                    return;
                }

                anchor = before;

                while (anchor < Up.Length && removed[anchor])
                    anchor++;

                if (anchor < Up.Length)
                    lineFlag(anchor, 1, ReviewFlagKind.Other, text: $"Add a line before this one {what}", time: line.StartTime);
                else if (before > 0)
                    lineFlag(before - 1, 1, ReviewFlagKind.Other, text: $"Add a line after this one {what}", time: line.StartTime);
                else
                    lineFlag(0, 1, ReviewFlagKind.Other, text: $"Add a line before this one {what}", time: line.StartTime);
            }

            #endregion

            #region Flags

            private void lineFlag(int first, int count, ReviewFlagKind kind, double? targetMs = null, string? text = null, double? time = null)
            {
                add(new ReviewChange
                {
                    Flag = ReviewChangeText.Flag(ReviewAnchors.CaptureLines(Up, first, count), kind, targetMs, text),
                    Level = ReviewChangeLevel.Line,
                    FirstLine = first,
                    LastLine = first + count - 1,
                    Time = time ?? Up[first].StartTime,
                });
            }

            private void wordFlag(int line, int unit, ReviewFlagPart part, int boundary, ReviewFlagKind kind, double targetMs)
            {
                var anchor = ReviewAnchors.CaptureWord(Up, line, unit, part, boundary);

                add(new ReviewChange
                {
                    Flag = ReviewChangeText.Flag(anchor, kind, targetMs),
                    Level = ReviewChangeLevel.Word,
                    FirstLine = line,
                    LastLine = line,
                    Time = anchor.AnchorMs ?? Up[line].StartTime,
                });
            }

            private void wordNote(int line, int unit, string text)
            {
                add(new ReviewChange
                {
                    Flag = ReviewChangeText.Flag(ReviewAnchors.CaptureWord(Up, line, unit, ReviewFlagPart.Whole), ReviewFlagKind.Other, text: text),
                    Level = ReviewChangeLevel.Word,
                    FirstLine = line,
                    LastLine = line,
                    Time = Up[line].Units[unit].StartTime,
                });
            }

            private void add(ReviewChange change)
            {
                if (ReviewChangeText.Checked(change, Up) is ReviewChange sendable)
                    Changes.Add(sendable);
            }

            #endregion

            private readonly record struct WordPair(int UpLine, int UpUnit, int LoLine, int LoUnit, bool Retyped);

            /// <summary>A run of paired lines, its paired words, and the move of its own the line's points share, if any.</summary>
            private sealed class Match
            {
                public readonly AlignedRun Run;
                public readonly IReadOnlyList<WordPair> Words;
                public readonly IReadOnlyList<AlignedRun>? WordRuns;

                /// <summary>How far most of the line's points moved beyond the whole map's move; 0 for no move of its own.</summary>
                public double OwnShift;

                /// <summary>How many of the line's points moved by <see cref="OwnShift"/>.</summary>
                public int OwnCount;

                public Match(AlignedRun run, IReadOnlyList<WordPair> words, IReadOnlyList<AlignedRun>? wordRuns)
                {
                    Run = run;
                    Words = words;
                    WordRuns = wordRuns;
                }
            }
        }

        #region Comparing what only a note can say

        private static bool samePauses(TimedUnit a, TimedUnit b)
            => a.Pauses.Count == b.Pauses.Count
               && a.Pauses.Zip(b.Pauses).All(p => p.First.SplitChar == p.Second.SplitChar
                                                  && !moved(p.First.StartTime - p.Second.StartTime)
                                                  && !moved(p.First.EndTime - p.Second.EndTime));

        /// <summary>Holds are compared as a play honours them: the editor drops the rest when a map is opened.</summary>
        private static bool sameHolds(TimedUnit a, TimedUnit b)
        {
            var holdsA = HeldWord.UsableHolds(a);
            var holdsB = HeldWord.UsableHolds(b);

            return holdsA.Count == holdsB.Count
                   && holdsA.Zip(holdsB).All(h => h.First.Char == h.Second.Char
                                                  && !moved(h.First.StartTime - h.Second.StartTime)
                                                  && !moved(h.First.EndTime - h.Second.EndTime)
                                                  && h.First.Ticks.Count == h.Second.Ticks.Count
                                                  && h.First.Ticks.Zip(h.Second.Ticks).All(t => !moved(t.First - t.Second)));
        }

        private static bool sameBacking(IReadOnlyList<BackingVocal> a, IReadOnlyList<BackingVocal> b)
            => sameSung(a, b)
               && a.Zip(b).All(p => p.First.Anchor is double anchorA
                   ? p.Second.Anchor is double anchorB && Math.Abs(anchorA - anchorB) < 1e-6
                   : p.Second.Anchor == null);

        /// <summary>Backing vocals sung the same, wherever each pops up.</summary>
        private static bool sameSung(IReadOnlyList<BackingVocal> a, IReadOnlyList<BackingVocal> b)
            => a.Count == b.Count
               && a.Zip(b).All(p => p.First.Text == p.Second.Text
                                    && p.First.Joined == p.Second.Joined
                                    && !moved(p.First.StartTime - p.Second.StartTime)
                                    && !moved(p.First.EndTime - p.Second.EndTime));

        private static bool sameUnromanised(IReadOnlyList<UnromanisedWord> a, IReadOnlyList<UnromanisedWord> b)
            => a.Count == b.Count
               && a.Zip(b).All(p => p.First.Position == p.Second.Position
                                    && p.First.Original == p.Second.Original
                                    && !moved(p.First.StartTime - p.Second.StartTime)
                                    && !moved(p.First.EndTime - p.Second.EndTime));

        /// <summary>The unromanised words of consecutive lines as one line's, each placed after the words of the lines before it.</summary>
        private static List<UnromanisedWord> unromanisedAcross(IEnumerable<LyricLine> lines)
        {
            var words = new List<UnromanisedWord>();
            int before = 0;

            foreach (var line in lines)
            {
                words.AddRange(line.UnromanisedWords.Select(w => w with { Position = w.Position + before }));
                before += line.Units.Count;
            }

            return words;
        }

        /// <summary>
        /// Whether consecutive lines spell the same original script however they are cut into lines: each line's caption (its
        /// words' originals joined when it has none of its own, its text when it has neither), spaces aside. Lines with no
        /// original on either side have none to compare.
        /// </summary>
        private static bool sameScript(IReadOnlyList<LyricLine> a, IReadOnlyList<LyricLine> b)
        {
            if (a.Concat(b).All(l => TypeBeatEditorOperations.OriginalCaption(l) == null))
                return true;

            static string script(IEnumerable<LyricLine> lines)
                => string.Concat(lines.Select(l => TypeBeatEditorOperations.OriginalCaption(l) ?? l.RawText).SelectMany(s => s.Where(c => !char.IsWhiteSpace(c))));

            return string.Equals(script(a), script(b), StringComparison.Ordinal);
        }

        private static bool sameOriginal(TimedUnit a, TimedUnit b)
            => string.Equals(a.Original, b.Original, StringComparison.Ordinal) && a.OriginalSplits.SequenceEqual(b.OriginalSplits);

        #endregion

        /// <summary><paramref name="text"/> with a cut mark at each of <paramref name="cuts"/>, as in <c>wa|nna</c>.</summary>
        private static string withCuts(string text, IReadOnlyList<int> cuts)
        {
            var result = new StringBuilder(text.Length + cuts.Count);
            int next = 0;

            for (int i = 0; i < text.Length; i++)
            {
                if (next < cuts.Count && cuts[next] == i)
                {
                    result.Append(MapReviewWire.SPLIT_CUT);
                    next++;
                }

                result.Append(text[i]);
            }

            return result.ToString();
        }
    }

    /// <summary>
    /// What <see cref="ReviewChangeConverter"/> found on one difficulty.
    /// </summary>
    /// <param name="UploadLines">The uploaded lines in the editor's order, which every anchor counts in.</param>
    /// <param name="Changes">The flags on lines and words (and a line added to a difficulty with none), in the order found.</param>
    /// <param name="Notes">The sentences of the difficulty's note (see <see cref="ReviewChangeSummary"/>), in order.</param>
    /// <param name="Grouped">How many timed points moved with a whole-map or whole-line move and have no flag of their own.</param>
    public sealed record ReviewDifficultyChanges(IReadOnlyList<LyricLine> UploadLines, IReadOnlyList<ReviewChange> Changes, IReadOnlyList<string> Notes, int Grouped);
}
