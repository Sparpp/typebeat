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
        /// <summary>How many of the most recent keypresses <see cref="LiveRollingWpm"/> and <see cref="LiveRawWpm"/> average over.</summary>
        private const int rolling_wpm_window = 30;

        /// <summary>
        /// The least span <see cref="LiveRollingWpm"/> and <see cref="LiveRawWpm"/> divide by, in real
        /// milliseconds. Prevents two or three rapid keypresses at the start of a run (or right after a
        /// break) from spiking to thousands of WPM, while leaving a full 30-character window uncapped up
        /// to nearly 700 WPM.
        /// </summary>
        private const double rolling_wpm_minimum_ms = 500;

        /// <summary>
        /// A real-time gap at least this long between consecutive keypresses resets the rolling WPM
        /// window so a long instrumental break does not drag the readout down across the next 29 presses.
        /// Shorter gaps between lines stay inside the span.
        /// </summary>
        private const double rolling_wpm_break_ms = 5000;

        /// <summary>correctKeypresses / allCharKeypresses; 1.0 before any keypress.</summary>
        public double LiveAccuracy => totalKeypresses == 0 ? 1.0 : correctKeypresses / (double)totalKeypresses;

        /// <summary>
        /// The HUD's live readout: WPM over the last <see cref="rolling_wpm_window"/> accepted
        /// keypresses, updating only when a keypress lands. Display only. Every accepted keypress counts
        /// the moment it lands and a wrong one never does. Japanese internal input counts accepted keys,
        /// including romaji prefixes, rather than the fewer original-script characters their conversions
        /// produce.
        ///
        /// <para>The timestamps use continuous REAL time (<see cref="elapsedRealTimeMs"/>), so normal
        /// gaps between lines are included in the span rather than paused out, and speed-adjusting mods
        /// are already accounted for (the rate must never be applied a second time). A gap of at least
        /// <see cref="rolling_wpm_break_ms"/> resets the window for the next phrase.</para>
        /// </summary>
        public double LiveRollingWpm => rollingWpm.Wpm;

        /// <summary>
        /// Raw WPM over the last <see cref="rolling_wpm_window"/> character keypresses, including
        /// incorrect keypresses (both typed-through typos and Gatekeeper-rejected keys). Uses the same
        /// character window, continuous real-time clock, startup floor, and break reset as
        /// <see cref="LiveRollingWpm"/>. Display only.
        /// </summary>
        public double LiveRawWpm => rawRollingWpm.Wpm;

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

        /// <summary>Ring buffer of accepted keypress timestamps for <see cref="LiveRollingWpm"/>.</summary>
        private RollingWpmWindow rollingWpm;

        /// <summary>Ring buffer of all character keypress timestamps (accepted + wrong) for <see cref="LiveRawWpm"/>.</summary>
        private RollingWpmWindow rawRollingWpm;

        /// <summary>
        /// REAL (wall-clock) milliseconds of song that have passed under <see cref="Update"/>, whatever
        /// the player was doing. Deliberately NOT beatmap milliseconds: <see cref="Update"/> is fed
        /// beatmap times, so each frame is divided by the clock rate that applied over it. Under Half
        /// Time (0.75x) 2000 ms of beatmap time is 2666.67 ms the player really had, and under Double
        /// Time (1.5x) it is 1333.33 ms. Only <see cref="LiveRollingWpm"/> and <see cref="LiveRawWpm"/> read it.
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
        /// Record one accepted keypress at the current REAL time for <see cref="LiveRollingWpm"/> and
        /// <see cref="LiveRawWpm"/>. Nothing reads this back into judgement, so it can never move a
        /// score. <see cref="ProcessBackspace"/> deliberately does NOT pop: the window is what the
        /// player typed, not what the cells currently hold, so backspacing and retyping simply logs
        /// another (later) press.
        /// </summary>
        private void pushRollingSample()
        {
            rollingWpm.Push(elapsedRealTimeMs);
            rawRollingWpm.Push(elapsedRealTimeMs);
        }

        /// <summary>
        /// Record one incorrect character keypress at the current REAL time for <see cref="LiveRawWpm"/>
        /// only. Accepted keypresses are already logged into both windows by <see cref="pushRollingSample"/>.
        /// </summary>
        private void pushRawRollingSample()
        {
            rawRollingWpm.Push(elapsedRealTimeMs);
        }

        /// <summary>
        /// Advance the rolling WPM clock by one frame of <paramref name="beatmapMs"/> beatmap
        /// milliseconds. The readout itself updates only when a keypress lands.
        /// </summary>
        private void advanceRollingWindow(double beatmapMs, double clockRate)
        {
            elapsedRealTimeMs += Math.Max(0, beatmapMs) / sanitisedRate(clockRate);
        }

        private struct RollingWpmWindow
        {
            private double[]? samples;
            private int count;
            private int next;

            public void Reset()
            {
                if (samples != null)
                    Array.Clear(samples);

                count = 0;
                next = 0;
            }

            public void Push(double realTimeMs)
            {
                samples ??= new double[rolling_wpm_window];

                if (count > 0)
                {
                    double newest = samples[(next + rolling_wpm_window - 1) % rolling_wpm_window];

                    if (realTimeMs - newest >= rolling_wpm_break_ms)
                    {
                        count = 0;
                        next = 0;
                    }
                }

                samples[next] = realTimeMs;
                next = (next + 1) % rolling_wpm_window;

                if (count < rolling_wpm_window)
                    count++;
            }

            public double Wpm
            {
                get
                {
                    if (count < 2 || samples == null)
                        return 0;

                    double oldest = samples[count < rolling_wpm_window ? 0 : next];
                    double newest = samples[(next + rolling_wpm_window - 1) % rolling_wpm_window];
                    double spanMs = Math.Max(newest - oldest, rolling_wpm_minimum_ms);

                    // n presses bound n-1 inter-key gaps, so the span covers (n-1) chars' worth of typing.
                    return ((count - 1) / 5.0) / (spanMs / 60000.0);
                }
            }
        }
    }
}
