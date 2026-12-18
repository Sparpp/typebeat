// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Timing;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Minimal boundaries view: a thin band directly beneath the waveform timeline showing lyric
    /// LINE boundaries (full-height marks + subtle alternating extent shading) and WORD-block
    /// boundaries (shorter, fainter ticks within each line). No text, no drag handles; the full
    /// interactive word strip lives in <see cref="ActiveLineDetailPanel"/>; this band only keeps
    /// the whole-map structure readable against the audio.
    ///
    /// The visible window is mirrored from the waveform timeline per-frame (one window, two
    /// viewports), so the band's marks always line up with the waveform above. Poll-synced:
    /// children are rebuilt only when the line set / unit counts change identity and are retimed
    /// in place otherwise, so undo storms (which replace every hit object instance) just work.
    ///
    /// Affordances (matching the old per-line overview bars): click a line's extent to select it
    /// and seek to its start; double-click empty space to add a line at that time.
    /// </summary>
    public partial class LineBoundariesBand : CompositeDrawable
    {
        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private LyricEditState state { get; set; } = null!;

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        [Resolved]
        private EditorScreenWithTimeline screen { get; set; } = null!;

        [Resolved]
        private EditorTimingSettings timingSettings { get; set; } = null!;

        [Resolved]
        private BindableBeatDivisor beatDivisor { get; set; } = null!;

        private double snap(double time) => timingSettings.Snap(time, editorBeatmap.ControlPointInfo, beatDivisor.Value);

        private readonly Container shadeLayer;
        private readonly Container markLayer;
        private readonly TapGhostLayer ghostLayer;
        private readonly Box playhead;

        private double windowStart, windowLength = 1;

        // Rebuild signature: line identities + unit counts (positions are re-polled per frame).
        private readonly List<(TypeBeatHitObject hitObject, int unitCount)> displayed = new List<(TypeBeatHitObject, int)>();

        // The idle editor re-polls every child each frame, so nothing on that path may allocate: the
        // sort is cached (and the signature walk skipped while its Version is unchanged), and each
        // layer's children are held in typed lists filled by rebuild() rather than filtered with
        // OfType (an iterator per layer per frame).
        private int seenLinesVersion = -1;
        private readonly List<LineShade> shades = new List<LineShade>();
        private readonly List<LineMark> marks = new List<LineMark>();
        private readonly List<WordTick> ticks = new List<WordTick>();

        private readonly Func<double, float> positionOf;

        public LineBoundariesBand()
        {
            positionOf = PositionOf;
            RelativeSizeAxes = Axes.Both;
            Masking = true;

            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = TypeBeatStyle.Background,
                    Alpha = 0.6f,
                },
                shadeLayer = new Container { RelativeSizeAxes = Axes.Both },
                new TimingGrid(() => (windowStart, windowStart + windowLength)),
                markLayer = new Container { RelativeSizeAxes = Axes.Both },
                ghostLayer = new TapGhostLayer(),
                playhead = new Box
                {
                    RelativeSizeAxes = Axes.Y,
                    Width = 2,
                    Colour = TypeBeatStyle.TypedChar,
                    Alpha = 0,
                },
            };
        }

        protected override void Update()
        {
            base.Update();

            var timeline = screen.TimelineArea?.Timeline;

            if (timeline == null || !timeline.IsLoaded)
                return;

            // Mirror the waveform timeline's visible window every frame: scroll, zoom and seek
            // all stay in lockstep with the surface directly above.
            double windowCentre = timeline.TimeAtPosition(timeline.Current);
            double visibleRange = timeline.VisibleRange;

            // Early frames (track/content not sized yet) yield NaN/Infinity; skip until sane.
            if (!double.IsFinite(windowCentre) || !double.IsFinite(visibleRange))
                return;

            windowLength = Math.Max(1, visibleRange);
            windowStart = windowCentre - windowLength / 2;

            var snapshot = EditorLineSnapshot.For(editorBeatmap);
            var ordered = snapshot.Lines;

            if (snapshot.Revision != seenLinesVersion)
            {
                seenLinesVersion = snapshot.Revision;

                if (signatureChanged(ordered))
                    rebuild(ordered);
            }

            for (int i = 0; i < shades.Count; i++)
                shades[i].UpdateLayout(this);

            for (int i = 0; i < marks.Count; i++)
                marks[i].UpdateLayout(this);

            for (int i = 0; i < ticks.Count; i++)
                ticks[i].UpdateLayout(this);

            // Ghost markers of a live tap-timing pass (nothing committed yet).
            ghostLayer.UpdateGhosts(state.TapSession?.Taps, positionOf);
            ghostLayer.UpdateHold(state.TapHoldStart, editorClock.CurrentTime, positionOf);

            double now = editorClock.CurrentTime;
            bool playheadVisible = now >= windowStart && now <= windowStart + windowLength;
            playhead.Alpha = playheadVisible ? 0.7f : 0;
            if (playheadVisible)
                playhead.X = PositionOf(now);
        }

        private bool signatureChanged(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            if (ordered.Count != displayed.Count)
                return true;

            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i] != displayed[i].hitObject || ordered[i].Line.Units.Count != displayed[i].unitCount)
                    return true;
            }

            return false;
        }

        private void rebuild(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            displayed.Clear();
            shadeLayer.Clear();
            markLayer.Clear();
            shades.Clear();
            marks.Clear();
            ticks.Clear();

            for (int i = 0; i < ordered.Count; i++)
            {
                var hitObject = ordered[i];
                displayed.Add((hitObject, hitObject.Line.Units.Count));

                var shade = new LineShade(hitObject, i);
                shades.Add(shade);
                shadeLayer.Add(shade);

                // Fainter/shorter word ticks first, then the line mark on top so a word start that
                // coincides with the line start simply disappears under the prominent mark.
                for (int j = 0; j < hitObject.Line.Units.Count; j++)
                {
                    var tick = new WordTick(hitObject, j);
                    ticks.Add(tick);
                    markLayer.Add(tick);
                }

                var mark = new LineMark(hitObject);
                marks.Add(mark);
                markLayer.Add(mark);
            }
        }

        /// <summary>How many shades, line marks and word ticks the band currently draws (a test hook).</summary>
        public int DrawnElementCount => shades.Count + marks.Count + ticks.Count;

        /// <summary>Window-relative time → local X pixels.</summary>
        public float PositionOf(double time) => (float)((time - windowStart) / windowLength * DrawWidth);

        /// <summary>Local X pixels → time.</summary>
        public double TimeAt(float x) => windowStart + x / DrawWidth * windowLength;

        protected override bool OnClick(ClickEvent e)
        {
            // Click a line's extent: select it and bring the playhead to its start (same as the
            // old per-line overview bars in the waveform). Empty space just seeks to that time,
            // consistent with the word strip, and it also keeps the band the click-owner so a
            // double-click on empty space reaches OnDoubleClick below.
            double time = TimeAt(ToLocalSpace(e.ScreenSpaceMousePosition).X);
            var hit = EditorLineSnapshot.For(editorBeatmap).Lines
                                  .FirstOrDefault(o => o.Line.StartTime <= time && time <= o.Line.EndTime);

            if (hit != null)
            {
                state.SelectedLine.Value = hit;
                editorClock.SeekSmoothlyTo(hit.Line.StartTime);
            }
            else
                editorClock.SeekSmoothlyTo(snap(Math.Max(0, time)));

            return true;
        }

        protected override bool OnDoubleClick(DoubleClickEvent e)
        {
            // Empty-gap double click = author a new line at that time (AddLine itself rejects
            // times colliding with an existing line start). Someone else's map under review takes no new
            // lines; the double click is still claimed, so nothing beneath acts on it either.
            if (state.ReadOnly.Value)
                return true;

            double time = TimeAt(ToLocalSpace(e.ScreenSpaceMousePosition).X);
            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, snap(time));

            if (added != null)
            {
                state.SelectedLine.Value = added;
                editorClock.SeekSmoothlyTo(added.Line.StartTime);
            }

            return true;
        }

        /// <summary>Subtle full-height shading spanning one line's extent (alternating tint, active line lifted).</summary>
        private partial class LineShade : CompositeDrawable
        {
            private readonly TypeBeatHitObject hitObject;
            private readonly int lineIndex;
            private readonly Box body;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public LineShade(TypeBeatHitObject hitObject, int lineIndex)
            {
                this.hitObject = hitObject;
                this.lineIndex = lineIndex;

                RelativeSizeAxes = Axes.Y;
                InternalChild = body = new Box { RelativeSizeAxes = Axes.Both };
            }

            public void UpdateLayout(LineBoundariesBand parent)
            {
                // During a tap-timing pass the band keeps its time axis (it is the mapper's place in
                // the song) but every line outside the pass is hidden outright rather than dimmed.
                if (state.HiddenByTapScope(hitObject) || hitObject.Line.EndTime < parent.windowStart
                    || hitObject.Line.StartTime > parent.windowStart + parent.windowLength)
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;
                X = parent.PositionOf(hitObject.Line.StartTime);
                Width = Math.Max(0, parent.PositionOf(hitObject.Line.EndTime) - X);

                bool active = state.ActiveLine.Value == hitObject;

                // A multi-line SECTION reads on the band too, so the mapper can see the run they
                // ctrl/shift-picked in the line list against the audio before acting on it.
                bool sectioned = state.MultiSelectedLines.Contains(hitObject);

                body.Colour = TypeBeatStyle.PanelBackground.Lighten(active ? 0.6f : sectioned ? 0.35f : lineIndex % 2 == 0 ? 0.15f : 0f);
                body.Alpha = active || sectioned ? 0.9f : 0.7f;
            }
        }

        /// <summary>Prominent full-height thin mark at a line's start boundary.</summary>
        private partial class LineMark : CompositeDrawable
        {
            private readonly TypeBeatHitObject hitObject;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public LineMark(TypeBeatHitObject hitObject)
            {
                this.hitObject = hitObject;

                Origin = Anchor.TopCentre;
                RelativeSizeAxes = Axes.Y;
                Width = 2;

                InternalChild = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = TypeBeatStyle.SungAccent,
                    Alpha = 0.9f,
                };
            }

            public void UpdateLayout(LineBoundariesBand parent)
            {
                double time = hitObject.Line.StartTime;
                Alpha = state.HiddenByTapScope(hitObject) || time < parent.windowStart || time > parent.windowStart + parent.windowLength ? 0 : 1;

                if (Alpha > 0)
                    X = parent.PositionOf(hitObject.Line.StartTime);
            }
        }

        /// <summary>Fainter, shorter tick at a word-unit start within a line.</summary>
        private partial class WordTick : CompositeDrawable
        {
            private readonly TypeBeatHitObject hitObject;
            private readonly int index;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public WordTick(TypeBeatHitObject hitObject, int index)
            {
                this.hitObject = hitObject;
                this.index = index;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Y;
                Height = 0.5f;
                Width = 1;

                InternalChild = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = TypeBeatStyle.TypedChar,
                    Alpha = 0.45f,
                };
            }

            public void UpdateLayout(LineBoundariesBand parent)
            {
                // A retime may have dropped units since the last rebuild; hide until rebuilt. A word
                // outside a live pass's scope hides for the duration of the pass.
                if (index >= hitObject.Line.Units.Count || state.HiddenByTapScope(hitObject, index))
                {
                    Alpha = 0;
                    return;
                }

                double time = hitObject.Line.Units[index].StartTime;
                Alpha = time >= parent.windowStart && time <= parent.windowStart + parent.windowLength ? 1 : 0;

                if (Alpha > 0)
                    X = parent.PositionOf(time);
            }
        }
    }
}
