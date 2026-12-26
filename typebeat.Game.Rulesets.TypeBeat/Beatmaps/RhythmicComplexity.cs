// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// Unified rhythmic-complexity scan over timed musical events (word/syllable onsets, point-timed
    /// freestyle/stretch keypresses, and hold starts &amp; releases).
    ///
    /// <para>Unlike the legacy three-point press scan, real breaks longer than
    /// <see cref="DefaultBreakMs"/> reset rhythmic continuity instead of stitching lines across
    /// instrumental silence. Rhythm load comes from:
    /// <list type="bullet">
    /// <item><description>cadence-weighted inter-onset-interval (IOI) ratio changes (syncopation,
    /// subdivision switches, accelerations), with judgement-window slack so steady rhythms and
    /// small timing wobble pay nothing;</description></item>
    /// <item><description>tap &lt;-&gt; hold state transitions and short hold releases at high cadence
    /// (decayed by hold duration so long static holds pay essentially zero).</description></item>
    /// </list>
    /// </para>
    /// </summary>
    public static class RhythmicComplexity
    {
        /// <summary>Rolling distance kept for legacy callers.</summary>
        public const int Horizon = 3;

        /// <summary>Floor weight kept for legacy callers.</summary>
        public const double WeightFloor = 0.02;

        /// <summary>Cap on any rhythm multiplier read off the load.</summary>
        public const double MaxMultiplier = 2.0;

        /// <summary>Gaps longer than this (ms) reset rhythmic continuity (no cross-break stitching).</summary>
        public const double DefaultBreakMs = 900.0;

        /// <summary>Default timing slack (ms) absorbed by judgement windows before charging syncopation.</summary>
        public const double DefaultSlackMs = 35.0;

        /// <summary>
        /// A hold released this close (ms) before the next onset is one handoff motion, and one released
        /// <see cref="HoldSeparateMs"/> or more before it is an event of its own. In between it is partly both.
        /// </summary>
        public const double HoldHandoffMs = 45.0;

        /// <summary>The gap (ms) from which a hold release is fully separate from the next onset.</summary>
        public const double HoldSeparateMs = 95.0;

        /// <summary>
        /// How many merge limits, evenly spaced in log time between the two gaps above, the scan is averaged
        /// over. One fixed limit made the rating jump when a release crossed it by a millisecond, so speeding a
        /// hold map up could lower its rating by 17%.
        /// </summary>
        private const int hold_merge_steps = 16;

        /// <summary>Extra slack multiplier on plain (non-hold) freestyle pairs, matching <c>SyncWindows.FREESTYLE_WINDOW_SCALE = 2</c>.</summary>
        public const double PlainFreestyleSlackMultiplier = 2.2;

        /// <summary>One timed event in the unified rhythmic stream.</summary>
        public readonly record struct EventPoint(
            double TimeMs,
            bool IsHoldStart,
            bool IsHoldRelease,
            bool IsFreestyle,
            double HoldDurationMs,
            int SpanChars = 1);

        /// <summary>One interval's measured rhythm load, spread across [<see cref="StartMs"/>, <see cref="EndMs"/>].</summary>
        public readonly record struct IntervalLoad(double StartMs, double EndMs, double Load);

        /// <summary>Legacy press record retained for source compatibility.</summary>
        public readonly record struct Press(double Lo, double Hi, double Target, double Idle, double Weight, int WordIndex = -1);

        /// <summary>Legacy split result retained for source compatibility.</summary>
        public readonly record struct Split(double Load, double[] Press, int Checks, int Changed, double Worst);

        /// <summary>
        /// Scans a unified event stream and returns per-interval rhythm loads plus their total.
        /// Events need not arrive sorted; near-simultaneous events (&lt; 5 ms) are coalesced before measuring
        /// IOIs, and tight hold-to-press handoffs merge gradually (see <see cref="HoldHandoffMs"/>).
        /// </summary>
        public static double ScanEvents(
            IReadOnlyList<EventPoint> rawEvents,
            double breakMs,
            double slackMs,
            double armSlackMultiplier,
            double holdSwitchWeight,
            List<IntervalLoad> into)
        {
            into.Clear();

            if (rawEvents.Count < 2)
                return 0;

            var sorted = new List<EventPoint>(rawEvents);
            sorted.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));

            // The merge limit only matters where a hold is released.
            if (!sorted.Exists(e => e.IsHoldRelease))
                return scanMerged(sorted, HoldHandoffMs, breakMs, slackMs, armSlackMultiplier, holdSwitchWeight, 1, into);

            double total = 0;

            for (int step = 0; step < hold_merge_steps; step++)
            {
                double limit = HoldHandoffMs * Math.Pow(HoldSeparateMs / HoldHandoffMs, (step + 0.5) / hold_merge_steps);
                total += scanMerged(sorted, limit, breakMs, slackMs, armSlackMultiplier, holdSwitchWeight, 1.0 / hold_merge_steps, into);
            }

            return total;
        }

        /// <summary>One scan with hold releases merged up to <paramref name="mergeMs"/> before the next onset. Appends its loads, scaled by <paramref name="share"/>.</summary>
        private static double scanMerged(
            List<EventPoint> sorted,
            double mergeMs,
            double breakMs,
            double slackMs,
            double armSlackMultiplier,
            double holdSwitchWeight,
            double share,
            List<IntervalLoad> into)
        {
            // Coalesce near-simultaneous events (< 5 ms) and merge hold releases that hand off
            // directly into the next press so a tight handoff is scored as a hold transition
            // rather than a phantom micro-IOI spike.
            var ev = new List<EventPoint>(sorted.Count);

            foreach (EventPoint e in sorted)
            {
                if (ev.Count > 0 && Math.Abs(e.TimeMs - ev[^1].TimeMs) < 5.0)
                {
                    EventPoint prev = ev[^1];
                    ev[^1] = prev with
                    {
                        IsHoldStart = prev.IsHoldStart || e.IsHoldStart,
                        IsHoldRelease = prev.IsHoldRelease || e.IsHoldRelease,
                        HoldDurationMs = Math.Max(prev.HoldDurationMs, e.HoldDurationMs),
                        SpanChars = Math.Max(prev.SpanChars, e.SpanChars),
                    };
                }
                else if (ev.Count > 0 && ev[^1].IsHoldRelease && !e.IsHoldRelease && (e.TimeMs - ev[^1].TimeMs) <= mergeMs)
                {
                    EventPoint prev = ev[^1];
                    ev[^1] = e with
                    {
                        IsHoldRelease = true,
                        HoldDurationMs = Math.Max(prev.HoldDurationMs, e.HoldDurationMs),
                    };
                }
                else
                {
                    ev.Add(e);
                }
            }

            double total = 0;

            for (int i = 1; i < ev.Count; i++)
            {
                double dt = ev[i].TimeMs - ev[i - 1].TimeMs;

                if (dt <= 5.0 || dt > breakMs)
                    continue;

                double rateHz = 1000.0 / dt;
                double cadenceWeight = Math.Pow(Math.Min(1.0, rateHz / 8.0), 1.25);
                double rScore = 0;

                // (a) IOI ratio change (syncopation / subdivision switch / acceleration).
                // Skip cross-granularity comparisons between a multi-char regular word span and a
                // single-key freestyle tap interval.
                if (i >= 2)
                {
                    double dtPrev = ev[i - 1].TimeMs - ev[i - 2].TimeMs;
                    bool mixedGranularity = (ev[i - 1].SpanChars >= 2 && ev[i - 2].IsFreestyle)
                                            || (ev[i - 2].SpanChars >= 2 && ev[i - 1].IsFreestyle);

                    if (!mixedGranularity && dtPrev > 5.0 && dtPrev <= breakMs)
                    {
                        double absDiff = Math.Abs(dt - dtPrev);
                        bool plainFsPair = ev[i].IsFreestyle && ev[i - 1].IsFreestyle
                                           && !ev[i].IsHoldStart && !ev[i].IsHoldRelease
                                           && !ev[i - 1].IsHoldStart && !ev[i - 1].IsHoldRelease;
                        double slack = (plainFsPair ? slackMs * PlainFreestyleSlackMultiplier : slackMs) * armSlackMultiplier;

                        if (absDiff > slack)
                        {
                            double ratio = Math.Max(dt, dtPrev) / Math.Min(dt, dtPrev);
                            double eff = (absDiff - slack) / Math.Max(dt, dtPrev);
                            double logRatio = Math.Min(2.0, Math.Log(ratio));
                            double pairCadence = Math.Pow(Math.Min(1.0, (2000.0 / (dt + dtPrev)) / 8.0), 1.25);
                            rScore += logRatio * eff * pairCadence;
                        }
                    }
                }

                // (b) Tap <-> Hold state transition & short hold release control.
                bool prevHold = ev[i - 1].IsHoldStart || ev[i - 1].IsHoldRelease;
                bool curHold = ev[i].IsHoldStart || ev[i].IsHoldRelease;

                if (ev[i].IsHoldRelease)
                {
                    double shortFactor = Math.Exp(-ev[i].HoldDurationMs / 450.0);
                    rScore += holdSwitchWeight * shortFactor * cadenceWeight;
                }
                else if (prevHold != curHold)
                {
                    rScore += 0.5 * holdSwitchWeight * cadenceWeight;
                }

                if (rScore > 0)
                {
                    into.Add(new IntervalLoad(ev[i - 1].TimeMs, ev[i].TimeMs, rScore * share));
                    total += rScore * share;
                }
            }

            return total;
        }

        /// <summary>Legacy rolling scan retained for source compatibility.</summary>
        public static Split Scan(IReadOnlyList<Press> presses, int horizon = Horizon)
        {
            var split = new double[presses.Count];
            double load = 0;
            int checks = 0, changed = 0;
            double worst = 0;

            if (presses.Count == 0)
                return new Split(0, split, 0, 0, 0);

            int step = Math.Max(1, Math.Min(16, horizon));
            int[] distances = { step, 2 * step, 4 * step, 8 * step };

            foreach (int h in distances)
            {
                double scaleLoad = 0;

                for (int i = h; i + h < presses.Count; i++)
                {
                    Press a = presses[i - h], b = presses[i], c = presses[i + h];
                    checks++;

                    double residual = Math.Max(0, Math.Max(a.Lo - 2 * b.Hi + c.Lo, 2 * b.Lo - a.Hi - c.Hi));

                    if (residual <= 1e-9)
                        continue;

                    double error = residual / (1 / a.Weight + 2 / b.Weight + 1 / c.Weight);
                    double elapsed = Math.Max(1e-9, c.Target - a.Target);
                    double active = Math.Max(1e-9, elapsed - (c.Idle - a.Idle));
                    double recovery = Math.Pow(Math.Min(1, active / elapsed), 2);
                    double period = active / (2 * h);
                    double contribution = error / Math.Max(1e-9, period) / ((double)h * h) * recovery;

                    scaleLoad += contribution;

                    double share = contribution / 3 / distances.Length;
                    split[i - h] += share;
                    split[i] += share;
                    split[i + h] += share;
                    changed++;
                    worst = Math.Max(worst, error);
                }

                load += scaleLoad / distances.Length;
            }

            return new Split(load, split, checks, changed, worst);
        }
    }
}
