// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Finds a flag's snapshot again in the lines as they are now. Nothing in a map carries a stable identity (every
    /// edit replaces the line and word instances, and inserting or deleting a line renumbers the rest), so a flag is
    /// matched by its position, its text and its time, in a fixed order of trust: the first rule that matches wins.
    /// </summary>
    public static class ReviewAnchorResolver
    {
        /// <summary>How far the flagged thing may have been retimed and still count as found where it was.</summary>
        public const double NEAR_MS = 3000;

        /// <summary>How far a search for the same text anywhere in the map reaches.</summary>
        public const double FAR_MS = 10000;

        /// <summary>How close a time is to its snapshot to count as not retimed at all.</summary>
        public const double SAME_MS = 1;

        /// <summary>How much a snapshot's span is widened when asking whether something new stands in its place.</summary>
        public const double OVERLAP_MS = 500;

        public static ResolvedAnchor Resolve(APIMapReviewFlag flag, IReadOnlyList<LyricLine> lines)
        {
            switch (ReviewFlags.ScopeOf(flag))
            {
                case ReviewFlagScope.Word:
                    return resolveWord(flag, lines);

                case ReviewFlagScope.Lines:
                    return resolveLines(flag, lines);

                default:
                    return ResolvedAnchor.Unanchored;
            }
        }

        private static ResolvedAnchor resolveWord(APIMapReviewFlag flag, IReadOnlyList<LyricLine> lines)
        {
            if (flag.LineIndex is not int lineIndex || flag.UnitIndex is not int unitIndex || flag.WordText is not string wordText || flag.WordStartMs is not double start)
                return ResolvedAnchor.Detached;

            double end = flag.WordEndMs ?? start;
            string? lineText = flag.LineText;
            var atPosition = unitAt(lines, lineIndex, unitIndex);

            // 0. The same word starting or ending just when it did, wherever it stands now (words or lines were added or
            // removed before it).
            if (findUnmovedWord(lines, flag, wordText, start, out int foundLine, out int foundUnit))
                return word(flag, lines, foundLine == lineIndex && foundUnit == unitIndex ? ReviewAnchorState.Exact : ReviewAnchorState.Moved, foundLine, foundUnit);

            // 1. The word at the snapshot position, with the snapshot text, near its time.
            if (atPosition != null && atPosition.Text == wordText && Math.Abs(atPosition.StartTime - start) <= NEAR_MS)
                return word(flag, lines, ReviewAnchorState.Exact, lineIndex, unitIndex);

            // 2. The same word in a line with the same text, near its time (lines were inserted or removed above).
            if (lineText != null && findWord(lines, flag, wordText, lineText, start, NEAR_MS, out foundLine, out foundUnit))
                return word(flag, lines, ReviewAnchorState.Moved, foundLine, foundUnit);

            // 3. Something else stands where the word was (it was retyped, or split in place).
            if (atPosition != null && atPosition.StartTime <= end + OVERLAP_MS && atPosition.EndTime >= start - OVERLAP_MS)
                return word(flag, lines, ReviewAnchorState.Changed, lineIndex, unitIndex);

            // 4. The word at the snapshot position at any time (the whole map was offset).
            if (atPosition != null && atPosition.Text == wordText)
                return word(flag, lines, ReviewAnchorState.Moved, lineIndex, unitIndex);

            // 5. The same word anywhere, the nearest within reach.
            if (findWord(lines, flag, wordText, null, start, FAR_MS, out foundLine, out foundUnit))
                return word(flag, lines, ReviewAnchorState.Moved, foundLine, foundUnit);

            return ResolvedAnchor.Detached;
        }

        private static ResolvedAnchor resolveLines(APIMapReviewFlag flag, IReadOnlyList<LyricLine> lines)
        {
            if (flag.LineIndex is not int lineIndex || flag.LineText is not string lineText || flag.AnchorMs is not double anchor)
                return ResolvedAnchor.Detached;

            int count = Math.Max(1, flag.LineCount ?? 1);
            var atPosition = lineIndex >= 0 && lineIndex < lines.Count ? lines[lineIndex] : null;
            bool textAtPosition = atPosition != null && ReviewAnchors.LineTextMatches(atPosition, lineText);

            // 0. The same line starting just when it did, wherever it stands now (lines were added or removed above).
            if (findLine(lines, lineIndex, lineText, anchor, SAME_MS, out int found))
                return run(lines, found == lineIndex ? ReviewAnchorState.Exact : ReviewAnchorState.Moved, found, count);

            // 1. The line at the snapshot position, with the snapshot text, near its time.
            if (textAtPosition && Math.Abs(atPosition!.StartTime - anchor) <= NEAR_MS)
                return run(lines, ReviewAnchorState.Exact, lineIndex, count);

            // 2. A line with the same text, near the time.
            if (findLine(lines, lineIndex, lineText, anchor, NEAR_MS, out found))
                return run(lines, ReviewAnchorState.Moved, found, count);

            // 3. Something else stands where the line was (it was retyped in place).
            if (atPosition != null && atPosition.StartTime - OVERLAP_MS <= anchor && anchor <= atPosition.EndTime + OVERLAP_MS)
                return run(lines, ReviewAnchorState.Changed, lineIndex, count);

            // 4. The line at the snapshot position at any time (the whole map was offset).
            if (textAtPosition)
                return run(lines, ReviewAnchorState.Moved, lineIndex, count);

            // 5. A line with the same text anywhere, the nearest within reach.
            if (findLine(lines, lineIndex, lineText, anchor, FAR_MS, out found))
                return run(lines, ReviewAnchorState.Moved, found, count);

            // 6. Whatever line now covers the time.
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].StartTime <= anchor && anchor <= lines[i].EndTime)
                    return run(lines, ReviewAnchorState.Changed, i, count);
            }

            return ResolvedAnchor.Detached;
        }

        private static ResolvedAnchor word(APIMapReviewFlag flag, IReadOnlyList<LyricLine> lines, ReviewAnchorState state, int lineIndex, int unitIndex)
        {
            int boundary = -1;

            if (ReviewFlags.PartOf(flag) == ReviewFlagPart.Boundary)
                boundary = nearestBoundary(lines[lineIndex].Units[unitIndex], flag.AnchorMs ?? flag.WordStartMs ?? 0, flag.BoundaryIndex ?? 0);

            return new ResolvedAnchor(state, lineIndex, 1, unitIndex, boundary);
        }

        private static ResolvedAnchor run(IReadOnlyList<LyricLine> lines, ReviewAnchorState state, int lineIndex, int count) =>
            new ResolvedAnchor(state, lineIndex, Math.Min(count, lines.Count - lineIndex), -1, -1);

        /// <summary>
        /// The boundary nearest <paramref name="time"/> (a cut added or removed earlier in the word shifts the indexes,
        /// never the time); on a tie, the one nearest the snapshot index. -1 when the word has none.
        /// </summary>
        private static int nearestBoundary(TimedUnit unit, double time, int snapshotIndex)
        {
            var boundaries = unit.SyllableBoundaries;
            int best = -1;

            snapshotIndex = tieBreakIndex(snapshotIndex);

            for (int i = 0; i < boundaries.Count; i++)
            {
                if (best < 0)
                {
                    best = i;
                    continue;
                }

                double distance = Math.Abs(boundaries[i] - time);
                double bestDistance = Math.Abs(boundaries[best] - time);

                if (distance < bestDistance || (distance == bestDistance && Math.Abs(i - snapshotIndex) < Math.Abs(best - snapshotIndex)))
                    best = i;
            }

            return best;
        }

        /// <summary>
        /// A snapshot index as used to break ties, held to the range a flag may carry so that distances to it cannot
        /// overflow (a hand-edited draft can hold any int).
        /// </summary>
        private static int tieBreakIndex(int index) => Math.Clamp(index, 0, ReviewFlagDetail.MAX_INDEX);

        private static TimedUnit? unitAt(IReadOnlyList<LyricLine> lines, int lineIndex, int unitIndex)
        {
            if (lineIndex < 0 || lineIndex >= lines.Count)
                return null;

            var units = lines[lineIndex].Units;
            return unitIndex >= 0 && unitIndex < units.Count ? units[unitIndex] : null;
        }

        /// <summary>
        /// The unit with <paramref name="wordText"/> that still starts or ends when the flagged word did, one that does both
        /// first. Ties go to the candidate nearest the snapshot position. In a line whose text has not changed a word can only
        /// be where it was, so a repeat of it there is passed over (the line was moved by just the time between the two).
        /// </summary>
        private static bool findUnmovedWord(IReadOnlyList<LyricLine> lines, APIMapReviewFlag flag, string wordText, double start, out int foundLine, out int foundUnit)
        {
            int snapshotLine = tieBreakIndex(flag.LineIndex ?? 0);
            int snapshotUnit = tieBreakIndex(flag.UnitIndex ?? 0);
            bool foundBoth = false;
            int bestOffset = int.MaxValue;

            foundLine = -1;
            foundUnit = -1;

            for (int l = 0; l < lines.Count; l++)
            {
                var units = lines[l].Units;

                for (int u = 0; u < units.Count; u++)
                {
                    bool sameStart = Math.Abs(units[u].StartTime - start) <= SAME_MS;
                    bool sameEnd = flag.WordEndMs is double end && Math.Abs(units[u].EndTime - end) <= SAME_MS;

                    if ((!sameStart && !sameEnd) || units[u].Text != wordText)
                        continue;

                    if (u != flag.UnitIndex && flag.LineText is string lineText && ReviewAnchors.LineTextMatches(lines[l], lineText))
                        continue;

                    bool both = sameStart && sameEnd;
                    int offset = Math.Abs(l - snapshotLine) * 1000 + Math.Abs(u - snapshotUnit);

                    if (foundLine < 0 || (both && !foundBoth) || (both == foundBoth && offset < bestOffset))
                    {
                        foundBoth = both;
                        bestOffset = offset;
                        foundLine = l;
                        foundUnit = u;
                    }
                }
            }

            return foundLine >= 0;
        }

        /// <summary>
        /// The unit with <paramref name="wordText"/> starting nearest <paramref name="start"/>, within
        /// <paramref name="reach"/>, in lines whose text matches <paramref name="lineText"/> (any line when null).
        /// Ties go to the candidate nearest the snapshot position.
        /// </summary>
        private static bool findWord(IReadOnlyList<LyricLine> lines, APIMapReviewFlag flag, string wordText, string? lineText, double start, double reach,
                                     out int foundLine, out int foundUnit)
        {
            int snapshotLine = tieBreakIndex(flag.LineIndex ?? 0);
            int snapshotUnit = tieBreakIndex(flag.UnitIndex ?? 0);
            double bestDistance = double.PositiveInfinity;
            int bestOffset = int.MaxValue;

            foundLine = -1;
            foundUnit = -1;

            for (int l = 0; l < lines.Count; l++)
            {
                var line = lines[l];

                if (lineText != null && !ReviewAnchors.LineTextMatches(line, lineText))
                    continue;

                var units = line.Units;

                for (int u = 0; u < units.Count; u++)
                {
                    if (units[u].Text != wordText)
                        continue;

                    double distance = Math.Abs(units[u].StartTime - start);

                    if (distance > reach)
                        continue;

                    int offset = Math.Abs(l - snapshotLine) * 1000 + Math.Abs(u - snapshotUnit);

                    if (distance < bestDistance || (distance == bestDistance && offset < bestOffset))
                    {
                        bestDistance = distance;
                        bestOffset = offset;
                        foundLine = l;
                        foundUnit = u;
                    }
                }
            }

            return foundLine >= 0;
        }

        /// <summary>
        /// The line with <paramref name="lineText"/> starting nearest <paramref name="anchor"/>, within
        /// <paramref name="reach"/>. Ties go to the line nearest the snapshot index.
        /// </summary>
        private static bool findLine(IReadOnlyList<LyricLine> lines, int snapshotLine, string lineText, double anchor, double reach, out int found)
        {
            double bestDistance = double.PositiveInfinity;
            found = -1;

            snapshotLine = tieBreakIndex(snapshotLine);

            for (int l = 0; l < lines.Count; l++)
            {
                if (!ReviewAnchors.LineTextMatches(lines[l], lineText))
                    continue;

                double distance = Math.Abs(lines[l].StartTime - anchor);

                if (distance > reach)
                    continue;

                if (distance < bestDistance || (distance == bestDistance && Math.Abs(l - snapshotLine) < Math.Abs(found - snapshotLine)))
                {
                    bestDistance = distance;
                    found = l;
                }
            }

            return found >= 0;
        }
    }
}
