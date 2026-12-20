// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

// TypingEngine, PACE AND RESULTS: the HUD's rolling WPM window, the live accuracy and sync
// readouts, and the results summary.

using System;
using System.Collections.Generic;

using System.Linq;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay
{
    public sealed partial class TypingEngine
    {
        /// <summary>How much of the most recent real time <see cref="LiveRollingWpm"/> averages over, in milliseconds.</summary>
        private const double rolling_wpm_window_ms = 5000;

        /// <summary>
        /// The least time <see cref="LiveRollingWpm"/> divides by. At the start of a run there is less
        /// than a window behind the player, and two presses a few milliseconds apart would otherwise
        /// read as thousands of WPM; with this the readout climbs from zero instead.
        /// </summary>
        private const double rolling_wpm_minimum_ms = 2500;

        /// <summary>correctKeypresses / allCharKeypresses; 1.0 before any keypress.</summary>
        public double LiveAccuracy => totalKeypresses == 0 ? 1.0 : correctKeypresses / (double)totalKeypresses;

        /// <summary>
        /// The HUD's live readout: WPM over the last <see cref="rolling_wpm_window_ms"/> of real time,
        /// so the number tracks how fast the player is typing RIGHT NOW and reacts as quickly on a slow
        /// section as on a fast one. Display only. Every accepted keypress counts the moment it lands
        /// and a wrong one never does. Japanese internal input counts accepted keys, including romaji
        /// prefixes, rather than the fewer original-script characters their conversions produce.
        ///
        /// <para>THE CLOCK NEVER STOPS. Waiting for the next line, an
        /// instrumental and a pause mid-word all pass as time, so the readout falls through them and
        /// reaches 0 once the window is empty. A clock that stopped between lines joined the end of one
        /// line to the start of the next as if the player had never rested, which read far above what
        /// a typing test gives the same keystrokes (backlog 590).</para>
        ///
        /// <para>The window is REAL time (see <see cref="elapsedRealTimeMs"/>), so a speed-adjusting
        /// mod is already accounted for and the rate must never be applied here a second time.</para>
        /// </summary>
        public double LiveRollingWpm
        {
            get
            {
                if (rollingSamples.Count == 0)
                    return 0;

                double spanMs = Math.Clamp(elapsedRealTimeMs - firstRollingSample!.Value, rolling_wpm_minimum_ms, rolling_wpm_window_ms);

                return (rollingSamples.Count / 5.0) / (spanMs / 60000.0);
            }
        }

        /// <summary>
        /// Mean sync quality (x100) over TIMED cells resolved so far (judged correct + sealed); 100
        /// before anything resolves. SPACE cells are excluded from both halves of the mean since
        /// backlog 148: an untimed space is judged on a zeroed delta, so counting it would hand back
        /// a full 1.0 quality it never earned and lift this readout for free. Out of the numerator
        /// AND the denominator, so a space neither helps nor hurts, which is the same treatment the
        /// sync timeline gives it (see <see cref="ProcessKey"/>).
        ///
        /// <para>DISPLAY ONLY, and only when asked for: the HUD reads this behind
        /// <c>TypeBeatRulesetSetting.ShowSyncMetric</c> (off by default since backlog 251) and
        /// nothing else reads it at all. It is still computed unconditionally, which is what keeps
        /// the toggle a pure display switch.</para>
        /// </summary>
        public double LiveSyncPercent
        {
            get
            {
                var (sum, resolved) = liveMetrics();
                return resolved == 0 ? 100 : 100 * sum / resolved;
            }
        }

        /// <summary>
        /// The <see cref="elapsedRealTimeMs"/> stamps of the accepted keypresses still inside
        /// <see cref="LiveRollingWpm"/>'s window, oldest first.
        /// </summary>
        private readonly Queue<double> rollingSamples = new Queue<double>();

        /// <summary>The stamp of the run's first accepted keypress, or null before there is one.</summary>
        private double? firstRollingSample;

        /// <summary>
        /// REAL (wall-clock) milliseconds of song that have passed under <see cref="Update"/>, whatever
        /// the player was doing. Deliberately NOT beatmap milliseconds: <see cref="Update"/> is fed
        /// beatmap times, so each frame is divided by the clock rate that applied over it. Under Half
        /// Time (0.75x) 2000 ms of beatmap time is 2666.67 ms the player really had, and under Double
        /// Time (1.5x) it is 1333.33 ms. Only <see cref="LiveRollingWpm"/> and the HUD counter showing it read it.
        /// </summary>
        private double elapsedRealTimeMs;

        /// <inheritdoc cref="elapsedRealTimeMs"/>
        public double ElapsedRealTimeMs => elapsedRealTimeMs;

        /// <summary>
        /// The usable magnitude of a clock rate for the WPM divisor. A rewinding clock reports a
        /// NEGATIVE rate, but rewind is a direction and not a speed, and dt is already clamped >= 0, so
        /// the sign is dropped rather than allowed to run the time backwards. A stopped (0) or
        /// non-finite rate carries no speed information at all, so it falls back to 1x instead of
        /// poisoning the accumulator with an infinity or a NaN that every later readout would inherit.
        /// </summary>
        private static double sanitisedRate(double rate)
        {
            double magnitude = Math.Abs(rate);

            return double.IsFinite(magnitude) && magnitude > 0 ? magnitude : 1;
        }

        public ResultsSummary BuildResults()
        {
            // SyncPercent over every TIMED cell: finally-Correct cells contribute SyncQuality(final
            // correct delta); everything else (Missed / Wrong / unresolved) is 0. SPACE cells are
            // out of both the sum and the divisor since backlog 148, for the reason on
            // LiveSyncPercent: their delta is zeroed by rule, so leaving them in would pay a full
            // quality per word gap for nothing and inflate the readout (a map runs roughly one space
            // in six typeable cells, which used to be enough to carry a 90 to an S back when this
            // figure gated the letter grade; backlog 251 cut that tie, and the exclusion outlives it
            // because a readout nobody is graded on still has to be true).
            double qualitySum = 0;

            foreach (var line in lines)
            {
                foreach (var cell in line.Cells)
                {
                    if (isTimed(cell) && cell.State == CellState.Correct && cell.JudgedDelta is double d)
                    {
                        if (JapaneseInputScoring && cell.InputJudgements != null)
                        {
                            foreach (var input in cell.InputJudgements)
                                qualitySum += WindowsFor(cell).SyncQuality(input.Delta);
                            continue;
                        }
                        qualitySum += WindowsFor(cell).SyncQuality(d);
                        if (JapaneseCharacterTiming && cell.FirstEndDelta is double endDelta)
                            qualitySum += WindowsFor(cell).SyncQuality(endDelta);
                    }
                }
            }

            double syncPercent = totalTimedCells == 0 ? 100 : 100 * qualitySum / totalTimedCells;

            return new ResultsSummary
            {
                Accuracy = LiveAccuracy,
                SyncPercent = syncPercent,
                MaxCombo = maxCombo,
                Counts = new Dictionary<JudgementType, int>(counts),
                SyncTimeline = syncTimeline.Where(s => s.HasValue).Select(s => s!.Value).ToArray(),
                Artist = Beatmap.Metadata.Artist,
                Title = Beatmap.Metadata.Title,
            };
        }

        private int cachedSeals;
        private double sealedQuality;
        private int sealedResolved;

        private void clearSealedMetrics()
        {
            cachedSeals = sealedResolved = 0;
            sealedQuality = 0;
        }

        // Seals are strictly ordered. Preserve the exact order of floating-point additions
        // and rescan only the editable tail, including skipped lines and corrections.
        private (double Quality, int Resolved) liveMetrics()
        {
            while (cachedSeals < nextSealIndex)
            {
                addLineMetrics(cachedSeals, ref sealedQuality, ref sealedResolved);
                cachedSeals++;
            }

            double sum = sealedQuality;
            int resolved = sealedResolved;
            for (int i = nextSealIndex; i <= furthestActiveLine; i++)
                addLineMetrics(i, ref sum, ref resolved);

            return (sum, resolved);
        }

        private void addLineMetrics(int i, ref double sum, ref int resolved)
        {
            var cells = lines[i].Cells;
            for (int j = 0; j < cells.Count; j++)
            {
                var cell = cells[j];
                if (!isTimed(cell))
                    continue;

                if (cell.State == CellState.Correct && cell.JudgedDelta is double d)
                {
                    if (JapaneseInputScoring && cell.InputJudgements != null)
                    {
                        foreach (var input in cell.InputJudgements)
                            sum += WindowsFor(cell).SyncQuality(input.Delta);
                        resolved += cell.InputJudgements.Count;
                        continue;
                    }
                    sum += WindowsFor(cell).SyncQuality(d);
                    resolved++;
                    if (JapaneseCharacterTiming && cell.FirstEndDelta is double endDelta)
                    {
                        sum += WindowsFor(cell).SyncQuality(endDelta);
                        resolved++;
                    }
                }
                else if (lineSealed[i])
                {
                    // Missed / still-Wrong at seal: q = 0.
                    resolved += JapaneseInputScoring && JapaneseCharacterTiming && cell.MinimumRomajiInputs > 0
                        ? cell.MinimumRomajiInputs : JapaneseCharacterTiming && cell.EndTargetTime.HasValue ? 2 : 1;
                }
            }
        }

        /// <summary>
        /// Record one accepted keypress at the current REAL time for <see cref="LiveRollingWpm"/>.
        /// Nothing reads this back into judgement, so it can never move a score. <see cref="ProcessBackspace"/>
        /// deliberately does NOT pop: the window is what the player typed, not what the cells currently
        /// hold, so backspacing and retyping simply logs another (later) press.
        /// </summary>
        private void pushRollingSample()
        {
            firstRollingSample ??= elapsedRealTimeMs;
            rollingSamples.Enqueue(elapsedRealTimeMs);
        }

        /// <summary>
        /// Advance the rolling readout's clock by one frame of <paramref name="beatmapMs"/> beatmap
        /// milliseconds, and drop the presses that have left its window.
        /// </summary>
        private void advanceRollingWindow(double beatmapMs, double clockRate)
        {
            elapsedRealTimeMs += Math.Max(0, beatmapMs) / sanitisedRate(clockRate);

            while (rollingSamples.Count > 0 && elapsedRealTimeMs - rollingSamples.Peek() >= rolling_wpm_window_ms)
                rollingSamples.Dequeue();
        }
    }
}
