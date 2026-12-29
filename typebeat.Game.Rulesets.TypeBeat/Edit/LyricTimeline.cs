// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.IO.Stores;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Screens.Edit.Timing;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// The fine-timing surface as a continuous timeline: every line's word blocks laid out along
    /// song time, hosted as a full-width strip directly beneath the waveform timeline so the two
    /// read as one surface. The strip owns its view window (its zoom is the mapper's own, kept
    /// for every map in <see cref="OsuSetting.EditorLyricStripRange"/>): the wheel zooms it anchored at the time under the cursor, dragging
    /// empty space pans it, as do <see cref="GlobalAction.EditorScrollLeft"/> and
    /// <see cref="GlobalAction.EditorScrollRight"/> (Shift with the wheel by default) and a
    /// horizontal wheel, and it re-centres on the playhead whenever playback starts.
    /// Adjacent lines share ONE boundary: the handle at a line's start
    /// is also the previous line's end (<see cref="TypeBeatEditorOperations.SetLineStart"/>
    /// moves both sides together).
    ///
    /// Word edges resize window-style (horizontal-resize cursor over the grab zone), the
    /// neighbouring word acting as a wall; the block body moves the word. Holding SHIFT while
    /// dragging an edge two TOUCHING words share drags that boundary instead, moving the left
    /// word's end and the right word's start together
    /// (<see cref="TypeBeatEditorOperations.SetSharedUnitBoundary"/>), the word-level echo of the
    /// line boundary above. CTRL+SHIFT (or Cmd) there instead takes every word touching on from the
    /// edge along with it (<see cref="TypeBeatEditorOperations.RippleUnitBoundary"/>). Per-line sung-end flags and alternating line bands complete the
    /// picture. Poll-synced: children are rebuilt only when the line set / text layout changes
    /// and are repositioned in place otherwise, so a block survives its own drag while the
    /// model updates per frame beneath it.
    ///
    /// A word carrying AUTHORED PAUSES (the Map Editor's Insert Pause) wears a greyed band across each
    /// stretch of the block a rest covers, with a draggable handle on both of its edges (see
    /// <see cref="PauseRegion"/>): a rest is a piece of the word's own timing, so it is adjusted here
    /// rather than in the text, and a word may take several - one per breath.
    /// SHIFT+Dragging a DOTTED line promotes that subdivision into one, the span it was dragged across
    /// becoming the rest (see <see cref="TypeBeatEditorOperations.ExtendSubdivisionIntoPause"/>).
    ///
    /// <para>The word blocks are the MAIN track, <see cref="MAIN_TRACK_HEIGHT"/> of the strip and
    /// centred on it; the top is the BACKING VOCAL lane (backlog 445, see LyricTimeline.BackingVocals.cs),
    /// and the line boundaries run through both.</para>
    /// </summary>
    public partial class LyricTimeline : CompositeDrawable, IProvideCursor, IScrollBindingHandler<GlobalAction>
    {
        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private LyricEditState state { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private TypeBeatRulesetConfigManager? lyricFontConfig { get; set; }

        [Resolved(CanBeNull = true)]
        private LyricFontManager? lyricFontManager { get; set; }

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        [Resolved]
        private EditorScreenWithTimeline screen { get; set; } = null!;

        [Resolved]
        private EditorTimingSettings timingSettings { get; set; } = null!;

        [Resolved]
        private BindableBeatDivisor beatDivisor { get; set; } = null!;

        private readonly Container bandLayer;
        private readonly Container blockLayer;
        private readonly Container handleLayer;
        private readonly Container boundaryLayer;
        private readonly Container suggestedWordLayer;
        private readonly Container suggestedBackingLayer;
        private readonly TapGhostLayer ghostLayer;
        private readonly Box playhead;
        private readonly Box phantomPlayhead;
        private readonly ReviewLayer reviewLayer;
        private readonly ResizeCursorContainer resizeCursor;

        private double windowStart, windowLength = 1;

        /// <summary>How much of the song the strip shows across its width, in milliseconds.</summary>
        internal double VisibleRange => windowLength;
        private readonly EditorLyricFontResolutionCache lyricFontResolution = new EditorLyricFontResolutionCache();
        private string? lyricFontFamily;
        private readonly FreestylePool freestylePool = new FreestylePool();

        [Resolved(CanBeNull = true)]
        private FontStore? fontStore { get; set; }

        // Video-editor semantics: this strip owns its horizontal view offset. Panning moves the
        // view WITHOUT seeking, and the playhead is a moving marker. `following` re-centres the
        // view on the playhead; armed at load and re-armed whenever playback starts (so pressing
        // play snaps the view back and then tracks it); any manual pan or seek disengages it.
        private double viewStart;
        private bool following = true;
        private bool wasRunning;
        private Bindable<double> savedWindowLength = null!;

        // A pending one-shot view pan (LyricEditState.RequestViewSnap): applied in Update, once the
        // window length is known, so a request arriving before the strip has sized itself still
        // centres correctly. It does NOT re-arm follow; playback remains the only thing that does.
        private double? pendingViewSnap;

        private const double zoom_step = 1.2;        // window scale per wheel notch
        private const double pan_step = 0.1;         // fraction of the window panned per wheel notch
        private const double min_window_ms = 400;    // deepest zoom-in
        private const double max_window_ms = 120000; // furthest zoom-out

        // Rebuild signature: line identities + text + unit / boundary / pause / backing word counts
        // (positions are re-polled, but a HANDLE appearing or vanishing needs a rebuild). The LyricLine
        // the signature was last checked against rides along: a line is immutable, so while the
        // reference is unchanged the counts cannot have moved and the frame skips recounting them.
        private readonly List<(TypeBeatHitObject hitObject, LyricLine line, string rawText, int unitCount, int[] syllableCount, int[] pauseCount, int backingCount, int[][] heldChars)> displayed
            = new List<(TypeBeatHitObject, LyricLine, string, int, int[], int[], int, int[][])>();

        // The idle editor re-polls every child each frame, so nothing on that path may allocate: the
        // sort is cached, and each layer's children are held in typed lists filled by rebuild()
        // rather than filtered with OfType (an iterator per layer per frame).
        private readonly List<LineBand> bands = new List<LineBand>();
        private readonly List<WordBlock> blocks = new List<WordBlock>();
        private readonly List<WordJoinTarget> joins = new List<WordJoinTarget>();
        private readonly List<BoundaryHandle> boundaryHandles = new List<BoundaryHandle>();
        private readonly List<SyllableHandle> syllableHandles = new List<SyllableHandle>();
        private readonly List<PauseRegion> pauseRegions = new List<PauseRegion>();
        private readonly List<HoldRegion> holdRegions = new List<HoldRegion>();
        private readonly Func<double, float> positionOf;

        private bool edgeHovered;
        private bool edgeDragging;

        public LyricTimeline()
        {
            RelativeSizeAxes = Axes.Both;
            positionOf = PositionOf;

            InternalChildren = new Drawable[]
            {
                new Container
                {
                    // Masked so blocks/handles outside the visible window are clipped.
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = TypeBeatStyle.Background,
                            Alpha = 0.6f,
                        },
                        bandLayer = new Container { RelativeSizeAxes = Axes.Both },
                        // Over the bands, under everything drawn in them: the selected track is lit,
                        // the other shaded (backlog 446), so an EMPTY track still shows it is the one.
                        backingTrackShade = trackShade(backing: true),
                        mainTrackShade = trackShade(backing: false),
                        // The word blocks and their handles live in the MAIN track (the bottom of the
                        // strip, backlog 445), so they shrink with it and leave the top to the backing
                        // vocal lane; the bands, the grid, the line boundaries and the playhead span both.
                        mainBlockTrack = mainTrack(blockLayer = new Container { RelativeSizeAxes = Axes.Both }, suggestedWordLayer = new Container { RelativeSizeAxes = Axes.Both }),
                        backingBlockLane = backingLane(
                            backingLaneSeparator(),
                            backingConnectorLayer = new Container { RelativeSizeAxes = Axes.Both },
                            backingBlockLayer = new Container { RelativeSizeAxes = Axes.Both },
                            suggestedBackingLayer = new Container { RelativeSizeAxes = Axes.Both },
                            backingScrollbar = new BackingTrackScrollbar()),
                        // Two compared difficulties, in place of the layers around them (LyricTimeline.Compare.cs).
                        openRow = new CompareRow(this, other: false),
                        otherRow = new CompareRow(this, other: true),
                        new TimingGrid(() => (windowStart, windowStart + windowLength)),
                        mainHandleTrack = mainTrack(handleLayer = new Container { RelativeSizeAxes = Axes.Both }),
                        boundaryLayer = new Container { RelativeSizeAxes = Axes.Both },
                        // Above the line boundaries: an anchor placed at the very start or end of its
                        // line sits ON a boundary, and must still be the thing a press there grabs (the
                        // boundary stays grabbable along the rest of its height).
                        backingAnchorLane = backingLane(backingAnchorLayer = new Container { RelativeSizeAxes = Axes.Both }),
                        ghostLayer = new TapGhostLayer(),
                        phantomPlayhead = CreatePlayhead(),
                        playhead = CreatePlayhead(),
                        // On top of everything, and outside every layer rebuild() clears: a review's pins and
                        // ghost lines, and while a review is being placed, every press on the strip
                        // (LyricTimeline.Review.cs).
                        reviewLayer = new ReviewLayer(this),
                        compareLayer = new CompareLayer(this),
                    },
                },
                // Never drawn: measures how wide each line renders in gameplay (LyricTimeline.BackingBounds.cs).
                lineWidthProbe = new LineWidthProbe(),
                // Unmasked so the resize cursor is never clipped at the strip edges.
                resizeCursor = new ResizeCursorContainer { State = { Value = Visibility.Hidden } },
            };

            editingLayers = new Drawable[]
            {
                bandLayer, backingTrackShade, mainTrackShade, mainBlockTrack, backingBlockLane, mainHandleTrack, boundaryLayer, backingAnchorLane, ghostLayer, reviewLayer
            };
        }

        // --- IProvideCursor: swap in a horizontal-resize cursor while hovering a word edge. ---
        CursorContainer IProvideCursor.Cursor => resizeCursor;
        public bool ProvidingUserCursor => edgeHovered || edgeDragging;

        /// <summary>Reported by word blocks: whether the mouse is currently over a resize edge.</summary>
        public void SetEdgeHovered(bool value) => edgeHovered = value;

        /// <summary>
        /// Reported by the handles that sit over a word block: one of them is being dragged. Holds the
        /// cursor for the whole gesture, since a snapped or clamped handle falls behind the pointer.
        /// </summary>
        public void SetEdgeDragging(bool value) => edgeDragging = value;

        /// <summary>
        /// Whether a press at <paramref name="screenSpacePos"/> would land on something drawn UNDER the line
        /// boundaries that shows the resize cursor there: a word or backing block's edge zone, a hold's
        /// edge or tick, a rest's edge. The boundaries give way to all of them (backlog
        /// 473): those handles report the resize cursor through OnMouseMove, which reaches them past the
        /// boundary (it handles no moves), so without this the cursor promised one grab and the press
        /// made another. Each check is the handle's own hit test, so the two cannot drift apart.
        /// Iterates the typed lists with their struct enumerators: this runs on every mouse move over a
        /// boundary, and must not allocate.
        /// </summary>
        private bool resizeHandleAt(Vector2 screenSpacePos)
        {
            if (wordEdgeAt(screenSpacePos))
                return true;

            foreach (var region in holdRegions)
            {
                if (region.ResizesAt(screenSpacePos))
                    return true;
            }

            foreach (var region in pauseRegions)
            {
                if (region.ResizesAt(screenSpacePos))
                    return true;
            }

            return backingResizeHandleAt(screenSpacePos);
        }

        private bool wordEdgeAt(Vector2 screenSpacePos)
        {
            foreach (var block in blocks)
            {
                if (block.ResizesAt(screenSpacePos))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether <paramref name="drawable"/> is in the input queue at <paramref name="screenSpacePos"/>:
        /// its own hit test, and it and every container up to the strip present and, where masking, hit
        /// too (the framework skips a hidden subtree and clips input to a masking container, so a handle
        /// in a faded region or scrolled out of the backing lane must not count).
        /// </summary>
        private bool takesInputAt(Drawable drawable, Vector2 screenSpacePos)
        {
            if (!drawable.ReceivePositionalInputAt(screenSpacePos))
                return false;

            for (Drawable? d = drawable; d != null && d != this; d = d.Parent)
            {
                if (!d.IsPresent)
                    return false;

                if (d != drawable && d is CompositeDrawable { Masking: true } && !d.ReceivePositionalInputAt(screenSpacePos))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// How many authored-pause regions the strip is drawing right now. A test seam rather than a
        /// public surface: the region type is private, so a visual test has no other way to pin that
        /// adding or removing a rest actually REBUILDS the strip rather than only moving the model.
        /// </summary>
        internal int PauseRegionCount => handleLayer.OfType<PauseRegion>().Count();

        /// <summary>The dotted lines drawn at the right ends of the rests, one per rest (test support).</summary>
        internal IReadOnlyList<Drawable> PauseEndLines => handleLayer.OfType<PauseRegion>().Select(region => region.EndLine).ToArray();

        /// <summary>
        /// A subdivision's dotted line, a column of short dashes clipped to its height by the masking
        /// container (there is no dashed-line drawable, so it is tiled from boxes). Enough dashes to
        /// overflow any row height; masking trims the rest.
        /// </summary>
        private static Container dottedLine()
        {
            var dashes = new FillFlowContainer
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 3),
            };

            for (int i = 0; i < 40; i++)
            {
                dashes.Add(new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 4,
                });
            }

            return new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                RelativeSizeAxes = Axes.Y,
                Width = 2,
                Masking = true,
                Colour = TypeBeatStyle.TypedChar,
                Alpha = 0.85f,
                Child = dashes,
            };
        }

        /// <summary>
        /// The width, in pixels, of the live rest PREVIEW a SHIFT+drag is drawing (see
        /// <see cref="SyllableHandle.updatePromotionBand"/>), or 0 when none is showing. A test seam, for
        /// the same reason <see cref="PauseRegionCount"/> is one: the handle that draws it is private, so
        /// a visual test has no other way to pin that sweeping a dotted line really does show the breath
        /// GROWING rather than only applying one on release.
        /// </summary>
        internal float PromotionPreviewWidth
            => handleLayer.OfType<SyllableHandle>().Select(handle => handle.PromotionBandWidth).DefaultIfEmpty(0).Max();

        /// <summary>
        /// The song time at which the grey band of <paramref name="hitObject"/>'s line currently ENDS on
        /// screen, or null when no band is drawn for it. A test seam in the same spirit as
        /// <see cref="PauseRegionCount"/>: the map zone is the run of line bands, so this is what shows
        /// the last line's zone following its last word (backlog 336) rather than only the model.
        /// </summary>
        internal double? DrawnBandEndTime(TypeBeatHitObject hitObject)
            => bandLayer.OfType<LineBand>().FirstOrDefault(band => band.HitObject == hitObject) is LineBand drawn
                ? TimeAt(drawn.X + drawn.Width)
                : null;

        /// <summary>How opaque that preview currently is (see <see cref="PromotionPreviewWidth"/>).</summary>
        internal float PromotionPreviewAlpha
            => handleLayer.OfType<SyllableHandle>().Select(handle => handle.PromotionBandAlpha).DefaultIfEmpty(0).Max();

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            savedWindowLength = config.GetBindable<double>(OsuSetting.EditorLyricStripRange);
            windowLength = savedWindowLength.Value;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            state.ViewSnapRequested += requestViewSnap;
            state.InteractionEnded += releaseTextBox;
        }

        /// <summary>
        /// Brings <paramref name="time"/> into view with a one-shot pan (the caret is not touched).
        /// Follow is disengaged exactly as a manual pan would, so the view then stays where it was
        /// put until playback re-arms it.
        /// </summary>
        private void requestViewSnap(double time) => pendingViewSnap = time;

        protected override void Update()
        {
            base.Update();

            var timeline = screen.TimelineArea?.Timeline;

            if (timeline == null || !timeline.IsLoaded)
                return;

            lyricFontFamily = lyricFontResolution.ResolveForEditor(lyricFontConfig, lyricFontManager);

            // The view is owned locally; the strip neither drives nor reads the shared waveform
            // timeline, so neither panning nor zooming seeks the clock. A rising edge of playback re-arms follow so the view snaps back to the playhead
            // and tracks it each frame; a manual pan/seek has cleared `following`.
            if (editorClock.IsRunning && !wasRunning)
                following = true;
            wasRunning = editorClock.IsRunning;

            // A requested pan wins over the current follow state for this frame and disengages
            // follow, so the view lands on the asked-for time whichever way it was tracking before.
            if (pendingViewSnap is double snapTo)
            {
                // Except from change to change of a comparison while the song plays, which goes there too.
                following = comparing && editorClock.IsRunning;
                viewStart = snapTo - windowLength / 2;
                pendingViewSnap = null;
            }

            if (following)
                viewStart = editorClock.CurrentTime - windowLength / 2;

            windowStart = viewStart;

            PlacePlayhead(playhead, editorClock.PlayheadTime, PLAYHEAD_ALPHA, windowStart, windowLength, positionOf);
            PlacePlayhead(phantomPlayhead, editorClock.CurrentTime, editorClock.IsListening ? PHANTOM_PLAYHEAD_ALPHA : 0, windowStart, windowLength, positionOf);

            if (updateComparison())
                return;

            var ordered = EditorLineSnapshot.For(editorBeatmap).Lines;

            // Rebuilding disposes the active drag owner. If a resize drops an interior cut,
            // keep the live handles until OnDragEnd closes its transaction and interaction pin.
            if (!state.InteractionPinned && signatureChanged(ordered))
                rebuild(ordered);

            updateVisibleLines();

            for (int i = 0; i < bands.Count; i++)
                bands[i].UpdateLayout(this);

            for (int i = 0; i < blocks.Count; i++)
                blocks[i].UpdateLayout(this);

            for (int i = 0; i < joins.Count; i++)
                joins[i].UpdateLayout(this);

            for (int i = 0; i < boundaryHandles.Count; i++)
                boundaryHandles[i].UpdateLayout(this);

            for (int i = 0; i < syllableHandles.Count; i++)
                syllableHandles[i].UpdateLayout(this);

            for (int i = 0; i < pauseRegions.Count; i++)
                pauseRegions[i].UpdateLayout(this);

            updateBackingVocalLayout();
            updateTrackDim();

            for (int i = 0; i < holdRegions.Count; i++)
                holdRegions[i].UpdateLayout(this);

            // A live tap-timing pass has committed nothing yet; its taps show as ghosts on top.
            ghostLayer.UpdateGhosts(state.TapSession?.Taps, positionOf);
            ghostLayer.UpdateHold(state.TapHoldStart, editorClock.CurrentTime, positionOf);

            reviewLayer.UpdateLayout(ordered);
        }

        /// <summary>The playhead, and the one that follows the song while it is only being listened to. A test seam.</summary>
        internal (Drawable Playhead, Drawable Phantom) Playheads => (playhead, phantomPlayhead);

        internal const float PLAYHEAD_ALPHA = 0.7f;

        /// <summary>
        /// The opacity of the playhead that follows the song while it is only being listened to (see <see cref="EditorClock.IsListening"/>).
        /// </summary>
        internal const float PHANTOM_PLAYHEAD_ALPHA = 0.35f;

        internal static Box CreatePlayhead() => new PlayheadBox
        {
            RelativeSizeAxes = Axes.Y,
            Width = 2,
            Alpha = 0,
        };

        /// <summary>In the colour of the marker on the waveform at the top of the editor (<see cref="CentreMarker"/>).</summary>
        private partial class PlayheadBox : Box
        {
            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colours) => Colour = colours.Highlight1;
        }

        /// <summary>
        /// Draws a playhead at <paramref name="time"/> if that is in the window shown.
        /// </summary>
        internal static void PlacePlayhead(Drawable playhead, double time, float alpha, double windowStart, double windowLength, Func<double, float> positionOf)
        {
            bool visible = time >= windowStart && time <= windowStart + windowLength;
            playhead.Alpha = visible ? alpha : 0;
            if (visible)
                playhead.X = positionOf(time);
        }

        private bool signatureChanged(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            if (ordered.Count != displayed.Count)
                return true;

            for (int i = 0; i < ordered.Count; i++)
            {
                var (hitObject, line, rawText, unitCount, syllableCount, pauseCount, backingCount, heldChars) = displayed[i];

                if (ordered[i] != hitObject)
                    return true;

                var current = ordered[i].Line;

                if (ReferenceEquals(current, line))
                    continue;

                if (current.RawText != rawText || current.Units.Count != unitCount || current.BackingVocals.Count != backingCount)
                    return true;

                for (int unit = 0; unit < unitCount; unit++)
                {
                    if (ordered[i].Line.Units[unit].SyllableBoundaries.Count != syllableCount[unit]
                        || ordered[i].Line.Units[unit].Pauses.Count != pauseCount[unit]
                        || !SameHeldChars(ordered[i].Line.Units[unit], heldChars[unit]))
                    {
                        return true;
                    }
                }

                // Retimed in place (a drag): the same handles, so no rebuild; remember the new line.
                displayed[i] = (hitObject, current, rawText, unitCount, syllableCount, pauseCount, backingCount, heldChars);
            }

            return false;
        }

        private void rebuild(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            mountedLines.Clear();
            displayed.Clear();
            bandLayer.Clear();
            blockLayer.Clear();
            handleLayer.Clear();
            boundaryLayer.Clear();
            clearBackingVocals();
            bands.Clear();
            blocks.Clear();
            joins.Clear();
            boundaryHandles.Clear();
            syllableHandles.Clear();
            pauseRegions.Clear();
            holdRegions.Clear();

            for (int i = 0; i < ordered.Count; i++)
            {
                var hitObject = ordered[i];
                displayed.Add((hitObject, hitObject.Line, hitObject.Line.RawText, hitObject.Line.Units.Count,
                    hitObject.Line.Units.Select(unit => unit.SyllableBoundaries.Count).ToArray(),
                    hitObject.Line.Units.Select(unit => unit.Pauses.Count).ToArray(),
                    hitObject.Line.BackingVocals.Count,
                    hitObject.Line.Units.Select(HeldCharsOf).ToArray()));

                mountedLines.Add(null);
            }
        }

        private readonly List<LineVisuals?> mountedLines = new List<LineVisuals?>();

        // Each line contributes to several layers. Remove both the layout list entry and the
        // drawable when it leaves the viewport, so no disposed handle receives later edits.
        private sealed class LineVisuals
        {
            private readonly List<Action> removals = new List<Action>();

            public void Add<T>(Container layer, List<T> targets, T drawable) where T : Drawable
            {
                targets.Add(drawable);
                layer.Add(drawable);
                removals.Add(() =>
                {
                    targets.Remove(drawable);
                    layer.Remove(drawable, disposeImmediately: true);
                });
            }

            public void Remove()
            {
                foreach (var remove in removals)
                    remove();
            }
        }

        private void updateVisibleLines()
        {
            for (int i = 0; i < displayed.Count; i++)
            {
                var hitObject = displayed[i].hitObject;
                var line = hitObject.Line;
                double start = line.StartTime;
                double end = Math.Max(line.EndTime, line.SingEndTime);

                // Backing vocals and authored word timing may cross either line boundary.
                for (int j = 0; j < line.BackingVocals.Count; j++)
                {
                    start = Math.Min(start, line.BackingVocals[j].StartTime);
                    end = Math.Max(end, line.BackingVocals[j].EndTime);
                }

                for (int j = 0; j < line.Units.Count; j++)
                {
                    start = Math.Min(start, line.Units[j].StartTime);
                    end = Math.Max(end, line.Units[j].EndTime);
                }

                // Use a wider margin for eviction than creation to avoid churn during small pans.
                bool needed = displayed.Count <= 48 || hitObject == state.ActiveLine.Value || hitObject == draggedBacking.Line
                              || (end >= windowStart - windowLength * 0.5 && start <= windowStart + windowLength * 1.5);

                if (mountedLines[i] is { } previous)
                {
                    if (!needed && !state.InteractionPinned && (end < windowStart - windowLength * 1.25 || start > windowStart + windowLength * 2.25))
                    {
                        previous.Remove();
                        mountedLines[i] = null;
                    }

                    continue;
                }

                if (!needed)
                    continue;

                var visuals = new LineVisuals();
                mountedLines[i] = visuals;
                visuals.Add(bandLayer, bands, new LineBand(this, hitObject, i));

                for (int j = 0; j < hitObject.Line.Units.Count; j++)
                {
                    visuals.Add(blockLayer, blocks, new WordBlock(this, hitObject, j));

                    if (j + 1 < hitObject.Line.Units.Count)
                        visuals.Add(handleLayer, joins, new WordJoinTarget(hitObject, j));

                    // One draggable dotted line per syllable subdivision inside the word; sits above
                    // the word block so it takes the drag before the block's move/resize.
                    for (int k = 0; k < hitObject.Line.Units[j].SyllableBoundaries.Count; k++)
                        visuals.Add(handleLayer, syllableHandles, new SyllableHandle(this, hitObject, j, k));

                    // One greyed band with two edge handles per authored pause, same layer for the same
                    // reason: a rest is adjusted in place, not as a word move.
                    for (int p = 0; p < hitObject.Line.Units[j].Pauses.Count; p++)
                        visuals.Add(handleLayer, pauseRegions, new PauseRegion(this, hitObject, j, p));

                    foreach (var hold in HeldWord.UsableHolds(hitObject.Line.Units[j]))
                        visuals.Add(handleLayer, holdRegions, new HoldRegion(this, hitObject, j, hold.Char, HoldTicks.UsableTicks(hold).Length));
                }

                // ONE boundary per line start: dragging it moves this line's start and the
                // previous line's end together (SetLineStart maintains both sides).
                // There is deliberately no sung-end marker: since backlog 246 a line's end_ms is
                // derived from its last word's end, so the last word BLOCK is that marker.
                // Full height, through the backing lane too: both tracks share the division.
                visuals.Add(boundaryLayer, boundaryHandles, new BoundaryHandle(this, hitObject));

                addBackingVocals(hitObject, visuals);
            }

        }

        /// <summary>The letters a word block shows, each run with the time it is centred on.</summary>
        private IReadOnlyList<PausedWord.Run> runsOf(TimedUnit unit, LyricLine line, string display, bool originalView)
        {
            string? language = TypeBeatEditorOperations.OriginalSubdivisionLanguage(editorBeatmap, line);
            var displayed = originalView ? OriginalLyricSubdivisions.Project(unit, language) : unit;
            var runs = PausedWord.DisplayRuns(originalView ? displayed.Text : display, displayed, unit.StartTime, unit.EndTime,
                originalView ? Typeability.IsPolyglotTypeCell : null);

            // Holds index the typed text, not the original's.
            if (!originalView)
                runs = HeldRuns(runs, unit);

            // Only now: a plain '&' any earlier would be taken for a freestyle slot.
            return runs.Select(r => r with { Text = Typeability.ToPlain(r.Text) }).ToArray();
        }

        private FontUsage wordFont(bool originalView) => lyricFontFamily != null
            ? TypeBeatStyle.Lyric(16, lyricFontFamily)
            : originalView ? TypeBeatStyle.Lyric(16) : TypeBeatStyle.Mono(16);

        /// <summary>Window-relative time → local X pixels.</summary>
        public float PositionOf(double time) => (float)((time - windowStart) / windowLength * DrawWidth);

        /// <summary>Local X pixels → time.</summary>
        public double TimeAt(float x) => windowStart + x / DrawWidth * windowLength;

        /// <summary>
        /// The word-boundary magnet: with "snap to caret" armed, a dragged word edge within
        /// <see cref="EditorSnapMagnet.RADIUS_PX"/> of the caret lands exactly on the caret,
        /// otherwise it follows the cursor untouched. The radius is converted through the strip's
        /// CURRENT scale, so the pull covers the same few pixels at every zoom.
        /// </summary>
        internal double MagnetToCaret(double time) => CaretMagnet is double caret ? EditorSnapMagnet.Magnet(time, caret, MagnetReachMs) : time;

        /// <summary>The caret while "snap to caret" is armed, else null: what <see cref="MagnetToCaret"/> pulls a drag onto.</summary>
        internal double? CaretMagnet => state.SnapToCaret.Value ? editorClock.CurrentTime : null;

        /// <summary><see cref="EditorSnapMagnet.RADIUS_PX"/> in milliseconds at the strip's CURRENT scale, 0 before it has a width.</summary>
        internal double MagnetReachMs => DrawWidth > 0 ? EditorSnapMagnet.RADIUS_PX / DrawWidth * windowLength : 0;

        internal double SnapToGrid(double time) => timingSettings.Snap(time, editorBeatmap.ControlPointInfo, beatDivisor.Value);

        protected override bool OnScroll(ScrollEvent e)
        {
            if (DrawWidth <= 0)
                return false;

            // A horizontal wheel (a tilt wheel, a touchpad swipe, or a mouse wheel turned with Shift,
            // which the framework hands over as a horizontal scroll) pans the view rather than zooming
            // it. Same sign as the framework's horizontal scroll containers: positive is earlier.
            if (Math.Abs(e.ScrollDelta.X) > Math.Abs(e.ScrollDelta.Y))
            {
                panByNotches(-e.ScrollDelta.X);
                return true;
            }

            // With the backing track selected and more than one of them, the wheel scrolls through
            // its tracks instead (backlog 460).
            if (!comparing && scrollBackingTracks(e))
                return true;

            // Zoom the strip's OWN window around the cursor. This never touches the shared waveform
            // timeline or the clock, so zooming does NOT move the playhead. Wheel up = zoom in.
            float cursorX = ToLocalSpace(e.ScreenSpaceMousePosition).X;
            double cursorTime = TimeAt(cursorX); // uses the pre-zoom window

            windowLength = Math.Clamp(windowLength * Math.Pow(zoom_step, -e.ScrollDelta.Y), min_window_ms, max_window_ms);
            savedWindowLength.Value = windowLength;

            // Keep the time under the cursor fixed. While following, Update re-centres on the
            // playhead each frame instead (zoom pivots on the playhead during playback).
            if (!following)
                viewStart = cursorTime - cursorX / DrawWidth * windowLength;

            return true;
        }

        /// <summary>
        /// The pan bindings (Shift with the wheel by default, rebindable). They reach the strip ahead of
        /// its own <see cref="OnScroll(ScrollEvent)"/>, so a handled one neither zooms the strip nor
        /// falls through to the editor's seek. Only taken while the pointer is over the strip: elsewhere
        /// the same gesture keeps its own meaning (the editor's faster seek, the playback speed).
        /// A MOUSE wheel turned with Shift never matches the default here, because the framework turns
        /// it into a horizontal scroll first; that arrives at <see cref="OnScroll(ScrollEvent)"/> and
        /// pans the same way. The binding catches a touchpad's Shift scroll and any rebinding.
        /// </summary>
        public bool OnScroll(KeyBindingScrollEvent<GlobalAction> e) => panFor(e.Action, e.ScrollAmount, e);

        /// <summary>The same actions bound to a key rather than the wheel: one notch per press.</summary>
        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e) => panFor(e.Action, 1, e);

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        private bool panFor(GlobalAction action, float notches, UIEvent e)
        {
            int direction;

            switch (action)
            {
                case GlobalAction.EditorScrollLeft:
                    direction = -1;
                    break;

                case GlobalAction.EditorScrollRight:
                    direction = 1;
                    break;

                default:
                    return false;
            }

            if (DrawWidth <= 0 || !pointerOverStrip())
                return false;

            panByNotches(direction * notches);
            return true;
        }

        /// <summary>
        /// Whether the pointer is on the strip and nothing drawn over it (a popover, a dialog) has taken
        /// the hover: the strip itself, or one of its own blocks or handles, is in the hover chain.
        /// </summary>
        private bool pointerOverStrip()
        {
            var hovered = GetContainingInputManager()?.HoveredDrawables;

            if (hovered == null)
                return false;

            foreach (var drawable in hovered)
            {
                for (Drawable? d = drawable; d != null; d = d.Parent)
                {
                    if (d == this)
                        return true;
                }
            }

            return false;
        }

        /// <summary>Pans the view by whole or fractional wheel notches (positive is later), without
        /// seeking, and stops following the playhead as a drag-pan does.</summary>
        private void panByNotches(double notches)
        {
            following = false;
            viewStart += notches * pan_step * windowLength;
        }

        private double dragStartViewStart;

        protected override bool OnDragStart(DragStartEvent e)
        {
            // Grab-and-pan the VIEW only: no seek, no clock stop. The playhead keeps its time and
            // simply slides within the view. Word/line blocks and handles consume their own drags
            // before this fires, so this is only a drag over empty strip space.
            beginPan();
            return true;
        }

        protected override void OnDrag(DragEvent e) => panWith(e);

        protected override void OnDragEnd(DragEndEvent e) => releaseTextBox();

        /// <summary>
        /// Takes the keys away from a text box once a drag on the strip is over, as a click there does: the framework moves the focus
        /// with clicks only. What was typed becomes an edit after the drag's.
        /// </summary>
        private void releaseTextBox()
        {
            if (GetContainingInputManager()?.FocusedDrawable is TextBox)
                GetContainingFocusManager()?.ChangeFocus(null);
        }

        private void beginPan()
        {
            dragStartViewStart = viewStart;
            following = false;
        }

        private void panWith(DragEvent e)
        {
            if (DrawWidth <= 0)
                return;

            float deltaX = ToLocalSpace(e.ScreenSpaceMousePosition).X - ToLocalSpace(e.ScreenSpaceMouseDownPosition).X;
            viewStart = dragStartViewStart - deltaX / DrawWidth * windowLength;
        }

        /// <summary>Move the playhead to a screen-space X on the strip (video-editor seek), leaving
        /// the view put. Shared by empty-space clicks (root) and line-band grey-area clicks.</summary>
        internal void SeekToScreenSpace(Vector2 screenSpacePosition)
            => SeekTo(SnapToGrid(TimeAt(ToLocalSpace(screenSpacePosition).X)));

        /// <summary>Move the playhead to a time, leaving the view put (see <see cref="SeekToScreenSpace"/>).</summary>
        internal void SeekTo(double time)
        {
            following = false;
            editorClock.SeekSmoothlyTo(time);
        }

        protected override bool OnClick(ClickEvent e)
        {
            // A plain click that reaches the root landed on empty strip space (word blocks/handles
            // consume their own clicks; a click-drag fires OnDrag, never OnClick).
            SeekToScreenSpace(e.ScreenSpaceMousePosition);
            selectTrackAt(e.ScreenSpaceMousePosition);
            return true;
        }

        protected override bool OnDoubleClick(DoubleClickEvent e)
        {
            // Double click on empty space (outside every line band, before the first line or
            // after the last) authors a new line there; bands/blocks consume their own clicks.
            if (state.RefuseDuringTapPass())
                return true;

            double time = SnapToGrid(TimeAt(ToLocalSpace(e.ScreenSpaceMousePosition).X));
            var added = TypeBeatEditorOperations.AddLine(editorBeatmap, time);

            if (added != null)
            {
                state.SelectLine(added);
                editorClock.SeekSmoothlyTo(added.Line.StartTime);
            }

            return true;
        }

        protected override void Dispose(bool isDisposing)
        {
            // The shared state outlives this drawable (the screen owns it), so the handler has to go.
            if (state.IsNotNull())
            {
                state.ViewSnapRequested -= requestViewSnap;
                state.InteractionEnded -= releaseTextBox;
            }

            base.Dispose(isDisposing);
        }

        /// <summary>A CursorContainer whose cursor is a horizontal-resize arrow (window-edge feel).</summary>
        public partial class ResizeCursorContainer : CursorContainer
        {
            protected override Drawable CreateCursor() => new SpriteIcon
            {
                Icon = FontAwesome.Solid.ArrowsAltH,
                Size = new Vector2(18),
                Origin = Anchor.Centre,
                Colour = TypeBeatStyle.TypedChar,
            };
        }

        /// <summary>
        /// The background band spanning one line's window: shows line extents (alternating
        /// tint), highlights the active line. Its grey area is treated as empty space: clicking it
        /// seeks the playhead there (and selects the line); word blocks sit above and take priority.
        /// </summary>
        private partial class LineBand : CompositeDrawable
        {
            private readonly LyricTimeline strip;
            private readonly TypeBeatHitObject hitObject;
            private readonly int lineIndex;
            private readonly Box body;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public TypeBeatHitObject HitObject => hitObject;

            public LineBand(LyricTimeline strip, TypeBeatHitObject hitObject, int lineIndex)
            {
                this.strip = strip;
                this.hitObject = hitObject;
                this.lineIndex = lineIndex;

                RelativeSizeAxes = Axes.Y;
                InternalChild = body = new Box { RelativeSizeAxes = Axes.Both };
            }

            public void UpdateLayout(LyricTimeline parent)
            {
                // During a tap-timing pass the strip shows ONLY the section being timed. The time
                // axis and playhead stay (the mapper is listening along it), but every band, block
                // and handle belonging to another line is fully hidden, not dimmed.
                if (state.HiddenByTapScope(hitObject))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;
                X = parent.PositionOf(hitObject.Line.StartTime);
                Width = Math.Max(0, parent.PositionOf(hitObject.Line.EndTime) - X);

                bool active = state.ActiveLine.Value == hitObject;

                // Same section tint as the boundaries band: a ctrl/shift-picked run of lines stays
                // visible on the fine-timing strip while the mapper works on it.
                bool sectioned = state.MultiSelectedLines.Contains(hitObject);

                body.Colour = TypeBeatStyle.PanelBackground.Lighten(active ? 0.6f : sectioned ? 0.35f : lineIndex % 2 == 0 ? 0.15f : 0f);
                body.Alpha = active || sectioned ? 0.9f : 0.7f;
            }

            protected override bool OnClick(ClickEvent e)
            {
                // Grey band area = empty space: bring the playhead here (word blocks above consume
                // their own clicks), and select the line so the detail panel edits it, on the track
                // the click landed in (backlog 445).
                strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);

                // Picking the other track inside a selected section keeps the section: that is how its backing vocals are timed.
                if (!state.MultiSelectedLines.Contains(hitObject) || strip.trackAt(e.ScreenSpaceMousePosition) == state.SelectedTrack.Value)
                    state.DropSection();

                state.SelectedLine.Value = hitObject;
                strip.selectTrackAt(e.ScreenSpaceMousePosition);
                return true;
            }
        }

        /// <summary>Modifier-click surface for a word gap, including touching word edges.</summary>
        private partial class WordJoinTarget : CompositeDrawable, IHasTooltip
        {
            private readonly TypeBeatHitObject hitObject;
            private readonly int leftIndex;

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public const string TOOLTIP = "Ctrl/Cmd+click to merge words";

            public LocalisableString TooltipText => TOOLTIP;

            public WordJoinTarget(TypeBeatHitObject hitObject, int leftIndex)
            {
                this.hitObject = hitObject;
                this.leftIndex = leftIndex;
                Anchor = Anchor.CentreLeft;
                Origin = Anchor.CentreLeft;
                RelativeSizeAxes = Axes.Y;
                Height = 0.55f;
            }

            public void UpdateLayout(LyricTimeline strip)
            {
                var units = hitObject.Line.Units;

                if (leftIndex + 1 >= units.Count || units[leftIndex].EndTime > units[leftIndex + 1].StartTime
                    || state.HiddenByTapScope(hitObject, leftIndex) || state.HiddenByTapScope(hitObject, leftIndex + 1)
                    || unromanisedAt(hitObject.Line, leftIndex + 1))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;
                // A touching boundary still gets an eight-pixel click target. For a real gap,
                // only the empty space belongs to this gesture; word bodies keep multi-selection.
                float start = strip.PositionOf(units[leftIndex].EndTime);
                float end = strip.PositionOf(units[leftIndex + 1].StartTime);
                Width = Math.Max(8, end - start);
                X = (start + end - Width) / 2;
            }

            /// <summary>Whether an unromanised word sits at <paramref name="position"/> (a loop, since this runs every frame).</summary>
            private static bool unromanisedAt(LyricLine line, int position)
            {
                var words = line.UnromanisedWords;

                for (int i = 0; i < words.Count; i++)
                {
                    if (words[i].Position == position)
                        return true;
                }

                return false;
            }

            protected override bool OnClick(ClickEvent e)
            {
                if (!e.ControlPressed && !e.SuperPressed)
                    return false;

                if (TypeBeatEditorOperations.MergeWords(editorBeatmap, hitObject, leftIndex))
                {
                    state.DropSection();

                    if (state.ActiveLine.Value != hitObject)
                        state.SelectLineAtWord(hitObject, leftIndex);
                    else
                        state.SelectUnit(leftIndex);
                }

                return true;
            }
        }

        private partial class WordBlock : CompositeDrawable
        {
            // Edge grab zone: fixed pixels, but never more than 40% of a thin block (so a narrow
            // word still has a central move region). Window-style: near an edge = resize.
            private const float edge_px = 7;

            internal enum Grab { Move, ResizeStart, ResizeEnd }

            private readonly LyricTimeline strip;
            private readonly TypeBeatHitObject hitObject;
            private readonly int index;

            private readonly Box body;
            private readonly Box progress;

            // One label per SYLLABLE SEGMENT, positioned between the word's dotted lines: an
            // undivided word has exactly one (the whole word, centred, as it always was).
            private readonly Container labels;
            private readonly List<TruncatingSpriteText> segmentLabels = new List<TruncatingSpriteText>();

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            [Resolved]
            private EditorClock editorClock { get; set; } = null!;

            private Grab grab;
            private double grabStart, grabEnd, grabTime;

            // The map at the drag's start, restored before every step so the release alone decides (backlog 466).
            private DragBaseline? baseline;

            // Shared-boundary drag (Shift on an edge two touching words share): the LEFT unit index
            // of that boundary, or -1 for an ordinary drag. Decided once at drag start.
            private int sharedBoundaryLeftIndex = -1;

            // Whether that drag is a ripple (Ctrl or Cmd held too): the words touching on from the edge come along.
            private bool rippleDrag;

            // Multi-select drag: captured at drag start so a uniform delta applies to the whole group.
            private bool groupDrag;
            private int[] groupIndices = Array.Empty<int>();
            private double[] groupOrigStart = Array.Empty<double>();
            private double[] groupOrigEnd = Array.Empty<double>();
            private bool? lastOriginalView;
            private string? lastFontFamily;

            // The label runs are re-derived only when their inputs change: the unit (immutable, so a
            // new reference is the only way its text, times, splits or rests move), the display text
            // (which differs from the unit's only for a freestyle word, once per shimmer tick) and
            // the view. An idle block allocates nothing.
            private IReadOnlyList<PausedWord.Run> runs = Array.Empty<PausedWord.Run>();
            private TimedUnit? runsUnit;
            private string? runsDisplay;
            private bool runsOriginalView;

            /// <summary>The line this block's word is on (test support).</summary>
            internal TypeBeatHitObject HitObject => hitObject;

            /// <summary>The word's index in its line (test support).</summary>
            internal int Index => index;

            public WordBlock(LyricTimeline strip, TypeBeatHitObject hitObject, int index)
            {
                this.strip = strip;
                this.hitObject = hitObject;
                this.index = index;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.CentreLeft;
                RelativeSizeAxes = Axes.Y;
                Height = 0.55f;
                Masking = true;
                CornerRadius = 4;

                InternalChildren = new Drawable[]
                {
                    body = new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.UntypedChar },
                    progress = new Box { RelativeSizeAxes = Axes.Both, Width = 0, Colour = TypeBeatStyle.SungAccent, Alpha = 0.45f },
                    labels = new Container { RelativeSizeAxes = Axes.Both },
                };
            }

            private TimedUnit unit => hitObject.Line.Units[index];

            public void UpdateLayout(LyricTimeline parent)
            {
                if (index >= hitObject.Line.Units.Count)
                    return;

                // Out of the live pass's scope: hidden outright, including the word's label, so the
                // strip carries no lyric the mapper is not currently timing.
                if (state.HiddenByTapScope(hitObject, index))
                {
                    Alpha = 0;
                    return;
                }

                float blockX = parent.PositionOf(unit.StartTime);
                X = blockX;
                Width = Math.Max(4, parent.PositionOf(unit.EndTime) - blockX);

                // Freestyle slots shimmer in the word strip too (glyphs of one advance in the label
                // font, so the substitution cannot change the word's width). Substituted on the WHOLE
                // word before it is cut, so the per-index glyph choice is unaffected by the cut.
                string display = FreestyleGlyphs.Substitute(unit.Text, parent.freestylePool.For(parent.fontStore, parent.lyricFontFamily), FreestyleGlyphs.TickFor(Time.Current));

                // The characters are cut at the word's EFFECTIVE syllable split, authored or
                // derived, so "ap" sits left of the dotted line and "ple" right of it. Derived is
                // shown as readily as authored on purpose: it is the split gameplay's judgement
                // groups already use, so the strip shows the real grouping rather than a blank.
                //
                // An authored PAUSE cuts the runs again, and moves them: the characters before a
                // breath sit in the first half and the ones after it in the second, so the rest's
                // greyed band lands in the gap between two runs instead of over the letters. That is
                // the very cut the engine times the halves by (see PausedWord), so the way the word
                // reads here is the way it is played.
                bool originalView = state.ShowOriginalLyrics.Value && unit.Original != null;

                if (!ReferenceEquals(runsUnit, unit) || runsOriginalView != originalView || !string.Equals(runsDisplay, display, StringComparison.Ordinal))
                {
                    runs = parent.runsOf(unit, hitObject.Line, display, originalView);
                    runsUnit = unit;
                    runsDisplay = display;
                    runsOriginalView = originalView;
                }

                ensureLabels(runs.Count);

                if (lastOriginalView != originalView || !string.Equals(lastFontFamily, parent.lyricFontFamily, StringComparison.Ordinal))
                {
                    foreach (var label in segmentLabels)
                        label.Font = parent.wordFont(originalView);

                    lastOriginalView = originalView;
                    lastFontFamily = parent.lyricFontFamily;
                }

                for (int i = 0; i < runs.Count; i++)
                {
                    float loX = parent.PositionOf(runs[i].StartTime) - blockX;
                    float hiX = parent.PositionOf(runs[i].EndTime) - blockX;

                    segmentLabels[i].Text = runs[i].Text;
                    PlaceLabel(segmentLabels[i], loX, hiX);
                }

                bool activeLine = state.ActiveLine.Value == hitObject;
                bool selected = activeLine && state.SelectedUnitIndices.Contains(index);

                body.Colour = ColourOf(unit, selected);

                Alpha = AlphaOf(activeLine);

                // Gameplay-style sweep: fill mirrors the sung position.
                double now = editorClock.CurrentTime;
                float fill = (float)Math.Clamp((now - unit.StartTime) / Math.Max(1, unit.EndTime - unit.StartTime), 0, 1);
                progress.Width = fill;
            }

            /// <summary>The colour of a word with nothing to say about it.</summary>
            internal static readonly Colour4 PLAIN = TypeBeatStyle.UntypedChar.Darken(0.2f);

            internal static Colour4 ColourOf(TimedUnit unit, bool selected) => selected
                ? TypeBeatStyle.Caret
                : unit.Source == TimingSource.Explicit ? TypeBeatStyle.SungAccent.Darken(0.4f) : PLAIN;

            /// <summary>Other lines' blocks stay visible but recede so the active line reads at a glance.</summary>
            internal static float AlphaOf(bool active) => active ? 1 : 0.55f;

            /// <summary>Centres a word's letters over the stretch of its block they are sung in, hidden once that is too narrow to read.</summary>
            internal static void PlaceLabel(TruncatingSpriteText text, float left, float right)
            {
                text.X = (left + right) / 2;
                text.MaxWidth = Math.Max(1, right - left - 6);
                text.Alpha = right - left < 16 ? 0 : 1;
            }

            /// <summary>Grows/shrinks the per-segment label pool to <paramref name="count"/>.</summary>
            private void ensureLabels(int count)
            {
                while (segmentLabels.Count < count)
                {
                    var text = new TruncatingSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.Centre,
                        Font = TypeBeatStyle.Mono(16),
                        Colour = TypeBeatStyle.TypedChar,
                    };

                    segmentLabels.Add(text);
                    labels.Add(text);
                }

                for (int i = count; i < segmentLabels.Count; i++)
                    segmentLabels[i].Alpha = 0;
            }

            /// <summary>Which part of the block a local X hits: window-style edge zones.</summary>
            private Grab grabAt(float localX) => GrabAt(localX, DrawWidth);

            internal static Grab GrabAt(float localX, float width)
            {
                float zone = Math.Min(edge_px, width * 0.4f);

                if (localX <= zone)
                    return Grab.ResizeStart;
                if (localX >= width - zone)
                    return Grab.ResizeEnd;

                return Grab.Move;
            }

            /// <summary>Whether a press at this point grabs one of this block's edges (see <see cref="resizeHandleAt"/>).</summary>
            public bool ResizesAt(Vector2 screenSpacePos)
                => strip.takesInputAt(this, screenSpacePos) && grabAt(ToLocalSpace(screenSpacePos).X) != Grab.Move;

            /// <summary>Which part of the block a press at this point grabs, the same zones a press here uses.</summary>
            internal Grab GrabAt(Vector2 screenSpacePos) => grabAt(ToLocalSpace(screenSpacePos).X);

            /// <summary>
            /// The LEFT unit index of the boundary an edge grab sits on, when that edge is SHARED
            /// with a touching neighbour (this word's start equals the previous word's end, or its
            /// end equals the next word's start). -1 when there is nothing on the other side to
            /// move: a body grab, an outermost edge, or an edge with a real gap beside it, where a
            /// gap is legal data and only the grabbed word's own edge may move.
            /// </summary>
            private int sharedBoundaryAt(Grab g)
            {
                var units = hitObject.Line.Units;

                if (index < 0 || index >= units.Count)
                    return -1;

                switch (g)
                {
                    case Grab.ResizeStart:
                        return index > 0 && units[index - 1].EndTime == units[index].StartTime ? index - 1 : -1;

                    case Grab.ResizeEnd:
                        return index < units.Count - 1 && units[index].EndTime == units[index + 1].StartTime ? index : -1;

                    default:
                        return -1;
                }
            }

            // Report edge-hover to the strip so it can show the horizontal-resize cursor.
            protected override bool OnHover(HoverEvent e) => false;

            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                strip.SetEdgeHovered(grabAt(ToLocalSpace(e.ScreenSpaceMousePosition).X) != Grab.Move);
                return false;
            }

            protected override void OnHoverLost(HoverLostEvent e) => strip.SetEdgeHovered(false);

            protected override bool OnClick(ClickEvent e)
            {
                state.DropSection();

                // A block on another line selects that line AND this word in one click (backlog
                // 343). Unit selection is scoped to the active line and cleared by the line change,
                // so the word is held until the line is active rather than selected here and lost.
                if (state.ActiveLine.Value != hitObject)
                {
                    state.SelectLineAtWord(hitObject, index);
                    return true;
                }

                // Ctrl+click toggles a block in/out; Shift+click selects the run from the anchor;
                // a plain click selects just this block. (Shift needs no Ctrl, so multi-select still
                // works even if Ctrl is bound to something else.)
                if (e.ControlPressed || e.SuperPressed)
                    state.ToggleUnit(index);
                else if (e.ShiftPressed && state.SelectedUnitIndex.Value >= 0)
                    state.SelectUnitRange(state.SelectedUnitIndex.Value, index);
                else
                    state.SelectUnit(index);

                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                // A hold's line gives way to a word edge it sits on, so its double click, which removes the hold, arrives here.
                if (holdOnEdge(grabAt(ToLocalSpace(e.ScreenSpaceMousePosition).X)) is int hold)
                {
                    if (!state.RefuseDuringTapPass())
                        TypeBeatEditorOperations.RemoveHold(editorBeatmap, hitObject, index, hold);

                    return true;
                }

                // Same jump the grey space between blocks gives: the caret goes exactly where the
                // mouse is, and nothing plays. (This used to replay the word with a pre-roll and an
                // auto-pause, which moved the caret somewhere the mapper had not pointed at; the R
                // hotkey still replays a whole line.)
                strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);
                return true;
            }

            /// <summary>The index of the word's hold whose line is drawn on this edge of the word, or null.</summary>
            private int? holdOnEdge(Grab edge)
            {
                if (edge == Grab.Move || index < 0 || index >= hitObject.Line.Units.Count)
                    return null;

                float at = strip.PositionOf(edge == Grab.ResizeStart ? unit.StartTime : unit.EndTime);
                var holds = unit.Objects.Holds;

                for (int i = 0; i < holds.Count; i++)
                {
                    if (Math.Abs(strip.PositionOf(edge == Grab.ResizeStart ? holds[i].StartTime : holds[i].EndTime) - at) <= edge_px)
                        return i;
                }

                return null;
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (!ownsPress(e))
                    return false;

                grab = grabAt(ToLocalSpace(e.ScreenSpaceMousePosition).X);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                if (index >= hitObject.Line.Units.Count)
                    return false;

                grabStart = unit.StartTime;
                grabEnd = unit.EndTime;
                grabTime = strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMouseDownPosition).X);

                var sel = state.SelectedUnitIndices;

                // Dragging a block that is part of a multi-selection drags the whole group; grabbing
                // any other block collapses the selection to just it (standard editor feel).
                groupDrag = state.ActiveLine.Value == hitObject && sel.Count > 1 && sel.Contains(index);

                if (groupDrag)
                {
                    state.DropSection();
                    groupIndices = sel.Where(i => i >= 0 && i < hitObject.Line.Units.Count).OrderBy(i => i).ToArray();
                    groupOrigStart = groupIndices.Select(i => hitObject.Line.Units[i].StartTime).ToArray();
                    groupOrigEnd = groupIndices.Select(i => hitObject.Line.Units[i].EndTime).ToArray();
                }
                else
                {
                    // A block on another line pulls the active line over with its word selected, the
                    // state a click would have produced.
                    strip.selectWord(hitObject, index);
                }

                // Shift on a shared word edge drags the BOUNDARY: both the left word's end and the
                // right word's start follow the cursor, instead of the neighbour walling the drag
                // off. Latched here, once, so a Shift pressed or released mid-drag cannot switch
                // the gesture out from under the mapper's hand. A group drag keeps its own uniform
                // delta semantics, and Shift on the block BODY is still a plain rigid move.
                sharedBoundaryLeftIndex = !groupDrag && e.ShiftPressed ? sharedBoundaryAt(grab) : -1;
                rippleDrag = e.ControlPressed || e.SuperPressed;

                state.BeginInteraction();
                editorBeatmap.BeginChange();
                baseline = DragBaseline.Capture(editorBeatmap);
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                baseline?.Restore();

                // Over the backing lane the words are offered to it (LyricTimeline.TrackTransfer.cs): they
                // stay where the drag found them until the release decides. Asking for the line's width
                // starts measuring it, so the drop can place the new backing words over their letters.
                if (dropsOnBacking(e.ScreenSpaceMousePosition))
                {
                    strip.trackDropTarget = LyricTrack.Backing;
                    _ = strip.BackingLineEdges(hitObject);
                    return;
                }

                strip.trackDropTarget = null;

                double cursorTime = strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMousePosition).X);
                double delta = cursorTime - grabTime;
                double anchor = groupDrag ? (grab == Grab.ResizeEnd ? groupOrigEnd[0] : groupOrigStart[0]) : grabStart;
                delta = strip.SnapToGrid(anchor + delta) - anchor;

                if (groupDrag)
                {
                    // Every selected block moves/stretches by the SAME delta (the mouse distance),
                    // never clipped individually to the cursor.
                    var mode = grab switch
                    {
                        Grab.ResizeStart => TypeBeatEditorOperations.UnitGroupEdit.ResizeStart,
                        Grab.ResizeEnd => TypeBeatEditorOperations.UnitGroupEdit.ResizeEnd,
                        _ => TypeBeatEditorOperations.UnitGroupEdit.Move,
                    };

                    TypeBeatEditorOperations.EditUnitGroup(editorBeatmap, hitObject, groupIndices, groupOrigStart, groupOrigEnd, delta, mode);
                    return;
                }

                // A WORD BOUNDARY is being dragged (one edge, on its own): magnet it to the caret.
                // The group drag keeps its uniform-delta semantics, and a body move drags no
                // boundary at all, so neither is magneted.
                double boundaryTime = strip.timingSettings.SnapToGrid.Value ? strip.SnapToGrid(cursorTime) : strip.MagnetToCaret(cursorTime);

                if (sharedBoundaryLeftIndex >= 0)
                {
                    // Shift+edge: the shared boundary itself follows the cursor, retiming both words, or with
                    // Ctrl moving the whole touching run after it.
                    if (rippleDrag)
                        TypeBeatEditorOperations.RippleUnitBoundary(editorBeatmap, hitObject, sharedBoundaryLeftIndex, boundaryTime);
                    else
                        TypeBeatEditorOperations.SetSharedUnitBoundary(editorBeatmap, hitObject, sharedBoundaryLeftIndex, boundaryTime);

                    return;
                }

                switch (grab)
                {
                    case Grab.ResizeStart:
                        // The dragged edge follows the cursor directly (SetUnitTiming clamps it).
                        TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, hitObject, index, boundaryTime, grabEnd);
                        break;

                    case Grab.ResizeEnd:
                        // The line's sung end (end_ms) rides on its LAST word's end, so this drag is
                        // also the sung-end lever the removed blue flag used to be: on a Line map it
                        // re-spreads the whole line, elsewhere end_ms simply follows the word.
                        TypeBeatEditorOperations.SetUnitEnd(editorBeatmap, hitObject, index, grabStart, boundaryTime);
                        break;

                    default:
                        // Rigid move: keeps the word's width and just stops at a neighbour.
                        TypeBeatEditorOperations.MoveUnit(editorBeatmap, hitObject, index, grabStart + delta);
                        break;
                }
            }

            /// <summary>
            /// Whether a release here would move the dragged words onto the backing track: a plain body
            /// drag (not an edge, not a Shift shared boundary), over the lane.
            /// </summary>
            private bool dropsOnBacking(Vector2 screenSpacePosition)
                => grab == Grab.Move && sharedBoundaryLeftIndex < 0 && strip.trackAt(screenSpacePosition) == LyricTrack.Backing;

            protected override void OnDragEnd(DragEndEvent e)
            {
                // Inside the drag's transaction, from the map as the drag found it, so the drop is the gesture's one undo step.
                if (baseline != null && dropsOnBacking(e.ScreenSpaceMousePosition))
                {
                    baseline.Restore();
                    strip.dropOnBacking(hitObject, groupDrag ? groupIndices : new[] { index });
                }

                strip.trackDropTarget = null;
                groupDrag = false;
                sharedBoundaryLeftIndex = -1;
                baseline = null;
                editorBeatmap.EndChange();
                state.EndInteraction();
            }
        }

        /// <summary>
        /// The SHARED boundary at a line's start: dragging it moves this line's start AND the
        /// previous line's end together (one boundary between adjacent lines).
        /// </summary>
        private partial class BoundaryHandle : CompositeDrawable
        {
            private readonly LyricTimeline strip;
            private readonly TypeBeatHitObject hitObject;
            private readonly Box line;

            // The map at the drag's start, restored before every step so the release alone decides (backlog 466).
            private DragBaseline? baseline;

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            /// <summary>The line whose start this is.</summary>
            internal TypeBeatHitObject HitObject => hitObject;

            public BoundaryHandle(LyricTimeline strip, TypeBeatHitObject hitObject)
            {
                this.strip = strip;
                this.hitObject = hitObject;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Y;
                // Wide hit box (grabbable), thin visual line; the boundary is only 3px on screen
                // but the click target is 22px so it is easy to hit.
                Width = 22;

                InternalChild = line = new Box
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Y,
                    Width = 3,
                    Colour = TypeBeatStyle.Caret,
                };
            }

            public void UpdateLayout(LyricTimeline parent)
            {
                Alpha = state.HiddenByTapScope(hitObject) ? 0 : 1;

                if (Alpha > 0)
                    X = parent.PositionOf(hitObject.Line.StartTime);
            }

            public override bool HandlePositionalInput => true;

            // The boundary sits above the word blocks and runs the strip's full height. Where a word's
            // edge (or any other resize handle) lies under it, that handle already shows the resize
            // cursor, so it takes the press too (backlog 473): a line's first word starting on the line's
            // start used to show the word's cursor and then drag the line. Above and below the block the
            // boundary is the only thing there, and is grabbed as before. Opting out of the hit test
            // (rather than declining the press) keeps hover, click and drag all on the same target.
            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
                => base.ReceivePositionalInputAt(screenSpacePos) && !strip.resizeHandleAt(screenSpacePos);

            protected override bool OnHover(HoverEvent e)
            {
                line.Width = 5;
                return false;
            }

            protected override void OnHoverLost(HoverLostEvent e) => line.Width = 3;

            protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e);

            // The handle owns the press (OnMouseDown above), so the band underneath never sees the
            // gesture: without an OnClick of its own there is no clicked drawable for the framework
            // to route a double click to, and both clicks are simply eaten. Claiming the single
            // click leaves it inert (the handle is a drag target) but makes the double click
            // reachable, and it stops there, so the empty-space "add line" never fires from a handle.
            protected override bool OnClick(ClickEvent e) => true;

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                strip.SeekTo(hitObject.Line.StartTime);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                state.BeginInteraction();
                editorBeatmap.BeginChange();
                baseline = DragBaseline.Capture(editorBeatmap);
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                // From the map as the drag found it: a word the boundary squished on the way out is
                // whole again once the cursor comes back (backlog 466).
                baseline?.Restore();
                TypeBeatEditorOperations.SetLineStart(editorBeatmap, hitObject, strip.SnapToGrid(strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMousePosition).X)));
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                baseline = null;
                editorBeatmap.EndChange();
                state.EndInteraction();
            }
        }

        /// <summary>
        /// A draggable DOTTED line inside a word block marking one syllable subdivision. Dragging it
        /// re-times that boundary (clamped inside the word); double-clicking removes it; ALT/OPTION
        /// clicking splits the WORD in two at it, consuming the subdivision as the gap between the two
        /// new words (see <see cref="TypeBeatEditorOperations.SplitWord"/>). Added by the "subdivide
        /// word" action, one per boundary. Sits in the handle layer above the word blocks.
        ///
        /// <para>SHIFT+Dragging it PROMOTES it into an authored pause instead: the divider is dragged as
        /// it always is, and the span it was dragged across becomes the rest (see
        /// <see cref="TypeBeatEditorOperations.ExtendSubdivisionIntoPause"/>). The modifier is latched
        /// when the drag begins - like the word blocks' Shift-on-a-shared-edge gesture - so a Shift
        /// pressed or released mid-drag cannot switch the gesture out from under the mapper's hand. The
        /// promotion lands on RELEASE, because the span it needs is only known once the divider has come
        /// to rest, and it is a no-op (leaving the plain re-time the drag already made) wherever a rest
        /// cannot sit, with no preview to promise otherwise.</para>
        ///
        /// <para>While such a drag sweeps, the rest it would author is DRAWN as it grows: a greyed band
        /// (the word strip's own rest fill) reaching from where the divider stood to where the cursor
        /// holds it, fading up over <see cref="promotion_fade_ms"/>. It is a preview only - nothing is
        /// authored until the release - so the mapper can size a breath by eye before committing it, and
        /// watch it collapse again if they drag it back to nothing.</para>
        /// </summary>
        private partial class SyllableHandle : CompositeDrawable
        {
            /// <summary>How wide around its line it takes a press.</summary>
            internal const float GRAB_WIDTH = 16;

            /// <summary>How long the promotion preview takes to fade up (and back down) once a real sweep exists.</summary>
            private const double promotion_fade_ms = 120;

            private readonly LyricTimeline strip;
            private readonly TypeBeatHitObject hitObject;
            private readonly int unitIndex;
            private readonly int boundaryIndex;

            // The map at the drag's start, restored before every step so the release alone decides (backlog 466).
            private DragBaseline? baseline;
            private readonly Container visual;
            private readonly Box promotionBand;

            private LyricLine? appearanceLine;
            private BeatmapLanguage appearanceLanguage;
            private bool appearanceOriginalView;

            // Shift latched at drag start, and where the divider STARTED (the rest's near edge).
            private bool promote;
            private double promotedFrom;

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            /// <summary>The line of the word this subdivision is in.</summary>
            internal TypeBeatHitObject HitObject => hitObject;

            /// <summary>The word's index in its line.</summary>
            internal int UnitIndex => unitIndex;

            /// <summary>The index into the word's subdivision boundaries.</summary>
            internal int BoundaryIndex => boundaryIndex;

            public SyllableHandle(LyricTimeline strip, TypeBeatHitObject hitObject, int unitIndex, int boundaryIndex)
            {
                this.strip = strip;
                this.hitObject = hitObject;
                this.unitIndex = unitIndex;
                this.boundaryIndex = boundaryIndex;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Y;
                // Match the word block's height so the dotted line reads as splitting the block, with
                // a wide invisible grab zone (like BoundaryHandle) around a thin dotted visual.
                Height = 0.55f;
                Width = GRAB_WIDTH;

                InternalChildren = new Drawable[]
                {
                    // The live preview of the rest a SHIFT+drag is opening (see promotionBand below): the
                    // same greyed fill the committed rest wears, so what the mapper watches grow is what
                    // they will get.
                    promotionBand = new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = 0,
                        Colour = TypeBeatStyle.Background,
                        Alpha = 0,
                    },
                    visual = dottedLine(),
                };
            }

            public override bool HandlePositionalInput => true;

            /// <summary>How wide, in pixels, the live rest preview is right now (0 when none is showing).</summary>
            internal float PromotionBandWidth => promotionBand.Width;

            /// <summary>How opaque the live rest preview is right now.</summary>
            internal float PromotionBandAlpha => promotionBand.Alpha;

            /// <summary>Current boundary time, or null when this handle's word/boundary no longer exists.</summary>
            private double? boundaryTime()
            {
                var units = hitObject.Line.Units;

                if (unitIndex < 0 || unitIndex >= units.Count)
                    return null;

                var boundaries = units[unitIndex].SyllableBoundaries;

                if (boundaryIndex < 0 || boundaryIndex >= boundaries.Count)
                    return null;

                return boundaries[boundaryIndex];
            }

            public void UpdateLayout(LyricTimeline parent)
            {
                double? time = boundaryTime();

                // Stale handle (an undo/edit dropped this boundary before the next rebuild), or a
                // word outside the live pass's scope; hide it either way.
                Alpha = time.HasValue && !state.HiddenByTapScope(hitObject, unitIndex) ? 1 : 0;

                if (time.HasValue)
                {
                    X = parent.PositionOf(time.Value);
                    updateAppearance();
                }

                updatePromotionBand(parent);
            }

            private void updateAppearance()
            {
                var line = hitObject.Line;
                var language = editorBeatmap.Metadata.Language;
                bool originalView = state.ShowOriginalLyrics.Value;

                // Alignment is only rechecked after an edit, language change or view toggle.
                // The idle timeline must not repeat dictionary lookups or derive splits per frame.
                if (ReferenceEquals(appearanceLine, line) && appearanceLanguage == language && appearanceOriginalView == originalView)
                    return;

                var unit = line.Units[unitIndex];
                bool applicable = true;

                if (originalView && unit.Original != null)
                {
                    var splits = SyllableSegments.SplitsFor(unit);
                    applicable = boundaryIndex < splits.Count && OriginalLyricSubdivisions.SourceCut(unit, splits[boundaryIndex],
                        TypeBeatEditorOperations.OriginalSubdivisionLanguage(editorBeatmap, line)).HasValue;
                }

                visual.Colour = applicable ? TypeBeatStyle.TypedChar : TypeBeatStyle.UntypedChar;
                appearanceLine = line;
                appearanceLanguage = language;
                appearanceOriginalView = originalView;
            }

            /// <summary>
            /// Draws the rest a SHIFT+drag would author, as the mapper sweeps it: a band reaching from
            /// where the divider stood when the drag began (<see cref="promotedFrom"/>) to where the
            /// cursor holds it now, so the breath GROWS under their hand - and shrinks back, or flips to
            /// the other side of the divider, if that is where they take it. Nothing is authored here
            /// (that is <see cref="TypeBeatEditorOperations.ExtendSubdivisionIntoPause"/>'s job on
            /// release); this is the preview that lets a breath be sized by eye first.
            ///
            /// <para>It appears only once the sweep is long enough to be one - the same
            /// <see cref="TypeBeatEditorOperations.MIN_SYLLABLE_MS"/> a promotion needs - and fades over
            /// <see cref="promotion_fade_ms"/> so it does not pop into being. Re-anchored on the divider,
            /// whose own position IS the cursor while the drag is live.</para>
            /// </summary>
            private void updatePromotionBand(LyricTimeline parent)
            {
                if (!promote || boundaryTime() is not double now)
                {
                    promotionBand.Alpha = 0;
                    return;
                }

                double from = parent.PositionOf(promotedFrom);
                double to = parent.PositionOf(now);
                float left = (float)Math.Min(from, to);
                float right = (float)Math.Max(from, to);

                // Local space: the handle is a 16 px grab zone whose CENTRE is the divider's own time, so
                // the band's left edge is measured out from that centre.
                promotionBand.X = left - X + Width / 2;
                promotionBand.Width = Math.Max(0, right - left);

                float wanted = TypeBeatEditorOperations.WithPromotedRest(hitObject.Line.Units[unitIndex], boundaryIndex, promotedFrom, now) != null ? 0.6f : 0f;

                // Only re-aimed when it is actually somewhere else, so the fade is not restarted every
                // frame (which would never let it arrive).
                if (Math.Abs(promotionBand.Alpha - wanted) > 0.01f)
                    promotionBand.FadeTo(wanted, promotion_fade_ms, wanted > 0 ? Easing.OutQuint : Easing.Out);
            }

            protected override bool OnHover(HoverEvent e)
            {
                visual.Width = 4;
                visual.Alpha = 1;
                return false;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                visual.Width = 2;
                visual.Alpha = 0.85f;
            }

            protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e);

            protected override bool OnClick(ClickEvent e)
            {
                // ALT/OPTION+CLICK turns this subdivision into a WORD BREAK: the characters either
                // side of it become two words, and the dotted line itself becomes the space between
                // them. Offered here because the gesture belongs to the handle the mapper is pointing
                // at, and it is the natural promotion of "this syllable boundary is really a word
                // boundary". Alt is free on this surface: the compose screen uses it only to SUPPRESS
                // its typing hotkeys, and no other timeline gesture claims it.
                if (e.AltPressed && !state.RefuseDuringTapPass())
                    TypeBeatEditorOperations.SplitWord(editorBeatmap, hitObject, unitIndex, boundaryIndex);

                // Pull selection to this word so the detail panel / subdivide button target it. After a split that is its
                // first half; the words behind it have moved up one, and a selection left there would be on another word.
                strip.selectWord(hitObject, unitIndex);

                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return true;

                if (!TypeBeatEditorOperations.RemoveSyllableBoundary(editorBeatmap, hitObject, unitIndex, boundaryIndex))
                    state.Refuse();
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                // As a click does: the next key acts on the word that was just edited.
                strip.selectWord(hitObject, unitIndex);

                double? from = boundaryTime();

                // SHIFT+drag promotes this divider into a rest. Whether THIS sweep is one the word can take
                // (it may already carry breaths, and the new one must fit among them) is asked by
                // updatePromotionBand, which only previews a rest the release would really author.
                promote = e.ShiftPressed && from.HasValue;
                promotedFrom = from ?? 0;
                state.BeginInteraction();
                editorBeatmap.BeginChange();
                baseline = DragBaseline.Capture(editorBeatmap);
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                baseline?.Restore();
                double draggedTo = strip.SnapToGrid(strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMousePosition).X));

                TypeBeatEditorOperations.SetSyllableBoundary(editorBeatmap, hitObject, unitIndex, boundaryIndex, draggedTo);
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                // The promotion is a modifier on the WHOLE gesture: the divider re-timed exactly as a
                // plain drag re-times it, and only on release does the span it swept become a rest.
                // It ends where the divider stopped, as previewed: the cursor may have run on past a neighbour.
                if (promote && boundaryTime() is double to)
                    TypeBeatEditorOperations.ExtendSubdivisionIntoPause(editorBeatmap, hitObject, unitIndex, boundaryIndex, promotedFrom, to);

                promote = false;
                baseline = null;
                editorBeatmap.EndChange();
                state.EndInteraction();
            }
        }

        /// <summary>
        /// ONE of a word's AUTHORED PAUSES (the Map Editor's Insert Pause), drawn as a greyed-out band
        /// across the word block with a draggable handle on each of its edges. The band says at a glance
        /// that nothing is sung here and how long the breath lasts. Its right edge carries a subdivision's
        /// dotted line, because that is what it is to the ear and the fingers: it ticks in playback
        /// (see <see cref="EditorTickTimes"/>) and the engine times
        /// the characters after the rest from its end (see <see cref="Gameplay.TypingLine"/>). A word may
        /// carry several, one per breath (see <see cref="Beatmaps.TimedUnit.Pauses"/>), each with its own
        /// region and its own pair of edges.
        ///
        /// <para>Both edges reuse the syllable-boundary handle idiom - a wide invisible grab zone, drag
        /// retiming, the strip's horizontal-resize cursor, with the left edge drawing no line, the band's
        /// edge being its mark - in ONE region, because the two edges belong to one rest and their grab zones
        /// therefore stay a fixed number of pixels wide however far the strip is zoomed out. When a
        /// rest is shorter on screen than those zones are wide the two overlap; the END edge is added
        /// last and so takes the press, which is the one a mapper widening a breath reaches for, and
        /// the START edge becomes reachable as soon as the rest is widened or the strip zoomed in.</para>
        /// </summary>
        private partial class PauseRegion : CompositeDrawable
        {
            private readonly TypeBeatHitObject hitObject;
            private readonly int unitIndex;
            private readonly int pauseIndex;

            private readonly Box band;
            private readonly PauseEdgeHandle startEdge;
            private readonly PauseEdgeHandle endEdge;

            internal TypeBeatHitObject HitObject => hitObject;
            internal int UnitIndex => unitIndex;

            /// <summary>The dotted line at the rest's right end.</summary>
            public Drawable EndLine => endEdge.Line!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public PauseRegion(LyricTimeline strip, TypeBeatHitObject hitObject, int unitIndex, int pauseIndex)
            {
                this.hitObject = hitObject;
                this.unitIndex = unitIndex;
                this.pauseIndex = pauseIndex;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.CentreLeft;
                RelativeSizeAxes = Axes.Y;
                // The band matches the word block's own height, so it reads as "this stretch of the
                // word is not sung" rather than as an overlay floating over it.
                Height = 0.55f;

                InternalChildren = new Drawable[]
                {
                    band = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = TypeBeatStyle.Background,
                        Alpha = 0.6f,
                    },
                    startEdge = new PauseEdgeHandle(strip, hitObject, unitIndex, pauseIndex, start: true),
                    endEdge = new PauseEdgeHandle(strip, hitObject, unitIndex, pauseIndex, start: false),
                };
            }

            public void UpdateLayout(LyricTimeline parent)
            {
                var units = hitObject.Line.Units;

                // Stale (an undo dropped the rest before the next rebuild), out of the live pass's
                // scope, or a word that no longer has this pause: hidden outright, like every other
                // handle on this strip.
                if (unitIndex < 0 || unitIndex >= units.Count || pauseIndex < 0 || pauseIndex >= units[unitIndex].Pauses.Count
                    || state.HiddenByTapScope(hitObject, unitIndex))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;

                var pause = units[unitIndex].Pauses[pauseIndex];
                float x = parent.PositionOf(pause.StartTime);
                X = x;
                // Never narrower than a sliver, so a very short rest still READS as a band even though
                // its edges stay grabbable regardless (their zones are fixed pixels, not proportions).
                Width = Math.Max(2, parent.PositionOf(pause.EndTime) - x);

                startEdge.X = 0;
                endEdge.X = Width;
            }

            /// <summary>Whether a press at this point grabs one of the rest's edges (see <see cref="resizeHandleAt"/>).</summary>
            public bool ResizesAt(Vector2 screenSpacePos) => startEdge.ResizesAt(screenSpacePos) || endEdge.ResizesAt(screenSpacePos);
        }

        /// <summary>
        /// One draggable edge of an authored rest, and the double-click that takes the rest back out.
        /// Deliberately the same interaction as <see cref="SyllableHandle"/>'s: a wide invisible grab zone
        /// and drag retiming (clamped by
        /// <see cref="TypeBeatEditorOperations.SetWordPauseStart"/> / <c>SetWordPauseEnd</c>), and the
        /// press pulling the word's line into the detail panel so the panel's actions point at the same
        /// word. Undo/redo is one step per drag, exactly as for every other handle here. Only the END
        /// edge draws a line, a subdivision's (see <see cref="PauseRegion"/>); the start edge has the
        /// band's own edge for its mark.
        /// </summary>
        private partial class PauseEdgeHandle : CompositeDrawable
        {
            // Wide enough to be easy to hit, invisible, and identical to the other handles' grab width.
            private const float grab_width = 16;

            private readonly LyricTimeline strip;
            private readonly TypeBeatHitObject hitObject;
            private readonly int unitIndex;
            private readonly int pauseIndex;
            private readonly bool start;

            // The map at the drag's start, restored before every step so the release alone decides (backlog 466).
            private DragBaseline? baseline;

            /// <summary>The dotted line this edge draws: the end edge's, none on the start edge.</summary>
            public Drawable? Line { get; }

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public PauseEdgeHandle(LyricTimeline strip, TypeBeatHitObject hitObject, int unitIndex, int pauseIndex, bool start)
            {
                this.strip = strip;
                this.hitObject = hitObject;
                this.unitIndex = unitIndex;
                this.pauseIndex = pauseIndex;
                this.start = start;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Y;
                Width = grab_width;

                if (!start)
                    AddInternal(Line = dottedLine());
            }

            public override bool HandlePositionalInput => true;

            /// <summary>Whether a press at this point grabs this edge (see <see cref="resizeHandleAt"/>).</summary>
            public bool ResizesAt(Vector2 screenSpacePos) => strip.takesInputAt(this, screenSpacePos);

            // The edge reports its own hover through OnMouseMove rather than OnHover, exactly as
            // WordBlock's edges do: the two must behave identically for a press that arrives in the
            // same frame as the move that produced it (a scripted drag, and a fast real one), and the
            // block's idiom is the one this strip is already built around.
            protected override bool OnHover(HoverEvent e) => false;

            // Handled, or the word block under the edge reports its own body straight after and
            // takes the resize cursor away again.
            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                if (Line != null)
                {
                    Line.Width = 4;
                    Line.Alpha = 1;
                }

                strip.SetEdgeHovered(true);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                if (Line != null)
                {
                    Line.Width = 2;
                    Line.Alpha = 0.85f;
                }

                strip.SetEdgeHovered(false);
            }

            // The handle owns the press (so the band, the block and the strip never see the gesture);
            // claiming the single click as inert is what makes the double click reachable, exactly as
            // BoundaryHandle does.
            protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e);

            protected override bool OnClick(ClickEvent e)
            {
                strip.selectWord(hitObject, unitIndex);

                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return true;

                TypeBeatEditorOperations.RemoveWordPause(editorBeatmap, hitObject, unitIndex, pauseIndex);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                strip.selectWord(hitObject, unitIndex);
                strip.SetEdgeDragging(true);
                state.BeginInteraction();
                editorBeatmap.BeginChange();
                baseline = DragBaseline.Capture(editorBeatmap);
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                baseline?.Restore();
                double time = strip.SnapToGrid(strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMousePosition).X));

                if (start)
                    TypeBeatEditorOperations.SetWordPauseStart(editorBeatmap, hitObject, unitIndex, pauseIndex, time);
                else
                    TypeBeatEditorOperations.SetWordPauseEnd(editorBeatmap, hitObject, unitIndex, pauseIndex, time);
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                strip.SetEdgeDragging(false);
                baseline = null;
                editorBeatmap.EndChange();
                state.EndInteraction();
            }
        }

    }
}
