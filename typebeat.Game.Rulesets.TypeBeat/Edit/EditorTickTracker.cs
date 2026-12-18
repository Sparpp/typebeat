// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Frame-to-frame crossing detector for the compose screen's audible note ticks. Given the
    /// playhead time each running frame, it reports which fixed tick times (word-unit starts) the
    /// playhead swept across since the previous frame: the half-open interval (prev, now].
    ///
    /// It is deliberately state-light and side-effect free so the compose screen owns all the audio:
    /// the screen calls <see cref="Advance"/> only while the editor clock is running and plays a
    /// sample per returned time, and calls <see cref="Reset"/> whenever playback is not advancing
    /// normally (paused, stopped, or right after a manual seek) so the gap that opens up is never
    /// reported as a burst of crossings.
    ///
    /// Non-forward frames (rewind / scrub-back) and implausibly large forward jumps (a seek while
    /// playing) are self-suppressing: they yield no ticks and simply re-anchor the tracker, so the
    /// playhead never "machine-guns" every unit it teleported past.
    /// </summary>
    public sealed class EditorTickTracker
    {
        /// <summary>
        /// Largest forward gap (ms, SONG time) between two consecutive running frames still treated as
        /// ordinary playback. The editor now plays up to 2x (below 1x down to the audio floor), so a
        /// badly hitched frame advances up to twice as far as it used to; anything larger than this is
        /// assumed to be a seek jump and produces no ticks for that frame.
        /// </summary>
        public const double MAX_FRAME_DELTA_MS = 250;

        private readonly double maxFrameDelta;

        /// <summary>Playhead time at the previous running frame, or null when re-anchoring is pending.</summary>
        private double? lastTime;

        public EditorTickTracker(double maxFrameDelta = MAX_FRAME_DELTA_MS)
        {
            this.maxFrameDelta = maxFrameDelta;
        }

        /// <summary>
        /// Forget the previous frame time. The next <see cref="Advance"/> call reports no crossings and
        /// just re-anchors, so a pause gap or a seek target is never swept. Call whenever the clock is
        /// not running (paused/stopped) or immediately after a programmatic seek.
        /// </summary>
        public void Reset() => lastTime = null;

        /// <summary>
        /// Advance to <paramref name="currentTime"/> and return the <paramref name="tickTimes"/> lying in
        /// (previousFrameTime, currentTime], ascending. Returns empty on the first frame after a reset, on
        /// a non-forward frame (rewind/scrub-back), and on an implausibly large forward jump; in every case
        /// the tracker re-anchors to <paramref name="currentTime"/> for the next frame.
        /// </summary>
        /// <param name="currentTime">The editor clock's current playhead time (ms).</param>
        /// <param name="tickTimes">Candidate tick times (ms); order need not be sorted. Read once, not retained.</param>
        public IReadOnlyList<double> Advance(double currentTime, IEnumerable<double> tickTimes)
        {
            double? prev = lastTime;
            lastTime = currentTime;

            // First frame after a reset: nothing to compare against, just anchor.
            if (prev is not double previous)
                return Array.Empty<double>();

            double delta = currentTime - previous;

            // Not moving forward (paused frame slipped through, rewind, scrub-back) or a seek-sized
            // jump: swallow the interval so we never burst-tick across it.
            if (delta <= 0 || delta > maxFrameDelta)
                return Array.Empty<double>();

            List<double>? crossed = null;

            // Indexed when it can be: the screen passes the same lists every frame, and enumerating
            // one through the interface would box its enumerator each time.
            if (tickTimes is IReadOnlyList<double> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    double t = list[i];

                    if (t > previous && t <= currentTime)
                        (crossed ??= new List<double>()).Add(t);
                }
            }
            else
            {
                foreach (double t in tickTimes)
                {
                    if (t > previous && t <= currentTime)
                        (crossed ??= new List<double>()).Add(t);
                }
            }

            if (crossed == null)
                return Array.Empty<double>();

            crossed.Sort();
            return crossed;
        }
    }

    /// <summary>
    /// Collects the compose screen's audible tick times from the live lines, split into the two
    /// streams the screen plays with different samples: WORD-unit starts (the dominant tick) and
    /// syllable-subdivision boundaries (the lighter sub-tick for the draggable dotted lines). The END
    /// of an authored pause ticks with the second stream, exactly as a subdivision boundary does: the
    /// characters after a rest are timed FROM there (see <see cref="Gameplay.PausedWord"/>), so it is
    /// the moment the next character is due and the mapper has to hear it to time the breath. Hold
    /// ticks tick with this stream too, and so does a hold's START when its letter opens the word or
    /// directly follows another held letter (never after an ordinary letter); a hold's end never ticks.
    ///
    /// Dedupe rule: a time that is both a word start and (degenerately) a syllable boundary
    /// belongs to the word stream ONLY; the accented word tick plays alone, never doubled by a
    /// sub-tick at the same instant. Pure: the result depends only on the lines passed, and as a
    /// <see cref="LyricLine"/> is immutable (an edit or undo replaces it rather than changing it), the
    /// screen collects again only when one of its line instances is replaced.
    /// </summary>
    public static class EditorTickTimes
    {
        public static (IReadOnlyList<double> wordStarts, IReadOnlyList<double> syllableBoundaries) Collect(IEnumerable<LyricLine> lines)
        {
            var wordStarts = new List<double>();
            var boundaries = new List<double>();

            foreach (var line in lines)
            {
                foreach (var unit in line.Units)
                {
                    wordStarts.Add(unit.StartTime);

                    for (int i = 0; i < unit.SyllableBoundaries.Count; i++)
                        boundaries.Add(unit.SyllableBoundaries[i]);

                    // Every rest's own END, not its start: the start is where the characters before it
                    // ran out, the end is where the next one lands.
                    foreach (var pause in unit.Pauses)
                        boundaries.Add(pause.EndTime);

                    var holds = HeldWord.UsableHolds(unit);

                    for (int h = 0; h < holds.Count; h++)
                    {
                        var hold = holds[h];
                        boundaries.AddRange(HoldTicks.UsableTicks(hold));

                        // A held letter is pressed at its hold's start. That press ticks where it opens the
                        // word (on the word tick, by the dedupe below) or directly follows another held
                        // letter, so a run of holds sounds every hand-over. After an ordinary letter it stays
                        // silent: that letter's own timing already carries the ear there.
                        if (hold.Char == 0 || (h > 0 && holds[h - 1].Char == hold.Char - 1))
                            boundaries.Add(hold.StartTime);
                    }
                }
            }

            if (boundaries.Count == 0)
                return (wordStarts, boundaries);

            // Filter AFTER the full pass so a boundary coinciding with ANY word start (its own
            // word's degenerate edge or another word's) yields only the word tick.
            var startSet = new HashSet<double>(wordStarts);
            boundaries.RemoveAll(startSet.Contains);

            return (wordStarts, boundaries);
        }
    }
}
