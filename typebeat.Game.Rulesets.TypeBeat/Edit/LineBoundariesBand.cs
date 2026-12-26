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
using osuTK.Graphics;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Timing;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Minimal boundaries view: a thin band directly beneath the waveform timeline showing lyric
    /// LINE boundaries (full-height marks + subtle alternating extent shading) and WORD-block
    /// boundaries (shorter, fainter ticks within each line), with where a word ends before a gap in
    /// red, its subdivisions and the edges of its rests in blue, and its holds as purple bars. No text,
    /// no drag handles; the full
    /// interactive word strip lives in <see cref="ActiveLineDetailPanel"/>; this band only keeps
    /// the whole-map structure readable against the audio.
    ///
    /// The visible window is mirrored from the waveform timeline per-frame (one window, two
    /// viewports), so the band's marks always line up with the waveform above. Poll-synced:
    /// children are rebuilt only when the line set or what a line's words hold changes and are retimed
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
        private readonly Box phantomPlayhead;

        private double windowStart, windowLength = 1;

        // Rebuild signature: line identities + what their words hold (positions are re-polled per frame). A
        // LyricLine is immutable, so while the reference is unchanged there is nothing to compare.
        private readonly List<(TypeBeatHitObject hitObject, LyricLine line, int[] contents)> displayed = new List<(TypeBeatHitObject, LyricLine, int[])>();

        // The idle editor re-polls every child each frame, so nothing on that path may allocate: the
        // sort is cached (and the signature walk skipped while its Version is unchanged), and each
        // layer's children are held in typed lists filled by rebuild() rather than filtered with
        // OfType (an iterator per layer per frame).
        private int seenLinesVersion = -1;
        private readonly List<LineShade> shades = new List<LineShade>();
        private readonly List<LineMark> marks = new List<LineMark>();
        private readonly List<WordTick> ticks = new List<WordTick>();
        private readonly List<WordDetailTick> detailTicks = new List<WordDetailTick>();
        private readonly List<HoldBar> holdBars = new List<HoldBar>();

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
                phantomPlayhead = LyricTimeline.CreatePlayhead(),
                playhead = LyricTimeline.CreatePlayhead(),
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

            for (int i = 0; i < detailTicks.Count; i++)
                detailTicks[i].UpdateLayout(this);

            for (int i = 0; i < holdBars.Count; i++)
                holdBars[i].UpdateLayout(this);

            // Ghost markers of a live tap-timing pass (nothing committed yet).
            ghostLayer.UpdateGhosts(state.TapSession?.Taps, positionOf);
            ghostLayer.UpdateHold(state.TapHoldStart, editorClock.CurrentTime, positionOf);

            LyricTimeline.PlacePlayhead(playhead, editorClock.PlayheadTime, LyricTimeline.PLAYHEAD_ALPHA, windowStart, windowLength, positionOf);
            LyricTimeline.PlacePlayhead(phantomPlayhead, editorClock.CurrentTime, editorClock.IsListening ? LyricTimeline.PHANTOM_PLAYHEAD_ALPHA : 0, windowStart, windowLength, positionOf);
        }

        private bool signatureChanged(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            if (ordered.Count != displayed.Count)
                return true;

            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i] != displayed[i].hitObject)
                    return true;

                var line = ordered[i].Line;

                if (ReferenceEquals(line, displayed[i].line))
                    continue;

                if (!contentsOf(line).AsSpan().SequenceEqual(displayed[i].contents))
                    return true;

                displayed[i] = (ordered[i], line, displayed[i].contents);
            }

            return false;
        }

        /// <summary>How many subdivisions and rests each word has, and which characters are held.</summary>
        private static int[] contentsOf(LyricLine line)
        {
            var contents = new List<int>();

            foreach (var unit in line.Units)
            {
                int[] heldChars = LyricTimeline.HeldCharsOf(unit);

                contents.Add(unit.SyllableBoundaries.Count);
                contents.Add(unit.Pauses.Count);
                contents.Add(heldChars.Length);
                contents.AddRange(heldChars);
            }

            return contents.ToArray();
        }

        private void rebuild(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            displayed.Clear();
            shadeLayer.Clear();
            markLayer.Clear();
            shades.Clear();
            marks.Clear();
            ticks.Clear();
            detailTicks.Clear();
            holdBars.Clear();

            for (int i = 0; i < ordered.Count; i++)
            {
                var hitObject = ordered[i];
                displayed.Add((hitObject, hitObject.Line, contentsOf(hitObject.Line)));

                var shade = new LineShade(hitObject, i);
                shades.Add(shade);
                shadeLayer.Add(shade);

                for (int j = 0; j < hitObject.Line.Units.Count; j++)
                {
                    foreach (var hold in HeldWord.UsableHolds(hitObject.Line.Units[j]))
                    {
                        var bar = new HoldBar(hitObject, j, hold.Char);
                        holdBars.Add(bar);
                        markLayer.Add(bar);
                    }
                }

                // Fainter/shorter word ticks first, then the line mark on top so a word start that
                // coincides with the line start simply disappears under the prominent mark.
                for (int j = 0; j < hitObject.Line.Units.Count; j++)
                {
                    var unit = hitObject.Line.Units[j];

                    addDetail(hitObject, j, WordDetail.End, 0);

                    for (int k = 0; k < unit.SyllableBoundaries.Count; k++)
                        addDetail(hitObject, j, WordDetail.Subdivision, k);

                    for (int k = 0; k < unit.Pauses.Count; k++)
                    {
                        addDetail(hitObject, j, WordDetail.PauseStart, k);
                        addDetail(hitObject, j, WordDetail.PauseEnd, k);
                    }

                    var tick = new WordTick(hitObject, j);
                    ticks.Add(tick);
                    markLayer.Add(tick);
                }

                var mark = new LineMark(hitObject);
                marks.Add(mark);
                markLayer.Add(mark);
            }
        }

        private void addDetail(TypeBeatHitObject hitObject, int unitIndex, WordDetail detail, int index)
        {
            var tick = new WordDetailTick(hitObject, unitIndex, detail, index);
            detailTicks.Add(tick);
            markLayer.Add(tick);
        }

        /// <summary>How many shades, line marks and word ticks the band currently draws (a test hook).</summary>
        public int DrawnElementCount => shades.Count + marks.Count + ticks.Count;

        /// <summary>The times the band currently shows a kind of word detail at, in order (a test hook).</summary>
        internal double[] DrawnTimes(WordDetail detail)
            => detailTicks.Where(t => t.Detail == detail && t.Alpha > 0).Select(t => TimeAt(t.X)).Order().ToArray();

        /// <summary>The spans of the holds the band currently shows, in order (a test hook).</summary>
        internal (double Start, double End)[] DrawnHolds
            => holdBars.Where(b => b.Alpha > 0).Select(b => (TimeAt(b.X), TimeAt(b.X + b.Width))).Order().ToArray();

        /// <summary>Window-relative time → local X pixels.</summary>
        public float PositionOf(double time) => (float)((time - windowStart) / windowLength * DrawWidth);

        /// <summary>Local X pixels → time.</summary>
        public double TimeAt(float x) => windowStart + x / DrawWidth * windowLength;

        // The time the last click was at, and whether that was on a line. It scrolls the band (which follows the playhead),
        // so by the second click of a double click the same place is another time.
        private double clickedTime;
        private bool clickedLine;

        protected override bool OnClick(ClickEvent e)
        {
            // Click a line's extent: select it and bring the playhead to its start (same as the
            // old per-line overview bars in the waveform). Empty space just seeks to that time,
            // consistent with the word strip, and it also keeps the band the click-owner so a
            // double-click on empty space reaches OnDoubleClick below.
            double time = clickedTime = TimeAt(ToLocalSpace(e.ScreenSpaceMousePosition).X);
            var hit = EditorLineSnapshot.For(editorBeatmap).Lines
                                  .FirstOrDefault(o => o.Line.StartTime <= time && time <= o.Line.EndTime);

            clickedLine = hit != null;

            if (hit != null)
            {
                state.DropSection();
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
            // lines; the double click is still claimed, so nothing beneath acts on it either. On a line it does
            // what one click does.
            if (state.ReadOnly.Value || clickedLine || state.RefuseDuringTapPass())
                return true;

            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, snap(clickedTime));

            if (added != null)
            {
                state.SelectLine(added);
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

        /// <summary>What a <see cref="WordDetailTick"/> marks.</summary>
        internal enum WordDetail
        {
            End,
            Subdivision,
            PauseStart,
            PauseEnd,
        }

        // As light as the palette's accent (TypeBeatStyle.SungAccent), which the line marks have, and a little more
        // saturated, as these are only a pixel wide.
        private static readonly Color4 word_end_colour = Color4Extensions.FromHex(@"ff8f98");
        private static readonly Color4 subdivision_colour = Color4Extensions.FromHex(@"8ab0ff");

        /// <summary>Tick where a word ends, or at something inside it.</summary>
        private partial class WordDetailTick : CompositeDrawable
        {
            public readonly WordDetail Detail;

            private readonly TypeBeatHitObject hitObject;
            private readonly int unitIndex;
            private readonly int index;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public WordDetailTick(TypeBeatHitObject hitObject, int unitIndex, WordDetail detail, int index)
            {
                this.hitObject = hitObject;
                this.unitIndex = unitIndex;
                this.index = index;
                Detail = detail;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Y;
                // As tall as the tick of a word's start, and shorter inside the word.
                Height = detail == WordDetail.End ? 0.5f : 0.35f;
                Width = 1;

                InternalChild = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = detail == WordDetail.End ? word_end_colour : subdivision_colour,
                    Alpha = 0.9f,
                };
            }

            public void UpdateLayout(LineBoundariesBand parent)
            {
                if (timeNow() is not double time || state.HiddenByTapScope(hitObject, unitIndex)
                                                 || time < parent.windowStart || time > parent.windowStart + parent.windowLength)
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;
                X = parent.PositionOf(time);
            }

            /// <summary>The time marked, or null where there is nothing to mark (any more, until the next rebuild).</summary>
            private double? timeNow()
            {
                var units = hitObject.Line.Units;

                if (unitIndex >= units.Count)
                    return null;

                var unit = units[unitIndex];

                switch (Detail)
                {
                    // Where the next word starts right away, its own tick shows that.
                    case WordDetail.End:
                        return unitIndex + 1 < units.Count && units[unitIndex + 1].StartTime - unit.EndTime < 1 ? null : unit.EndTime;

                    case WordDetail.Subdivision:
                        return index < unit.SyllableBoundaries.Count ? unit.SyllableBoundaries[index] : null;

                    case WordDetail.PauseStart:
                        return index < unit.Pauses.Count ? unit.Pauses[index].StartTime : null;

                    default:
                        return index < unit.Pauses.Count ? unit.Pauses[index].EndTime : null;
                }
            }
        }

        /// <summary>Bar over the time a character is held, in the colour holds have on the word strip.</summary>
        private partial class HoldBar : CompositeDrawable
        {
            private readonly TypeBeatHitObject hitObject;
            private readonly int unitIndex;
            private readonly int holdChar;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public HoldBar(TypeBeatHitObject hitObject, int unitIndex, int holdChar)
            {
                this.hitObject = hitObject;
                this.unitIndex = unitIndex;
                this.holdChar = holdChar;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.CentreLeft;
                RelativeSizeAxes = Axes.Y;
                Height = 0.35f;

                InternalChild = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = TypeBeatStyle.HoldChar,
                    Alpha = 0.55f,
                };
            }

            public void UpdateLayout(LineBoundariesBand parent)
            {
                int holdIndex = LyricTimeline.HoldIndexOf(hitObject, unitIndex, holdChar);

                if (holdIndex < 0 || state.HiddenByTapScope(hitObject, unitIndex))
                {
                    Alpha = 0;
                    return;
                }

                var hold = hitObject.Line.Units[unitIndex].Objects.Holds[holdIndex];

                if (hold.EndTime < parent.windowStart || hold.StartTime > parent.windowStart + parent.windowLength)
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;
                X = parent.PositionOf(hold.StartTime);
                Width = Math.Max(2, parent.PositionOf(hold.EndTime) - X);
            }
        }
    }
}
