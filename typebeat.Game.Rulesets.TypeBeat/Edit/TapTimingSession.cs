// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// A live tap-timing recording. Record-then-commit: this holds the QUEUE of word slots being
    /// timed, a snapshot of the lines it was started against, and a plain <see cref="List{T}"/> of
    /// song times. Nothing here touches the beatmap; entering and leaving tap mode without
    /// committing leaves zero trace (and no undo entry), and the whole pass lands in one shot via
    /// <see cref="TapTimingBuilder.Build"/>.
    ///
    /// <para>Because the taps are just a list, transport control is trivial: pausing holds, resuming
    /// carries on, and seeking backwards drops every tap at or after the seek point
    /// (<see cref="TruncateFrom"/>), which rewinds the queue by exactly the same amount.</para>
    /// </summary>
    public sealed class TapTimingSession
    {
        /// <summary>Taps closer together than this are treated as a double-fire and ignored.</summary>
        public const double MIN_TAP_GAP_MS = TypeBeatEditorOperations.MIN_SPAN_MS;

        /// <summary>The lines the session was started against (the commit is built from these).</summary>
        public IReadOnlyList<LyricLine> Lines { get; }

        /// <summary>
        /// The tap slots being timed, contiguous in sheet order. One slot per SYLLABLE: an undivided
        /// word is a single slot, a word carrying subdivisions is one slot per syllable.
        /// </summary>
        public IReadOnlyList<TapTarget> Queue { get; }

        private readonly List<double> taps = new List<double>();

        /// <summary>The recorded song times, ascending. One per timed word, in queue order.</summary>
        public IReadOnlyList<double> Taps => taps;

        private readonly List<double?> releases = new List<double?>();

        /// <summary>How long the timing key must stay down for a press to be a hold rather than a tap.</summary>
        public const double HOLD_THRESHOLD_MS = 250;

        /// <summary>The key-up time of each tap that was held long enough to be a hold, else null. Parallel to <see cref="Taps"/>.</summary>
        public IReadOnlyList<double?> Releases => releases;

        public TapTimingSession(IReadOnlyList<LyricLine> lines, IReadOnlyList<TapTarget> queue)
        {
            Lines = lines;
            Queue = queue;
        }

        /// <summary>Whether this pass times the BACKING track (backlog 501) rather than the typed words.</summary>
        public bool Backing => Queue.Count > 0 && Queue[0].Backing;

        /// <summary>How many slots have been timed so far.</summary>
        public int TappedCount => taps.Count;

        /// <summary>The lines every word of which has been timed so far.</summary>
        public IReadOnlyList<int> TimedLines => Backing
            ? Array.Empty<int>()
            : Queue.Take(TappedCount).GroupBy(t => t.LineIndex)
                   .Where(line => line.Count() == Lines[line.Key].Units.Sum(TapTimingBuilder.SyllableCount))
                   .Select(line => line.Key).ToArray();

        /// <summary>Whether every queued slot has a tap (the pass is finished, nothing left to time).</summary>
        public bool QueueComplete => taps.Count >= Queue.Count;

        /// <summary>The most recent tap, or null before the first one.</summary>
        public double? LastTapTime => taps.Count > 0 ? taps[^1] : null;

        /// <summary>The word slot the next tap will time, or null when the queue is exhausted.</summary>
        public TapTarget? NextTarget => QueueComplete ? null : Queue[taps.Count];

        /// <summary>The text of the queued word at <paramref name="index"/>, or empty when out of range.</summary>
        public string WordAt(int index)
        {
            if (index < 0 || index >= Queue.Count)
                return string.Empty;

            var target = Queue[index];

            if (target.LineIndex < 0 || target.LineIndex >= Lines.Count)
                return string.Empty;

            if (target.Backing)
                return backingAt(target) is BackingVocal word ? word.Text : string.Empty;

            var units = Lines[target.LineIndex].Units;
            return target.UnitIndex >= 0 && target.UnitIndex < units.Count ? units[target.UnitIndex].Text : string.Empty;
        }

        /// <summary>The backing entry a backing slot points at, or null outside the sheet.</summary>
        private BackingVocal? backingAt(TapTarget target)
        {
            if (target.LineIndex < 0 || target.LineIndex >= Lines.Count)
                return null;

            var words = Lines[target.LineIndex].BackingVocals;
            return target.UnitIndex >= 0 && target.UnitIndex < words.Count ? words[target.UnitIndex] : null;
        }

        /// <summary>
        /// The text of the SYLLABLE at <paramref name="index"/>: the whole word for an undivided
        /// one, otherwise the run of characters that syllable drives (see
        /// <see cref="TapTimingBuilder.SyllableTextOf"/>). Empty when out of range.
        /// </summary>
        public string SyllableTextAt(int index)
        {
            if (index < 0 || index >= Queue.Count)
                return string.Empty;

            var target = Queue[index];

            if (target.LineIndex < 0 || target.LineIndex >= Lines.Count)
                return string.Empty;

            // A backing entry is already the piece one tap times.
            if (target.Backing)
                return backingAt(target) is BackingVocal word ? word.Text : string.Empty;

            var units = Lines[target.LineIndex].Units;

            if (target.UnitIndex < 0 || target.UnitIndex >= units.Count)
                return string.Empty;

            var unit = units[target.UnitIndex];
            return TapTimingBuilder.SyllableTextOf(unit.Text, target.SyllableIndex, TapTimingBuilder.SyllableCount(unit));
        }

        /// <summary>Whether the slot at <paramref name="index"/> is a word's first syllable (its start).</summary>
        public bool StartsWord(int index)
        {
            if (index < 0 || index >= Queue.Count)
                return false;

            var target = Queue[index];
            return target.Backing ? backingAt(target) is not BackingVocal { Joined: true } : target.SyllableIndex == 0;
        }

        /// <summary>Whether the queued slot at <paramref name="index"/> opens a new lyric line.</summary>
        public bool StartsLine(int index)
            => index >= 0 && index < Queue.Count && (index == 0 || Queue[index - 1].LineIndex != Queue[index].LineIndex);

        /// <summary>
        /// Records a tap at <paramref name="songTime"/>. Refused (returns false) once the queue is
        /// exhausted, or when the tap lands within <see cref="MIN_TAP_GAP_MS"/> of the previous one
        /// (a key repeat or a double fire, never two real words).
        /// </summary>
        public bool Tap(double songTime)
        {
            if (QueueComplete)
                return false;

            double time = Math.Max(0, songTime);

            if (taps.Count > 0 && time < taps[^1] + MIN_TAP_GAP_MS)
                return false;

            taps.Add(time);
            releases.Add(null);
            return true;
        }

        /// <summary>
        /// Records the key-up of the last tap at <paramref name="songTime"/>. It becomes a hold only when
        /// the key was down at least <see cref="HOLD_THRESHOLD_MS"/>; returns whether it did.
        /// </summary>
        public bool Release(double songTime)
        {
            if (taps.Count == 0 || songTime - taps[^1] < HOLD_THRESHOLD_MS)
                return false;

            releases[^1] = songTime;
            return true;
        }

        /// <summary>Drops the most recent tap (the mapper fumbled one word). False when there is none.</summary>
        public bool UndoLastTap()
        {
            if (taps.Count == 0)
                return false;

            taps.RemoveAt(taps.Count - 1);
            releases.RemoveAt(releases.Count - 1);
            return true;
        }

        /// <summary>
        /// Drops every tap at or after <paramref name="songTime"/>: what a backward seek means.
        /// Returns whether anything was dropped.
        /// </summary>
        public bool TruncateFrom(double songTime)
        {
            int keep = taps.Count;

            while (keep > 0 && taps[keep - 1] >= songTime)
                keep--;

            if (keep == taps.Count)
                return false;

            taps.RemoveRange(keep, taps.Count - keep);
            releases.RemoveRange(keep, releases.Count - keep);
            return true;
        }

        /// <summary>The sheet this session commits to, built in one shot from the recorded taps.</summary>
        public IReadOnlyList<LyricLine> BuildCommit() => Backing
            ? BackingTapTiming.Build(Lines, Queue, taps, releases)
            : TapTimingBuilder.Build(Lines, Queue, taps, releases);
    }
}
