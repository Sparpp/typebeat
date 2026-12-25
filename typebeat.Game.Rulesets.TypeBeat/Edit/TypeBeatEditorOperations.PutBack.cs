// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// Puts lines <paramref name="firstLine"/>..<paramref name="firstLine"/>+<paramref name="count"/>-1 of the reviewed
        /// upload back into the map in one undo step, in place of what they became since. Lines joined since come back
        /// together. No other line is touched, besides its window ending where the next line now starts.
        /// </summary>
        /// <param name="editorBeatmap">The map.</param>
        /// <param name="reviewed">The reviewed upload's lines, in <see cref="OrderedLines(EditorBeatmap)"/> order.</param>
        /// <param name="firstLine">The first line to put back, in <paramref name="reviewed"/>.</param>
        /// <param name="count">How many lines to put back.</param>
        public static PutBackOutcome PutBackLines(EditorBeatmap editorBeatmap, IReadOnlyList<TypeBeatHitObject> reviewed, int firstLine, int count)
        {
            if (firstLine < 0 || count < 1 || firstLine > reviewed.Count - count)
                return PutBackOutcome.NotFound;

            var current = orderedLines(editorBeatmap);
            var upload = reviewed.Select(h => h.Line).ToArray();
            var local = current.Select(h => h.Line).ToArray();

            var groups = counterparts(upload, local).Where(g => g.Upload.Any(u => u >= firstLine && u < firstLine + count)).ToArray();
            var replaced = groups.SelectMany(g => g.Local).ToHashSet();

            // The map's lines as they will be; Kept is null for a line that was put back.
            var after = local.Select((line, i) => (Line: line, Kept: (int?)i)).Where(l => !replaced.Contains(l.Kept!.Value))
                             .Concat(groups.SelectMany(g => g.Upload).Order().Select(u => (Line: upload[u], Kept: (int?)null)))
                             .OrderBy(l => l.Line.StartTime).ToArray();

            for (int i = 0; i < after.Length; i++)
            {
                var (line, kept) = after[i];
                double end = i < after.Length - 1 ? after[i + 1].Line.StartTime : lastWindowEnd(line, kept);

                if (end == line.EndTime)
                    continue;

                if (contentEnd(line) > end)
                    return PutBackOutcome.NoRoom;

                after[i] = (rebuild(line, end: end), kept);
            }

            if (after.Length == local.Length && after.Zip(local).All(l => sameLine(l.First.Line, l.Second)))
                return PutBackOutcome.Unchanged;

            for (int i = 1; i < after.Length; i++)
            {
                if (after[i].Kept.HasValue != after[i - 1].Kept.HasValue && after[i].Line.StartTime - after[i - 1].Line.StartTime < MIN_SPAN_MS)
                    return PutBackOutcome.NoRoom;
            }

            var granularity = (current.FirstOrDefault() ?? reviewed[firstLine]).Granularity;

            editorBeatmap.BeginChange();

            foreach (int l in replaced)
                editorBeatmap.Remove(current[l]);

            for (int i = 0; i < after.Length; i++)
            {
                var (line, kept) = after[i];

                if (kept is not int k)
                    editorBeatmap.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = i, Line = line, Granularity = granularity });
                else if (!ReferenceEquals(line, local[k]))
                    setLine(editorBeatmap, current[k], line, exact: true);
            }

            renumber(editorBeatmap);
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            editorBeatmap.EndChange();

            return PutBackOutcome.Done;

            // A line that was last already keeps its window. One that is last now gets what a reload derives, as in DeleteLine.
            double lastWindowEnd(LyricLine line, int? kept)
                => (kept.HasValue ? kept == local.Length - 1 : ReferenceEquals(line, upload[^1]))
                    ? line.EndTime
                    : Math.Clamp(Math.Max(line.EndTime, local.Length > 0 ? local[^1].EndTime : 0), line.SingEndTime, line.SingEndTime + LAST_LINE_TAIL_MS);
        }

        /// <summary>
        /// Which of the map's lines each uploaded line became, as groups that can only be put back together. An uploaded line
        /// that is gone has none. <see cref="LyricAlignment.AlignLines"/> pairs lines in order, so a line that moved past
        /// another is found by its text here, before the line now standing in its place is taken for it.
        /// </summary>
        private static List<(List<int> Upload, List<int> Local)> counterparts(IReadOnlyList<LyricLine> upload, IReadOnlyList<LyricLine> local)
        {
            var groups = new List<(List<int> Upload, List<int> Local)>();
            var changed = new List<(int Upload, int Local)>();

            // The lines without a sure counterpart, each with how many sure ones come before it.
            var gone = new Dictionary<int, int>();
            var added = new Dictionary<int, int>();

            foreach (var run in LyricAlignment.AlignLines(upload, local))
            {
                var uploadLines = Enumerable.Range(run.Upload, run.UploadCount).ToList();
                var localLines = Enumerable.Range(run.Local, run.LocalCount).ToList();

                if (run.Kind is AlignmentKind.Same or AlignmentKind.Split or AlignmentKind.Merged)
                {
                    groups.Add((uploadLines, localLines));
                    continue;
                }

                if (run.Kind == AlignmentKind.Changed)
                    changed.Add((run.Upload, run.Local));

                uploadLines.ForEach(u => gone.Add(u, groups.Count));
                localLines.ForEach(l => added.Add(l, groups.Count));
            }

            var candidates = gone.Keys.SelectMany(u => added.Keys.Select(l => (Upload: u, Local: l)))
                                 .OrderBy(p => Math.Abs(upload[p.Upload].StartTime - local[p.Local].StartTime)).ToArray();

            pair(candidates.Where(p => upload[p.Upload].RawText.Length > 0 && upload[p.Upload].RawText == local[p.Local].RawText));
            pair(changed.Where(p => alike(p.Upload, p.Local) >= LyricAlignment.MIN_SIMILARITY));
            pair(candidates.Where(p => gone.TryGetValue(p.Upload, out int u) && added.TryGetValue(p.Local, out int l) && u == l
                                       && alike(p.Upload, p.Local) >= LyricAlignment.MIN_SIMILARITY)
                           .OrderByDescending(p => alike(p.Upload, p.Local)));
            // shortcut: a line mostly retyped is only known by its place, so one also moved over a second is not found, until lines keep an id.
            pair(changed.Where(p => Math.Abs(upload[p.Upload].StartTime - local[p.Local].StartTime) <= 1000));

            groups.AddRange(gone.Keys.Select(u => (new List<int> { u }, new List<int>())));
            return groups;

            void pair(IEnumerable<(int Upload, int Local)> found)
            {
                foreach (var p in found.ToArray())
                {
                    if (!added.ContainsKey(p.Local) || !gone.Remove(p.Upload, out int gap))
                        continue;

                    added.Remove(p.Local);
                    groups.Add(([p.Upload], [p.Local]));
                    absorb(groups[^1], gap);
                }
            }

            // A line joined with others may be paired with only some of them, though the words of the rest are in there too.
            void absorb((List<int> Upload, List<int> Local) group, int gap)
            {
                var (lines, into) = group;

                while (gone.Keys.Any(l => gone[l] == gap && add(l)))
                {
                }

                bool add(int line)
                {
                    var left = wordsOf(local[into[0]]).ToList();

                    foreach (string word in lines.SelectMany(u => wordsOf(upload[u])))
                        left.Remove(word);

                    string[] words = wordsOf(upload[line]);

                    if (words.Count(left.Remove) < Math.Max(1, words.Length * LyricAlignment.MIN_SIMILARITY))
                        return false;

                    gone.Remove(line);
                    lines.Add(line);
                    lines.Sort();
                    return true;
                }
            }

            double alike(int u, int l) => LyricAlignment.Similarity(wordsOf(upload[u]), wordsOf(local[l]));

            // Joined lines often change case and punctuation.
            static string[] wordsOf(LyricLine line)
                => string.Concat(line.RawText.Where(c => !Typeability.IsPunctuation(c))).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>When the last thing in the line ends, which its window may not be cut before.</summary>
        private static double contentEnd(LyricLine line)
            => line.Units.Select(u => u.EndTime).Concat(line.UnromanisedWords.Select(w => w.EndTime)).Concat(line.BackingVocals.Select(w => w.EndTime))
                   .Append(line.SingEndTime).Max();

        /// <summary>Whether two lines are the same in everything a saved map has of them.</summary>
        private static bool sameLine(LyricLine a, LyricLine b)
        {
            return ReferenceEquals(a, b) || (a.EndTime == b.EndTime && write(a).SequenceEqual(write(b)));

            static byte[] write(LyricLine line)
            {
                using var stream = new MemoryStream();

                using (var json = new Utf8JsonWriter(stream))
                    TypeBeatBeatmapEncoder.WriteLine(json, line, true);

                return stream.ToArray();
            }
        }
    }

    /// <summary>What <see cref="TypeBeatEditorOperations.PutBackLines"/> did. Only <see cref="Done"/> changed the map.</summary>
    public enum PutBackOutcome
    {
        /// <summary>The lines are back as they were reviewed.</summary>
        Done,

        /// <summary>The map has the lines as they were reviewed already.</summary>
        Unchanged,

        /// <summary>The reviewed upload has no such lines.</summary>
        NotFound,

        /// <summary>Another line is in the way.</summary>
        NoRoom,
    }
}
