// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    public partial class LyricLineDisplay
    {
        /// <summary>Approach-only timing: holds own their span, and the letters they hand off to wait for the release.</summary>
        private (double start, double end) approachBarSpan(int index)
        {
            if (holdDurations[index] > 0)
                return (Line.Cells[index].HoldStart!.Value, Line.Cells[index].HoldEnd!.Value);

            var span = sungSpan(index);
            int word = Line.WordIndexOf(index);
            if (word < 0 || span.start == span.end) // judged on one moment, so its bar lands there
                return span;

            // Walked over the whole word: a hyphen typed as a space sits in no syllable, and Easy judges the word as one.
            for (int i = index - 1, next = index; i >= Line.Words[word].StartCell; i--)
            {
                if (!Line.Cells[i].IsCountable)
                    continue;

                double due;
                if (holdDurations[i] > 0)
                    due = Line.Cells[i].HoldEnd!.Value;
                else if (sungSpan(i).start > span.start) // a stretched or freestyle letter, judged on its own target
                    due = Line.Cells[next].TargetTime;
                else
                {
                    next = i;
                    continue;
                }

                // A hold's hand-off stops at a hyphen or a rest, so a letter past one can be due before the release.
                span.start = Math.Max(span.start, Math.Min(Line.Cells[index].TargetTime, due));
                return (span.start, Math.Max(span.start, span.end));
            }

            return span;
        }

        /// <summary>
        /// <paramref name="first"/> is the candidate bar owner; <paramref name="second"/> is its preceding
        /// duplicate owner or a cell to extend across. A held cell keeps a bar of its own, and so does a
        /// point-judged cell; cells judged on one shared span (and window) draw one.
        /// </summary>
        private bool sharesApproachBar(int first, int second)
        {
            if (holdDurations[first] > 0 || holdDurations[second] > 0)
                return false;

            var judged = sungSpan(first);

            if (judged.start == judged.end)
                return false;

            return Line.Cells[second].IsCountable && approachBarSpan(first) == approachBarSpan(second)
                                                    && windowsFor(first) == windowsFor(second);
        }

        public (Vector2 Position, float Alpha) FloatingHoldBarSample(int index, float trackFraction) =>
            index >= 0 && index < floatingBars.Length && floatingBars[index] is { } bar ? bar.HoldSample(trackFraction) : default;

        /// <summary>
        /// Paints the flat (non-hold) approach bars. A flat bar is only on screen from its fade-in
        /// before arrival to the end of its release, so the cells inside that window borrow a bar
        /// from a small pool and hand it back after; a hold's ramp keeps its own
        /// <see cref="FloatingIndicatorBar"/>. Same rules and the same inputs as when every cell
        /// owned an always-present bar: in particular the cells' alpha is last frame's, because those
        /// bars updated before the cells did.
        /// </summary>
        private void updateFlatApproachBars()
        {
            double time = sungTime;

            for (int index = 0; index < flatApproachBars.Length; index++)
            {
                var bar = flatApproachBars[index];

                if (holdDurations[index] > 0 || !flatApproachBarGeometry(index, time, out float alpha, out Vector2 position, out Vector2 size))
                {
                    if (bar != null)
                        reclaimFlatApproachBar(index, bar);

                    continue;
                }

                if (bar == null)
                {
                    if (!idleFlatApproachBars.TryPop(out bar))
                    {
                        content.Add(bar = pool.FlatApproachBars.TryPop(out var shared)
                            ? shared
                            : new Box
                            {
                                BypassAutoSizeAxes = Axes.Both,
                                Depth = -0.5f,
                                Alpha = 0,
                            });
                    }

                    flatApproachBars[index] = bar;
                    shownFlatApproachBars++;
                }

                bar.Alpha = alpha;
                bar.Position = position;
                bar.Size = size;
                bar.Colour = paceColourFor(index);
            }
        }

        private void reclaimFlatApproachBar(int index, Box bar)
        {
            bar.Alpha = 0;
            flatApproachBars[index] = null;
            idleFlatApproachBars.Push(bar);
            shownFlatApproachBars--;
        }

        /// <summary>Where a cell's flat approach bar is this frame, or false while it draws none.</summary>
        private bool flatApproachBarGeometry(int index, double time, out float alpha, out Vector2 position, out Vector2 size)
        {
            alpha = 0;
            position = size = Vector2.Zero;

            if (!approachBarsEnabled || index >= cells.Length || !Line.Cells[index].IsCountable)
                return false;

            var span = approachBarSpan(index);
            // Bars land on the sung target at Approach Bar Alignment 100%, and earlier by that share of
            // GreatEarly below it, independently of Indicator Alignment. Only the arrival moves: the
            // release still follows the span's end and its Great window.
            double arrival = approachBarArrival(index, span.start);
            double releaseWindowEnd = span.end + windowsFor(index).GreatLate;
            float release = IndicatorRelease(time, releaseWindowEnd);
            if (double.IsNaN(time) || time < arrival - syllableFadeInDuration || release <= 0)
                return false;
            float progress = SyllableFadeInProgress(time, arrival, syllableFadeInDuration);
            float fadeIn = SyllableFadeInProgress(time, arrival - syllableFadeInDuration + approach_bar_fade_in_duration_ms,
                approach_bar_fade_in_duration_ms);
            if (index > 0 && sharesApproachBar(index, index - 1))
                return false;
            int end = index + 1;
            while (end < cells.Length && sharesApproachBar(index, end))
                end++;
            float visible = 1;
            for (int i = index; i < end; i++)
                visible = Math.Min(visible, cellVisibleAlpha(i));
            alpha = fadeIn * release * visible;
            position = new Vector2(cellX[index], glyphHeight + SWEEP_RAIL_OFFSET * SizeRatio
                + 24 * SizeRatio * (1 - progress));
            size = new Vector2(cellX[end] - cellX[index], SWEEP_RAIL_HEIGHT * SizeRatio);
            return true;
        }

        /// <summary>A hold cell's approach bar: its ramp animates the whole held track, every frame.</summary>
        private sealed partial class FloatingIndicatorBar : Container
        {
            private readonly LyricLineDisplay owner;
            private readonly int index;
            private readonly HoldApproachRamp ramp;

            public float BarAlpha => Alpha * (ramp.Vertices.Length > 0 ? ramp.Vertices[0].Alpha : 0);

            public (Vector2 Position, float Alpha) HoldSample(float fraction) => ramp.ScreenSample(fraction);

            public FloatingIndicatorBar(LyricLineDisplay owner, int index)
            {
                this.owner = owner;
                this.index = index;
                AlwaysPresent = true;
                BypassAutoSizeAxes = Axes.Both;
                Depth = -0.5f;
                Alpha = 0;
                Add(ramp = new HoldApproachRamp());
            }

            protected override void Update()
            {
                base.Update();
                Alpha = 0;
                if (!owner.approachBarsEnabled || index >= owner.cells.Length || !owner.Line.Cells[index].IsCountable)
                    return;
                var span = owner.approachBarSpan(index);
                double arrival = owner.approachBarArrival(index, span.start);
                double lead = span.start - arrival;
                double releaseWindowEnd = span.end + owner.windowsFor(index).GreatLate;
                double time = owner.sungTime;
                float trackWidth = owner.HoldTrackWidthAt(index);
                Position = new Vector2(owner.cellX[index], owner.glyphHeight + SWEEP_RAIL_OFFSET * owner.SizeRatio);
                Size = new Vector2(owner.cellX[index + 1] - owner.cellX[index], SWEEP_RAIL_HEIGHT * owner.SizeRatio);
                Colour = owner.paceColourFor(index);
                Alpha = owner.cellVisibleAlpha(index);
                // The whole hold track lands early by the same lead, so its touchdown keeps pace with the hold.
                ramp.UpdateRamp(time, arrival, span.end - lead, Width - trackWidth, trackWidth,
                    owner.syllableFadeInDuration, releaseWindowEnd,
                    24 * owner.SizeRatio, Height);
            }
        }
    }
}
