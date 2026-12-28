// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.IO;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Storyboards;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// type!beat's <see cref="IReviewChangeConverter"/>: decodes each difficulty's two charts, converts the difficulty
    /// (<see cref="ReviewChangeConverter"/>), puts what is set outside the lyrics on the field that sets it, and fits the flags
    /// to the room.
    /// </summary>
    /// <remarks>
    /// <para>Every flag asks for one change (owner decision, 2026-12-21). A difficulty the reviewer has no copy of is left out.</para>
    /// <para>What the reviewer already has a flag for this round (<see cref="ReviewChangeInput.Said"/>) is left out before
    /// the flags are fitted to the room.</para>
    /// </remarks>
    public sealed class TypeBeatReviewChangeConverter : IReviewChangeConverter
    {
        private const string retime_line = "Re-time this line";

        public TypeBeatReviewChangeConverter()
        {
            LyricBeatmapDecoder.Register();
        }

        public ReviewChangeResult Convert(ReviewChangeInput input, CancellationToken cancellationToken = default)
        {
            var difficulties = input.Difficulties;
            var found = find(difficulties, false, cancellationToken);
            var flags = settings(found, false);

            for (int i = 0; i < found.Length; i++)
            {
                foreach (var flag in found[i]?.Flags ?? Array.Empty<APIMapReviewFlag>())
                    flags.Add((flag, i));
            }

            foreach (var (flag, difficulty) in flags)
            {
                flag.BeatmapId = difficulty is int on ? difficulties[on].OnlineId : null;
                flag.BeatmapMd5 = difficulty is int of ? difficulties[of].Md5.ToLowerInvariant() : null;
            }

            var said = input.Said ?? Array.Empty<APIMapReviewFlag>();
            int alreadySaid = flags.RemoveAll(f => said.Any(flag => ReviewChangeInput.SaysTheSame(f.Flag, flag)
                                                                    || (timesOneLine(f.Flag) && ReviewChangeInput.SaysTheSame(retimeOf(f.Flag, found[f.Difficulty!.Value]!), flag))));

            foldTimings(flags, found, input.Room);

            // What is on the whole map matters most, then each difficulty in the order of its song.
            var kept = flags.Select(f => f.Flag).OrderBy(f => f.Scope == MapReviewWire.SCOPE_SETTING || f.Scope == MapReviewWire.SCOPE_DIFFICULTY ? 0 : 1).Take(Math.Max(0, input.Room)).ToArray();

            return new ReviewChangeResult(kept, flags.Count - kept.Length, alreadySaid);
        }

        public IReadOnlyList<VersionChange> Compare(IReadOnlyList<ReviewChangeDifficulty> difficulties, CancellationToken cancellationToken = default)
        {
            var found = find(difficulties, true, cancellationToken);
            var changes = settings(found, true).Select(f => new VersionChange(f.Difficulty, ReviewFlagText.Place(f.Flag), f.Flag.Text!, f.Flag)).ToList();

            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is ReviewDifficultyChanges here)
                    changes.AddRange(here.Flags.Zip(here.Places, (flag, place) => new VersionChange(i, place, flag.Text!, flag)));
            }

            return changes;
        }

        public double? TimeOf(APIMapReviewFlag flag, IBeatmap openMap)
        {
            // Added, removed or reading otherwise since: the open map is not searched for what it was.
            if (flag.NewerMs is not double newer)
                return flag.TargetMs ?? flag.AnchorMs;

            var lines = TypeBeatEditorOperations.OrderedLines(openMap.HitObjects).Select(h => h.Line).ToArray();

            // The resolver goes by the older chart, where a line next to it with the same text may have been in its place.
            var alike = flag.UnitIndex != null
                ? lines.SelectMany(l => l.Units).Where(u => u.Text == flag.WordText).Select(u => u.StartTime)
                : lines.Where(l => ReviewAnchors.LineTextMatches(l, flag.LineText!)).Select(l => l.StartTime);

            if (alike.Where(t => Math.Abs(t - newer) <= ReviewAnchorResolver.NEAR_MS).OrderBy(t => Math.Abs(t - newer)).Cast<double?>().FirstOrDefault() is double nearest)
                return nearest;

            var anchor = ReviewAnchorResolver.Resolve(flag, lines);

            // Whatever else stands there now is not what changed.
            if (anchor.State is not (ReviewAnchorState.Exact or ReviewAnchorState.Moved))
                return newer;

            var line = lines[anchor.LineIndex];
            return anchor.UnitIndex >= 0 ? line.Units[anchor.UnitIndex].StartTime : line.StartTime;
        }

        public ReviewRepeats? FindRepeats(APIMapReviewFlag flag, IReadOnlyList<ReviewChangeDifficulty> difficulties, IReadOnlyList<APIMapReviewFlag> said, CancellationToken cancellationToken = default)
            => ReviewRepeatFinder.Find(flag, difficulties, said, cancellationToken);

        public IReadOnlyList<VersionPreviewLine> LinesOf(string chart)
            => HitObjectsOf(chart).Select(h => PreviewOf(h.Line)).ToArray();

        /// <summary>A chart's lines, in the editor's order.</summary>
        internal static IReadOnlyList<TypeBeatHitObject> HitObjectsOf(string chart) => TypeBeatEditorOperations.OrderedLines(decode<Beatmap>(chart).HitObjects);

        internal static VersionPreviewLine PreviewOf(LyricLine line)
        {
            double[] marks = EditorTickTimes.Collect(new[] { line }).syllableBoundaries.Distinct().Order().ToArray();

            return new VersionPreviewLine(line.StartTime, line.SingEndTime, line.EndTime,
                line.Units.Select(u => new VersionPreviewWord(u.Text, u.StartTime, u.EndTime, marks.Where(t => t > u.StartTime && t < u.EndTime).ToArray(), spansOf(u), false))
                    .Concat(line.BackingVocals.Select(b => new VersionPreviewWord(b.Text, b.StartTime, b.EndTime, Array.Empty<double>(), Array.Empty<VersionPreviewSpan>(), true))).ToArray());
        }

        private static VersionPreviewSpan[] spansOf(TimedUnit unit)
            => unit.Pauses.Select(p => new VersionPreviewSpan(p.StartTime, p.EndTime, p.SplitChar, false))
                   .Concat(HeldWord.UsableHolds(unit).Select(h => new VersionPreviewSpan(h.StartTime, h.EndTime, h.Char, true))).ToArray();

        /// <summary>What differs on each difficulty, or null for one there is no copy of.</summary>
        private static ReviewDifficultyChanges?[] find(IReadOnlyList<ReviewChangeDifficulty> difficulties, bool history, CancellationToken cancellationToken)
        {
            var found = new ReviewDifficultyChanges?[difficulties.Count];

            for (int i = 0; i < difficulties.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var difficulty = difficulties[i];

                if (difficulty.LocalText == null)
                    continue;

                found[i] = string.Equals(difficulty.UploadedText, difficulty.LocalText, StringComparison.Ordinal)
                    ? new ReviewDifficultyChanges(Array.Empty<LyricLine>(), Array.Empty<APIMapReviewFlag>(), Array.Empty<ReviewSettingChange>(), Array.Empty<string>())
                    : ReviewChangeConverter.Convert(decode<Beatmap>(difficulty.UploadedText), decode<Storyboard>(difficulty.UploadedText),
                        decode<Beatmap>(difficulty.LocalText), decode<Storyboard>(difficulty.LocalText), history);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return found;
        }

        /// <summary>
        /// What is set outside the lyrics, on the field that sets it. That flag is for every difficulty, so anything but the
        /// song's own metadata only goes there when every difficulty has the change, and else on each difficulty that does,
        /// like whatever no field sets and metadata the copies don't agree on. In <paramref name="history"/>, where nothing is sent,
        /// that is still on its field.
        /// </summary>
        private static List<(APIMapReviewFlag Flag, int? Difficulty)> settings(IReadOnlyList<ReviewDifficultyChanges?> found, bool history)
        {
            var flags = new List<(APIMapReviewFlag, int?)>();
            var changes = found.SelectMany((f, i) => (f?.Settings ?? Array.Empty<ReviewSettingChange>()).Select(change => (Change: change, Difficulty: i))).ToArray();

            foreach (var field in changes.GroupBy(c => (c.Change.Field?.SettingKey, c.Change.Field == null ? c.Change.Text : null)))
            {
                var first = field.First().Change;
                bool agreed = field.All(c => c.Change.Text == first.Text) && ((first.OfSong && !history) || field.Count() == found.Count);

                if (first.Field != null && agreed)
                    flags.Add((ReviewChangeText.Flag(first.Field, ReviewFlagKind.Other, text: first.Text), null));
                else
                {
                    flags.AddRange(field.Select(c => (ReviewChangeText.Flag((history ? c.Change.Field : null) ?? ReviewAnchors.CaptureDifficulty(), ReviewFlagKind.Other, text: c.Change.Text),
                        (int?)c.Difficulty)));
                }
            }

            return flags;
        }

        /// <summary>
        /// When there are more flags than <paramref name="room"/>, asks for lines with more than half their words flagged for
        /// when they are sung to be timed again instead, those with the most such flags first, until the flags fit.
        /// </summary>
        private static void foldTimings(List<(APIMapReviewFlag Flag, int? Difficulty)> flags, IReadOnlyList<ReviewDifficultyChanges?> found, int room)
        {
            var lines = flags.Where(f => timesOneLine(f.Flag)).GroupBy(f => (f.Difficulty, f.Flag.LineIndex))
                             .Where(line => line.Count() > 1
                                            && line.SelectMany(wordsTimedBy).OfType<int>().Distinct().Count() * 2 > found[line.Key.Difficulty!.Value]!.UploadLines[line.Key.LineIndex!.Value].Units.Count)
                             .OrderByDescending(line => line.Count()).ToArray();

            foreach (var line in lines.TakeWhile(_ => flags.Count > room))
            {
                var retime = retimeOf(line.First().Flag, found[line.Key.Difficulty!.Value]!);

                flags[flags.IndexOf(line.First())] = (retime, line.Key.Difficulty);
                flags.RemoveAll(line.Contains);
            }
        }

        /// <summary>The word a flag times, and the next one when it is about the edge they share.</summary>
        private static IEnumerable<int?> wordsTimedBy((APIMapReviewFlag Flag, int? Difficulty) f)
            => new[] { f.Flag.UnitIndex, f.Flag.Text != null ? f.Flag.UnitIndex + 1 : null };

        /// <summary>Whether a flag only says when one line, or part of a word, is sung.</summary>
        private static bool timesOneLine(APIMapReviewFlag flag)
            => ReviewFlags.KindOf(flag) is ReviewFlagKind.Early or ReviewFlagKind.Late && (flag.LineCount ?? 1) == 1;

        /// <summary>The flag that asks for the line <paramref name="flag"/> is on to be timed again.</summary>
        private static APIMapReviewFlag retimeOf(APIMapReviewFlag flag, ReviewDifficultyChanges difficulty)
        {
            var retime = ReviewChangeText.Flag(ReviewAnchors.CaptureLines(difficulty.UploadLines, flag.LineIndex!.Value, 1), ReviewFlagKind.Other, text: retime_line);

            retime.BeatmapId = flag.BeatmapId;
            retime.BeatmapMd5 = flag.BeatmapMd5;
            return retime;
        }

        private static T decode<T>(string text)
            where T : new()
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            using var reader = new LineBufferedReader(stream);

            return Decoder.GetDecoder<T>(reader).Decode(reader);
        }
    }
}
