// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// The BACKING VOCAL lane (backlog 445): a second track across the top of the strip, over the
    /// main word blocks, which are squeezed to four fifths of their height to make room for it and
    /// stay centred on the strip (<see cref="MAIN_TRACK_HEIGHT"/>). It shares the lines' bands and boundaries, so both tracks
    /// always cut the song at the same line divisions.
    ///
    /// <para>A backing word is a block placed by WHEN it is sung: its body moves it and its edges
    /// resize it, like a word block, with the backing words either side of it as walls on its start
    /// (see <see cref="TypeBeatEditorOperations.MoveBackingVocal"/>). Below each block sits its
    /// ANCHOR, joined to the centre of the block's bottom edge by a dotted line: the anchor says
    /// WHERE across the line the word pops up in gameplay, as a fraction of the line's width, drawn
    /// here against the line's band (the band's left edge is the lyric's left end). Anchors spread
    /// evenly across the line until one is dragged (<see cref="BackingVocals.DefaultAnchor"/>), and
    /// double-clicking one puts it back. Display data only: nothing here changes what is typed.</para>
    ///
    /// <para>The two tracks are SELECTED like a word is (<see cref="LyricEditState.SelectedTrack"/>):
    /// a click in a track, on a block, an anchor or its empty space, picks it for the word actions
    /// ("add word" adds a backing word on the backing track), and the other track is drawn dimmed.
    /// A backing word's text is edited in the line list, in brackets after the line's own.</para>
    ///
    /// <para>A SUBDIVIDED word (backlog 452) is drawn as one block with a dotted divider per cut, like
    /// a word block, and selects, moves and resizes as one. The block's own draws the first piece's
    /// letters, and each later piece a label of its own that takes no input; every piece has its own
    /// anchor and dotted line, because each pops up on its own in gameplay.</para>
    ///
    /// <para>TRACKS (backlog 460). Backing words may overlap, two voices at once: words that overlap
    /// in time go on separate TRACKS (<see cref="BackingVocals.Tracks"/>), track 0 next to the typed
    /// words and each further one above the last, stacked flush: a block's bottom edge touches the top
    /// of the block on the track below. The lane keeps its height; with the backing track selected the
    /// wheel scrolls it smoothly up and down the stack (Ctrl+wheel still zooms), and the lane scrolls
    /// just far enough to keep the selected word in view, so a word dragged onto another, or past it,
    /// stays in sight. All anchors share the one row under track 0. Dragging a word past another reorders them (see
    /// <see cref="TypeBeatEditorOperations.MoveBackingVocal"/>). Blocks, anchors and dividers are SLOTS
    /// by index: each draws whichever word holds its index now, so a reorder needs no rebuild.</para>
    /// </summary>
    public partial class LyricTimeline
    {
        /// <summary>The share of the strip's height the MAIN track keeps, centred on the strip. Its word blocks and their handles shrink with it.</summary>
        public const float MAIN_TRACK_HEIGHT = 0.8f;

        /// <summary>
        /// The backing lane's height as a share of the strip: the room above the main track's word
        /// blocks, which sit at 55% of the main track, centred on the strip, so they start at 28% of it.
        /// </summary>
        public const float BACKING_LANE_HEIGHT = 0.26f;

        // Inside the lane (its own 0..1): the blocks across the upper half, the anchors' centres low
        // down, and the dotted lines between them.
        private const float backing_block_top = 0.08f;
        private const float backing_block_height = 0.46f;
        private const float backing_anchor_y = 0.82f;

        // The anchor dot's radius: the dotted line stops at the dot rather than running into it.
        private const float backing_anchor_radius = 5;

        /// <summary>How opaque the track the word actions are NOT addressing is drawn (see <see cref="LyricEditState.SelectedTrack"/>).</summary>
        public const float UNSELECTED_TRACK_ALPHA = 0.35f;

        // The selected track's light and the other one's shade: a wash of the lyric colour over the
        // first, of the background over the second.
        private const float selected_track_light = 0.07f;
        private const float unselected_track_shade = 0.4f;

        private readonly Box backingTrackShade;
        private readonly Box mainTrackShade;

        private readonly Container mainBlockTrack;
        private readonly Container mainHandleTrack;
        private readonly Container backingBlockLane;
        private readonly Container backingAnchorLane;

        private readonly Container backingConnectorLayer;
        private readonly Container backingBlockLayer;
        private readonly Container backingAnchorLayer;

        private readonly List<BackingBlock> backingBlocks = new List<BackingBlock>();
        private readonly List<BackingAnchor> backingAnchors = new List<BackingAnchor>();
        private readonly List<BackingConnector> backingConnectors = new List<BackingConnector>();
        private readonly List<BackingDivider> backingDividers = new List<BackingDivider>();
        private readonly List<BackingJoinTarget> backingJoins = new List<BackingJoinTarget>();

        private readonly BackingTrackScrollbar backingScrollbar;

        // Each line's tracks, recomputed only when its (immutable) line changes, so the idle frame
        // allocates nothing.
        private readonly Dictionary<TypeBeatHitObject, (LyricLine Line, int[] Tracks)> backingTracks = new Dictionary<TypeBeatHitObject, (LyricLine, int[])>();

        /// <summary>How many tracks the lane holds: the most any line needs, at least one.</summary>
        private int backingTrackCount = 1;

        /// <summary>
        /// How far the lane's content is scrolled down (so the tracks above come into view), and where that
        /// is drawn right now (it eases there), both in lane heights: 0 shows track 0 where the single
        /// track always sat, <see cref="backingMaxScroll"/> brings the top track down to that place.
        /// </summary>
        private float backingScrollTarget;

        private float backingScroll;

        /// <summary>How far one wheel notch scrolls, in lane heights: half a track.</summary>
        private const float backing_scroll_per_notch = backing_block_height / 2;

        /// <summary>The furthest the lane scrolls: the top track brought down to where track 0 sits.</summary>
        private float backingMaxScroll => (backingTrackCount - 1) * backing_block_height;

        // The selected word the lane last followed to its track: it follows again only when this changes,
        // so the wheel can still look at the other tracks while a word is selected.
        private (TypeBeatHitObject? Line, int Index, int Track) backingFollowed = (null, -1, -1);

        [Resolved(CanBeNull = true)]
        private Editor? editor { get; set; }

        /// <summary>The gameplay preview a dragged anchor has put in the editor's place, or none.</summary>
        private BackingVocalPreview? backingPreview;

        /// <summary>Puts a preview of where backing word <paramref name="index"/> pops up in the editor's place (in an editor).</summary>
        private void beginBackingPreview(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index)
        {
            if (editor == null)
                return;

            backingPreview = new BackingVocalPreview(editorBeatmap, hitObject, index);
            editor.ShowPreview(backingPreview);
        }

        private void endBackingPreview()
        {
            if (backingPreview == null)
                return;

            backingPreview = null;
            editor?.HidePreview();
        }

        /// <summary>The backing word being dragged (its index right now, which a reorder changes), or none; drawn lit.</summary>
        private (TypeBeatHitObject? Line, int Index) draggedBacking = (null, -1);

        /// <summary>A container over the main track: <see cref="MAIN_TRACK_HEIGHT"/> of the strip, centred on it, so the word blocks sit in the middle of the view.</summary>
        private static Container mainTrack(params Drawable[] content) => new Container
        {
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.CentreLeft,
            RelativeSizeAxes = Axes.Both,
            Height = MAIN_TRACK_HEIGHT,
            Children = content,
        };

        /// <summary>
        /// A container over the backing lane: the top <see cref="BACKING_LANE_HEIGHT"/> of the strip.
        /// Masked, because the tracks the lane is not scrolled to sit just above or below it.
        /// </summary>
        private static Container backingLane(params Drawable[] content) => new Container
        {
            RelativeSizeAxes = Axes.Both,
            Height = BACKING_LANE_HEIGHT,
            Masking = true,
            Children = content,
        };

        /// <summary>A wash over one track's area (the lane above its bottom edge, or the main track below it), coloured by <see cref="updateTrackDim"/>.</summary>
        private static Box trackShade(bool backing) => new Box
        {
            Anchor = backing ? Anchor.TopLeft : Anchor.BottomLeft,
            Origin = backing ? Anchor.TopLeft : Anchor.BottomLeft,
            RelativeSizeAxes = Axes.Both,
            Height = backing ? BACKING_LANE_HEIGHT : 1 - BACKING_LANE_HEIGHT,
        };

        /// <summary>The lane's quiet bottom edge, so the two tracks read as two.</summary>
        private static Drawable backingLaneSeparator() => new Box
        {
            Anchor = Anchor.BottomLeft,
            Origin = Anchor.BottomLeft,
            RelativeSizeAxes = Axes.X,
            Height = 1,
            Colour = TypeBeatStyle.TypedChar,
            Alpha = 0.08f,
        };

        private void addBackingVocals(TypeBeatHitObject hitObject, LineVisuals visuals)
        {
            // First, so the line's edge rings draw under its anchors.
            addBackingLineBounds(hitObject, visuals);

            for (int k = 0; k < hitObject.Line.BackingVocals.Count; k++)
            {
                visuals.Add(backingConnectorLayer, backingConnectors, new BackingConnector(hitObject, k));
                visuals.Add(backingBlockLayer, backingBlocks, new BackingBlock(this, hitObject, k));
                visuals.Add(backingAnchorLayer, backingJoins, new BackingJoinTarget(this, hitObject, k));
                visuals.Add(backingAnchorLayer, backingDividers, new BackingDivider(this, hitObject, k));
                visuals.Add(backingAnchorLayer, backingAnchors, new BackingAnchor(this, hitObject, k));
            }
        }

        /// <summary>
        /// The backing lane's part of <see cref="resizeHandleAt"/>: a backing block's edge zone. Only the
        /// blocks: the dividers and anchors already sit ABOVE the line boundaries (backingAnchorLayer).
        /// </summary>
        private bool backingResizeHandleAt(Vector2 screenSpacePos)
        {
            foreach (var block in backingBlocks)
            {
                if (block.ResizesAt(screenSpacePos))
                    return true;
            }

            return false;
        }

        private void clearBackingVocals()
        {
            backingConnectorLayer.Clear();
            backingBlockLayer.Clear();
            backingAnchorLayer.Clear();
            backingBlocks.Clear();
            backingAnchors.Clear();
            backingConnectors.Clear();
            backingDividers.Clear();
            backingJoins.Clear();
            backingLineBounds.Clear();
            backingTracks.Clear();
            lineWidthProbe.Prune();
        }

        /// <summary>The track of each of <paramref name="hitObject"/>'s backing entries (see <see cref="BackingVocals.Tracks"/>).</summary>
        private int[] tracksOf(TypeBeatHitObject hitObject)
        {
            var line = hitObject.Line;

            if (backingTracks.TryGetValue(hitObject, out var cached) && ReferenceEquals(cached.Line, line))
                return cached.Tracks;

            int[] tracks = BackingVocals.Tracks(line.BackingVocals);
            backingTracks[hitObject] = (line, tracks);
            return tracks;
        }

        private int trackOf(TypeBeatHitObject hitObject, int index)
        {
            int[] tracks = tracksOf(hitObject);
            return index >= 0 && index < tracks.Length ? tracks[index] : 0;
        }

        /// <summary>The word before or after entry <paramref name="index"/>'s on the same track (its first piece), or -1.</summary>
        private int backingNeighbour(TypeBeatHitObject hitObject, int index, bool after)
        {
            var words = hitObject.Line.BackingVocals;
            int[] tracks = tracksOf(hitObject);
            int step = after ? 1 : -1;

            for (int i = (after ? BackingVocals.RunEnd(words, index) : BackingVocals.RunStart(words, index)) + step; i >= 0 && i < words.Count; i += step)
            {
                if (!words[i].Joined && tracks[i] == tracks[index])
                    return i;
            }

            return -1;
        }

        /// <summary>
        /// How far backing entry <paramref name="index"/>'s block sits from where a track-0 block sits, in
        /// lane heights. The tracks stack flush, each block's bottom on the top of the one below it, so
        /// track t is t block heights up, and the whole stack (the anchors under track 0 with it) moves
        /// down by the lane's scroll.
        /// </summary>
        private float backingRowOffset(TypeBeatHitObject hitObject, int index) => backingScroll - trackOf(hitObject, index) * backing_block_height;

        /// <summary>Where the anchors' row sits in the lane (its own 0..1): under track 0, moving down with the scroll.</summary>
        private float backingAnchorRowY => backing_anchor_y + backingScroll;

        /// <summary>Whether a span of the lane (its own 0..1, top and bottom) lies wholly outside it: out of sight in the masked lane, so not drawn at all.</summary>
        private static bool outOfLane(float top, float bottom) => bottom <= 0 || top >= 1;

        private void updateBackingTracks()
        {
            int count = 1;

            for (int i = 0; i < displayed.Count; i++)
            {
                int[] tracks = tracksOf(displayed[i].hitObject);

                for (int j = 0; j < tracks.Length; j++)
                    count = Math.Max(count, tracks[j] + 1);
            }

            backingTrackCount = count;

            // Follow the selected word to its track when the selection (or its track) changes.
            var active = state.ActiveLine.Value;
            int index = state.BackingTrackSelected ? state.SelectedBackingIndex.Value : -1;
            int track = active != null && index >= 0 && index < active.Line.BackingVocals.Count ? trackOf(active, index) : -1;

            if (backingFollowed.Line != active || backingFollowed.Index != index || backingFollowed.Track != track)
            {
                backingFollowed = (active, index, track);

                // Only as far as it takes to bring the word's block wholly into the lane.
                if (track >= 0)
                {
                    float up = track * backing_block_height;
                    backingScrollTarget = Math.Clamp(backingScrollTarget, up - backing_block_top, up + 1 - backing_block_top - backing_block_height);
                }
            }

            backingScrollTarget = Math.Clamp(backingScrollTarget, 0, backingMaxScroll);
            backingScroll = (float)Interpolation.DampContinuously(backingScroll, backingScrollTarget, 40, Time.Elapsed);

            if (Math.Abs(backingScroll - backingScrollTarget) < 0.001f)
                backingScroll = backingScrollTarget;

            backingScrollbar.UpdateLayout(backingMaxScroll, backingScroll);
        }

        /// <summary>
        /// The wheel over the strip while the backing track is selected and holds more than one track
        /// scrolls the lane smoothly through them instead of zooming (backlog 460): up for the tracks
        /// above. Ctrl+wheel, and the wheel with the main track selected or only one backing track, zoom
        /// as before.
        /// </summary>
        private bool scrollBackingTracks(ScrollEvent e)
        {
            if (!state.BackingTrackSelected || backingTrackCount <= 1 || e.ControlPressed || e.SuperPressed)
                return false;

            backingScrollTarget = Math.Clamp(backingScrollTarget + e.ScrollDelta.Y * backing_scroll_per_notch, 0, backingMaxScroll);
            return true;
        }

        private void updateBackingVocalLayout()
        {
            updateBackingTracks();

            for (int i = 0; i < backingBlocks.Count; i++)
                backingBlocks[i].UpdateLayout(this);

            for (int i = 0; i < backingDividers.Count; i++)
                backingDividers[i].UpdateLayout(this);

            for (int i = 0; i < backingJoins.Count; i++)
                backingJoins[i].UpdateLayout(this);

            for (int i = 0; i < backingAnchors.Count; i++)
                backingAnchors[i].UpdateLayout(this);

            for (int i = 0; i < backingLineBounds.Count; i++)
                backingLineBounds[i].UpdateLayout(this);

            float laneHeight = backingConnectorLayer.DrawHeight;

            for (int i = 0; i < backingConnectors.Count; i++)
                backingConnectors[i].UpdateLayout(this, laneHeight);
        }

        /// <summary>
        /// Dims whichever track the word actions are not addressing (backlog 445). Still clickable:
        /// a press in the dimmed track is what picks it.
        /// </summary>
        private void updateTrackDim()
        {
            bool backing = state.BackingTrackSelected;
            float main = backing ? UNSELECTED_TRACK_ALPHA : 1;
            float lane = backing ? 1 : UNSELECTED_TRACK_ALPHA;

            mainBlockTrack.Alpha = mainHandleTrack.Alpha = main;
            backingBlockLane.Alpha = backingAnchorLane.Alpha = lane;

            // A drag offering its words to the other track lights that one instead (LyricTimeline.TrackTransfer.cs),
            // leaving the blocks' own dimming to the selection.
            bool lit = trackDropTarget is LyricTrack target ? target == LyricTrack.Backing : backing;

            shade(backingTrackShade, selected: lit);
            shade(mainTrackShade, selected: !lit);

            static void shade(Box box, bool selected)
            {
                box.Colour = selected ? TypeBeatStyle.TypedChar : TypeBeatStyle.Background;
                box.Alpha = selected ? selected_track_light : unselected_track_shade;
            }
        }

        /// <summary>Picks the track a click on empty strip space landed in: the backing lane at the top, the main track below it.</summary>
        private void selectTrackAt(Vector2 screenSpacePosition)
        {
            if (trackAt(screenSpacePosition) == LyricTrack.Backing)
                state.SelectBackingTrack();
            else
                state.SelectMainTrack();
        }

        /// <summary>Selects typed word <paramref name="index"/> of <paramref name="hitObject"/>'s line, making that line active first when it is not.</summary>
        private void selectWord(TypeBeatHitObject hitObject, int index)
        {
            state.DropSection();

            if (state.ActiveLine.Value != hitObject)
                state.SelectLineAtWord(hitObject, index);
            else
                state.SelectUnit(index);
        }

        /// <summary>Selects backing word <paramref name="index"/> of <paramref name="hitObject"/>'s line, making that line active first when it is not.</summary>
        private void selectBackingWord(TypeBeatHitObject hitObject, int index)
        {
            state.DropSection();

            if (index < hitObject.Line.BackingVocals.Count)
                index = BackingVocals.RunStart(hitObject.Line.BackingVocals, index);

            if (state.ActiveLine.Value != hitObject)
                state.SelectLineAtBackingWord(hitObject, index);
            else
                state.SelectBackingWord(index);
        }

        /// <summary>How opaque the strip draws the main track's word blocks right now (test support).</summary>
        internal float MainTrackAlpha => mainBlockTrack.Alpha;

        /// <summary>Whether the strip lights the backing lane (rather than shading it) right now (test support).</summary>
        internal bool BackingLaneLit => backingTrackShade.Alpha == selected_track_light && mainTrackShade.Alpha == unselected_track_shade;

        /// <summary>How opaque the strip draws the backing lane right now (test support).</summary>
        internal float BackingLaneAlpha => backingBlockLane.Alpha;

        /// <summary>A backing word's block on screen: its left edge and width, never narrower than a sliver.</summary>
        private (float X, float Width) backingBlockSpan(BackingVocal word) => backingBlockSpan(word.StartTime, word.EndTime);

        private (float X, float Width) backingBlockSpan(double start, double end)
        {
            float x = PositionOf(start);
            return (x, Math.Max(4, PositionOf(end) - x));
        }

        /// <summary>
        /// Where backing word <paramref name="index"/>'s anchor sits on screen: its fraction of the way
        /// across the line's band. An unplaced word spreads across the line's measured lyric width (the
        /// hollow rings, backlog 509), the whole band until the line has been measured.
        /// </summary>
        private float backingAnchorX(TypeBeatHitObject hitObject, int index)
        {
            double share = BackingLineEdges(hitObject) is { } edges ? edges.End - edges.Start : 1;
            return backingFractionX(hitObject.Line, BackingVocals.StageAnchorOf(hitObject.Line.BackingVocals, index, share));
        }

        /// <summary>Word <paramref name="index"/>'s block on <paramref name="hitObject"/>'s line, in the main track (test support).</summary>
        internal Drawable WordBlockOf(TypeBeatHitObject hitObject, int index) => blocks.Single(b => b.HitObject == hitObject && b.Index == index);

        /// <summary>The line boundaries the strip is drawing, one per line (test support).</summary>
        internal IReadOnlyList<Drawable> BoundaryHandles => boundaryHandles;

        /// <summary>How many backing word blocks the strip holds for <paramref name="hitObject"/>, on whichever track (test support).</summary>
        internal int BackingBlockCount(TypeBeatHitObject hitObject) => backingBlocks.Count(b => b.HitObject == hitObject && b.HasWord && !b.IsLaterPiece);

        /// <summary>How many tracks the backing lane holds right now (test support).</summary>
        internal int BackingTrackCount => backingTrackCount;

        /// <summary>Where the backing lane is scrolling to, in lane heights (test support).</summary>
        internal float BackingScrollTarget => backingScrollTarget;

        /// <summary>The furthest the backing lane scrolls, in lane heights (test support).</summary>
        internal float BackingMaxScroll => backingMaxScroll;

        /// <summary>The track backing entry <paramref name="index"/> of <paramref name="hitObject"/>'s line is drawn on (test support).</summary>
        internal int BackingTrackOf(TypeBeatHitObject hitObject, int index) => trackOf(hitObject, index);

        /// <summary>Backing word <paramref name="index"/>'s block on <paramref name="hitObject"/>'s line (test support).</summary>
        internal Drawable BackingBlockOf(TypeBeatHitObject hitObject, int index) => backingBlocks.Single(b => b.HitObject == hitObject && b.Index == index);

        /// <summary>The Ctrl+click target between backing word <paramref name="index"/> and the next one on its track (test support).</summary>
        internal Drawable BackingJoinOf(TypeBeatHitObject hitObject, int index) => backingJoins.Single(j => j.HitObject == hitObject && j.Index == index);

        /// <summary>The divider in front of piece <paramref name="index"/> of <paramref name="hitObject"/>'s line (test support).</summary>
        internal Drawable BackingDividerOf(TypeBeatHitObject hitObject, int index) => backingDividers.Single(d => d.HitObject == hitObject && d.Index == index);

        /// <summary>Backing word <paramref name="index"/>'s anchor on <paramref name="hitObject"/>'s line (test support).</summary>
        internal Drawable BackingAnchorOf(TypeBeatHitObject hitObject, int index) => backingAnchors.Single(a => a.HitObject == hitObject && a.Index == index);

        /// <summary>
        /// The two ends of backing word <paramref name="index"/>'s dotted line in screen space, the
        /// block end first (test support): where the line really is drawn, read off its own transform.
        /// </summary>
        internal (Vector2 Block, Vector2 Anchor) BackingConnectorEnds(TypeBeatHitObject hitObject, int index)
            => backingConnectors.Single(c => c.HitObject == hitObject && c.Index == index).ScreenSpaceEnds;

        /// <summary>
        /// A backing word: a block placed by when it is sung. The body moves it (keeping its length) and
        /// the edges resize it, both clamped by <see cref="TypeBeatEditorOperations.SetBackingVocalTiming"/>;
        /// a click makes its line the active one, and a double click seeks there, as on a word block.
        /// </summary>
        private partial class BackingBlock : CompositeDrawable
        {
            // The word block's edge zone: fixed pixels, never more than 40% of a thin block.
            private const float edge_px = 7;

            /// <summary>How filled in a block is, and one that is selected.</summary>
            internal const float PLAIN_ALPHA = 0.16f;

            internal const float SELECTED_ALPHA = 0.4f;

            private enum Grab { Move, ResizeStart, ResizeEnd }

            private readonly LyricTimeline strip;
            private readonly Box body;
            private readonly TruncatingSpriteText label;

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            private Grab grab;
            private double grabStart, grabEnd, grabTime;

            // The dragged word's index right now: a drag past another word reorders them (backlog 460),
            // and the word is followed by where it went rather than by this slot's own index.
            private int dragIndex;

            // The map and the word's index at the drag's start, restored before every step so the release alone decides (backlog 466).
            private DragBaseline? baseline;
            private int dragStartIndex;

            // This slot started the drag in progress. It stays present for the whole gesture, even when
            // the word it now holds sits on a track out of sight (the masked lane clips it anyway), so
            // nothing can cut the drag's events off.
            private bool dragSource;

            // A group drag (a block in a multi-selection): every selected word, or the same edge of each, moves by the
            // same distance from where the drag found them (the line's words then, and their indices in it).
            private BackingVocal[] groupOriginal = Array.Empty<BackingVocal>();
            private int[] groupIndices = Array.Empty<int>();

            // The word touching the grabbed edge, which a Shift drag moves with it, or -1.
            private int sharedWith = -1;
            private string? lastFontFamily;

            public TypeBeatHitObject HitObject { get; }
            public int Index { get; }

            /// <summary>Whether this draws a later piece of a subdivided word: only its letters show, and the word's block takes the input.</summary>
            public bool IsLaterPiece { get; private set; }

            /// <summary>Whether this slot has a word to draw, on whichever track (an edit may have dropped it until the next rebuild).</summary>
            public bool HasWord { get; private set; }

            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => !IsLaterPiece && base.ReceivePositionalInputAt(screenSpacePos);

            public BackingBlock(LyricTimeline strip, TypeBeatHitObject hitObject, int index)
            {
                this.strip = strip;
                HitObject = hitObject;
                Index = index;

                RelativePositionAxes = Axes.Y;
                RelativeSizeAxes = Axes.Y;
                Y = backing_block_top;
                Height = backing_block_height;
                Masking = true;
                CornerRadius = 4;
                BorderThickness = 1.5f;

                InternalChildren = new Drawable[]
                {
                    // A lighter, hollower block than a sung word's: a voice behind the lyric.
                    body = new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.TypedChar, Alpha = PLAIN_ALPHA },
                    label = new TruncatingSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.Centre,
                        Font = TypeBeatStyle.Lyric(13),
                        Colour = TypeBeatStyle.TypedChar,
                    },
                };
            }

            /// <summary>The word this block draws, or null once an edit has dropped it (until the next rebuild).</summary>
            private BackingVocal? word => Index < HitObject.Line.BackingVocals.Count ? HitObject.Line.BackingVocals[Index] : null;

            public void UpdateLayout(LyricTimeline parent)
            {
                var entry = word;
                HasWord = entry.HasValue && !state.HiddenByTapScope(HitObject);
                float offset = parent.backingRowOffset(HitObject, Index);

                float top = backing_block_top + offset;

                if (entry is not BackingVocal current || !HasWord || (outOfLane(top, top + backing_block_height) && !dragSource))
                {
                    Alpha = 0;
                    return;
                }

                bool active = state.ActiveLine.Value == HitObject;
                Alpha = active ? 1 : 0.55f;
                Y = top;

                // The block spans the whole word, and the label its own piece: the same for a word in one piece.
                var words = HitObject.Line.BackingVocals;
                var (x, width) = parent.backingBlockSpan(current);
                IsLaterPiece = current.Joined;
                X = x;
                Width = IsLaterPiece ? width : parent.backingBlockSpan(current.StartTime, words[BackingVocals.RunEnd(words, Index)].EndTime).Width;

                if (!string.Equals(lastFontFamily, parent.lyricFontFamily, StringComparison.Ordinal))
                {
                    label.Font = TypeBeatStyle.Lyric(13, parent.lyricFontFamily);
                    lastFontFamily = parent.lyricFontFamily;
                }

                label.Text = current.Text;
                label.X = width / 2;
                label.MaxWidth = Math.Max(1, width - 6);
                label.Alpha = width < 14 ? 0 : 1;

                if (IsLaterPiece)
                {
                    BorderThickness = 0;
                    body.Alpha = 0;
                    return;
                }

                BorderThickness = 1.5f;

                bool selected = active && state.BackingTrackSelected && state.SelectedBackingIndices.Contains(Index);
                bool dragging = parent.draggedBacking.Line == HitObject && parent.draggedBacking.Index == Index;

                BorderColour = selected || dragging || IsHovered ? TypeBeatStyle.Caret : TypeBeatStyle.TypedChar.Opacity(active ? 0.7f : 0.45f);
                body.Colour = selected ? TypeBeatStyle.Caret : TypeBeatStyle.TypedChar;
                body.Alpha = selected ? SELECTED_ALPHA : dragging ? 0.3f : PLAIN_ALPHA;
            }

            private Grab grabAt(float localX)
            {
                float zone = Math.Min(edge_px, DrawWidth * 0.4f);

                if (localX <= zone)
                    return Grab.ResizeStart;
                if (localX >= DrawWidth - zone)
                    return Grab.ResizeEnd;

                return Grab.Move;
            }

            /// <summary>Whether a press at this point grabs one of this block's edges (see <see cref="resizeHandleAt"/>).</summary>
            public bool ResizesAt(Vector2 screenSpacePos)
                => strip.takesInputAt(this, screenSpacePos) && grabAt(ToLocalSpace(screenSpacePos).X) != Grab.Move;

            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                strip.SetEdgeHovered(grabAt(ToLocalSpace(e.ScreenSpaceMousePosition).X) != Grab.Move);
                return false;
            }

            protected override void OnHoverLost(HoverLostEvent e) => strip.SetEdgeHovered(false);

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (!ownsPress(e))
                    return false;

                grab = grabAt(ToLocalSpace(e.ScreenSpaceMousePosition).X);
                return true;
            }

            protected override bool OnClick(ClickEvent e)
            {
                state.DropSection();

                // The word blocks' own selection gestures: Ctrl toggles a block in or out, Shift
                // selects the run from the primary one, a plain click selects just this one. A block
                // on another line selects that line first, and this word with it.
                if (state.ActiveLine.Value == HitObject && state.BackingTrackSelected && (e.ControlPressed || e.SuperPressed))
                {
                    // Select all and Shift take in a subdivided word's later pieces too, and any piece left counts as the word.
                    var words = HitObject.Line.BackingVocals;

                    for (int i = Index + 1; Index < words.Count && i <= BackingVocals.RunEnd(words, Index); i++)
                        state.SelectedBackingIndices.Remove(i);

                    state.ToggleBackingWord(Index);
                }
                else if (state.ActiveLine.Value == HitObject && state.BackingTrackSelected && e.ShiftPressed && state.SelectedBackingIndex.Value >= 0)
                    state.SelectBackingRange(state.SelectedBackingIndex.Value, Index);
                else
                    strip.selectBackingWord(HitObject, Index);

                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                if (word is not BackingVocal current)
                    return false;

                var words = HitObject.Line.BackingVocals;
                dragIndex = BackingVocals.RunStart(words, Index);
                grabStart = current.StartTime;
                grabEnd = words[BackingVocals.RunEnd(words, Index)].EndTime;
                grabTime = strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMouseDownPosition).X);

                // A block in a multi-selection drags the whole selection; anything else collapses the
                // selection to this block, as a word block does.
                var selected = BackingVocals.ExpandRuns(words, state.SelectedBackingInOrder(words.Count));
                bool group = state.ActiveLine.Value == HitObject && state.BackingTrackSelected
                             && selected.Count(i => !words[i].Joined) > 1 && selected.Contains(Index);

                if (group)
                {
                    state.DropSection();
                    groupOriginal = words.ToArray();
                    groupIndices = selected;
                }
                else
                {
                    groupOriginal = Array.Empty<BackingVocal>();
                    groupIndices = Array.Empty<int>();
                    strip.selectBackingWord(HitObject, Index);
                }

                sharedWith = !group && e.ShiftPressed ? touchingAt(grab, words) : -1;

                strip.draggedBacking = (HitObject, dragIndex);
                dragSource = true;
                state.BeginInteraction();
                editorBeatmap.BeginChange();
                baseline = DragBaseline.Capture(editorBeatmap);
                dragStartIndex = dragIndex;
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                // From the map as the drag found it (backlog 466), with the word back at its own index.
                baseline?.Restore();
                dragIndex = dragStartIndex;

                // Over the main track the words are offered to it (LyricTimeline.TrackTransfer.cs): they
                // stay where the drag found them, the selection with them, until the release decides.
                if (dropsOnMain(e.ScreenSpaceMousePosition))
                {
                    strip.trackDropTarget = LyricTrack.Main;
                    strip.draggedBacking = (HitObject, dragStartIndex);

                    if (state.ActiveLine.Value == HitObject)
                        state.SetBackingSelection(groupIndices.Length > 0 ? groupIndices : new[] { dragStartIndex }, dragStartIndex);
                    else
                        state.SelectLineAtBackingWord(HitObject, dragStartIndex);

                    return;
                }

                strip.trackDropTarget = null;

                double cursorTime = strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMousePosition).X);

                // An edge is a boundary, snapped or magneted like a word edge; a move snaps its
                // start by the dragged distance, keeping the length (as a word block's body does).
                double edgeTime = strip.timingSettings.SnapToGrid.Value ? strip.SnapToGrid(cursorTime) : strip.MagnetToCaret(cursorTime);

                if (groupIndices.Length > 0)
                {
                    dragGroup(cursorTime);
                    return;
                }

                if (sharedWith >= 0)
                {
                    bool end = grab == Grab.ResizeEnd;
                    var at = TypeBeatEditorOperations.SetSharedBackingBoundary(editorBeatmap, HitObject, end ? dragIndex : sharedWith, end ? sharedWith : dragIndex, edgeTime);
                    follow(end ? at.Left : at.Right);
                    return;
                }

                switch (grab)
                {
                    case Grab.ResizeStart:
                        follow(TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, HitObject, dragIndex, edgeTime, grabEnd));
                        break;

                    case Grab.ResizeEnd:
                        follow(TypeBeatEditorOperations.SetBackingVocalTiming(editorBeatmap, HitObject, dragIndex, grabStart, edgeTime));
                        break;

                    default:
                        follow(TypeBeatEditorOperations.MoveBackingVocal(editorBeatmap, HitObject, dragIndex, strip.SnapToGrid(grabStart + cursorTime - grabTime)));
                        break;
                }
            }

            /// <summary>One step of a group drag: the first word (or its grabbed edge) snaps, and the rest follow by the same distance.</summary>
            private void dragGroup(double cursorTime)
            {
                bool end = grab == Grab.ResizeEnd;
                double first = end ? groupOriginal[BackingVocals.RunEnd(groupOriginal, groupIndices[0])].EndTime : groupOriginal[groupIndices[0]].StartTime;
                double delta = strip.SnapToGrid(first + cursorTime - grabTime) - first;
                int[] at = grab == Grab.Move
                    ? TypeBeatEditorOperations.MoveBackingVocals(editorBeatmap, HitObject, groupOriginal, groupIndices, delta)
                    : TypeBeatEditorOperations.ResizeBackingVocals(editorBeatmap, HitObject, groupOriginal, groupIndices, delta, end);
                int mine = Array.IndexOf(groupIndices, Index);

                if (at.Length != groupIndices.Length || mine < 0)
                    return;

                dragIndex = at[mine];
                strip.draggedBacking = (HitObject, dragIndex);

                if (state.ActiveLine.Value == HitObject)
                    state.SetBackingSelection(at, dragIndex);
            }

            /// <summary>The word on this one's track that ends or starts exactly at the grabbed edge, or -1.</summary>
            private int touchingAt(Grab edge, IReadOnlyList<BackingVocal> words)
            {
                if (edge == Grab.Move)
                    return -1;

                int beside = strip.backingNeighbour(HitObject, Index, after: edge == Grab.ResizeEnd);

                if (beside < 0)
                    return -1;

                bool touches = edge == Grab.ResizeEnd ? words[beside].StartTime == grabEnd : words[BackingVocals.RunEnd(words, beside)].EndTime == grabStart;
                return touches ? beside : -1;
            }

            /// <summary>Keeps the drag, the lit block and the selection on the dragged word wherever a reorder put it.</summary>
            private void follow(int index)
            {
                dragIndex = index;
                strip.draggedBacking = (HitObject, index);

                // Another line becomes the active one only when the drag ends, and takes the word waiting for it then.
                if (state.ActiveLine.Value != HitObject)
                    state.SelectLineAtBackingWord(HitObject, index);
                else if (state.SelectedBackingIndex.Value != index)
                    state.SelectBackingWord(index);
            }

            /// <summary>Whether a release here would move the dragged words onto the main track: a body drag, over it.</summary>
            private bool dropsOnMain(Vector2 screenSpacePosition) => grab == Grab.Move && strip.trackAt(screenSpacePosition) == LyricTrack.Main;

            protected override void OnDragEnd(DragEndEvent e)
            {
                // Inside the drag's transaction, from the map as the drag found it, so the drop is the gesture's one undo step.
                if (baseline != null && dropsOnMain(e.ScreenSpaceMousePosition))
                {
                    baseline.Restore();
                    strip.dropOnMain(HitObject, groupIndices.Length > 0 ? groupIndices : new[] { dragStartIndex });
                }

                strip.trackDropTarget = null;
                dragSource = false;
                strip.draggedBacking = (null, -1);
                baseline = null;
                editorBeatmap.EndChange();
                state.EndInteraction();
            }
        }

        /// <summary>
        /// <see cref="WordJoinTarget"/> for the backing track: Ctrl+click between a word and the next one on its track joins
        /// the two. Hidden for an entry that is a later piece of a word, as a <see cref="BackingDivider"/> is for a first one.
        /// </summary>
        private partial class BackingJoinTarget : CompositeDrawable, IHasTooltip
        {
            private readonly LyricTimeline strip;

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public TypeBeatHitObject HitObject { get; }
            public int Index { get; }

            public LocalisableString TooltipText => WordJoinTarget.TOOLTIP;

            public BackingJoinTarget(LyricTimeline strip, TypeBeatHitObject hitObject, int index)
            {
                this.strip = strip;
                HitObject = hitObject;
                Index = index;

                RelativePositionAxes = Axes.Y;
                RelativeSizeAxes = Axes.Y;
                Height = backing_block_height;
            }

            public void UpdateLayout(LyricTimeline parent)
            {
                var words = HitObject.Line.BackingVocals;
                float top = backing_block_top + parent.backingRowOffset(HitObject, Index);
                int next = Index < words.Count && !words[Index].Joined ? parent.backingNeighbour(HitObject, Index, after: true) : -1;

                if (next < 0 || state.HiddenByTapScope(HitObject) || outOfLane(top, top + backing_block_height))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;
                Y = top;

                // As between typed words: a touching edge still gets eight pixels, a real gap its own room alone.
                float start = parent.PositionOf(words[BackingVocals.RunEnd(words, Index)].EndTime);
                float end = parent.PositionOf(words[next].StartTime);
                Width = Math.Max(8, end - start);
                X = (start + end - Width) / 2;
            }

            protected override bool OnClick(ClickEvent e)
            {
                if (!e.ControlPressed && !e.SuperPressed)
                    return false;

                if (state.RefuseDuringTapPass())
                    return true;

                int merged = TypeBeatEditorOperations.MergeBackingVocals(editorBeatmap, HitObject, Index, strip.backingNeighbour(HitObject, Index, after: true));

                if (merged >= 0)
                    strip.selectBackingWord(HitObject, merged);

                return true;
            }
        }

        /// <summary>
        /// The dotted line in a subdivided backing word's block, in front of piece <see cref="Index"/>
        /// (backlog 452): dragging it re-times when that piece pops up, and double-clicking takes it back
        /// out. The word strip's <see cref="SyllableHandle"/> idiom: a wide invisible grab zone around a
        /// thin dotted line. Hidden for an entry that starts a word, so it needs no rebuild when a word
        /// is cut or joined with the entry count unchanged.
        /// </summary>
        private partial class BackingDivider : CompositeDrawable
        {
            private readonly LyricTimeline strip;

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public TypeBeatHitObject HitObject { get; }
            public int Index { get; }

            public BackingDivider(LyricTimeline strip, TypeBeatHitObject hitObject, int index)
            {
                this.strip = strip;
                HitObject = hitObject;
                Index = index;

                RelativePositionAxes = Axes.Y;
                RelativeSizeAxes = Axes.Y;
                Y = backing_block_top;
                Height = backing_block_height;
                Origin = Anchor.TopCentre;
                Width = 16;

                var dashes = new FillFlowContainer
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0, 2),
                };

                for (int i = 0; i < 12; i++)
                    dashes.Add(new Box { RelativeSizeAxes = Axes.X, Height = 3 });

                InternalChild = new Container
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

            public override bool HandlePositionalInput => true;

            public void UpdateLayout(LyricTimeline parent)
            {
                var words = HitObject.Line.BackingVocals;

                float offset = parent.backingRowOffset(HitObject, Index);

                if (Index >= words.Count || !words[Index].Joined || state.HiddenByTapScope(HitObject)
                    || outOfLane(backing_block_top + offset, backing_block_top + backing_block_height + offset))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = state.ActiveLine.Value == HitObject ? 1 : 0.55f;
                X = parent.PositionOf(words[Index].StartTime);
                Y = backing_block_top + offset;
            }

            // Handled, or the block under the divider takes the resize cursor away again (see PauseEdgeHandle).
            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                strip.SetEdgeHovered(true);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e) => strip.SetEdgeHovered(false);

            protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e);

            protected override bool OnClick(ClickEvent e)
            {
                strip.selectBackingWord(HitObject, Index);
                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return true;

                TypeBeatEditorOperations.RemoveBackingSubdivision(editorBeatmap, HitObject, Index);
                strip.selectBackingWord(HitObject, Math.Max(0, Index - 1));
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                strip.selectBackingWord(HitObject, Index);
                strip.SetEdgeDragging(true);
                state.BeginInteraction();
                editorBeatmap.BeginChange();
                return true;
            }

            protected override void OnDrag(DragEvent e)
                => TypeBeatEditorOperations.SetBackingSubdivision(editorBeatmap, HitObject, Index, strip.SnapToGrid(strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMousePosition).X)));

            protected override void OnDragEnd(DragEndEvent e)
            {
                strip.SetEdgeDragging(false);
                editorBeatmap.EndChange();
                state.EndInteraction();
            }
        }

        /// <summary>
        /// Where a backing word pops up: a dot below its block, dragged sideways across its line's band.
        /// Hollow while it sits on its default place, filled once the mapper has put it somewhere, and
        /// double-clicking it puts it back. While it is dragged, gameplay at the moment the word pops up
        /// takes the editor's place (<see cref="BackingVocalPreview"/>), showing the word move with it.
        /// </summary>
        private partial class BackingAnchor : CompositeDrawable
        {
            private const float dot_size = backing_anchor_radius * 2;

            // The grab zone around the dot, as wide as the other handles' on this strip.
            private const float grab_size = 16;

            private readonly LyricTimeline strip;
            private readonly Circle dot;
            private readonly Circle ring;

            [Resolved]
            private EditorBeatmap editorBeatmap { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            private bool dragging;

            // The line's band and the grab, on screen as they were when the drag began: the strip grows and fades away
            // behind the preview, so a drag carries on against where it was.
            private float bandLeft;
            private float bandWidth;
            private float grabOffset;

            public TypeBeatHitObject HitObject { get; }
            public int Index { get; }

            public BackingAnchor(LyricTimeline strip, TypeBeatHitObject hitObject, int index)
            {
                this.strip = strip;
                HitObject = hitObject;
                Index = index;

                RelativePositionAxes = Axes.Y;
                Y = backing_anchor_y;
                Origin = Anchor.Centre;
                Size = new Vector2(grab_size);

                InternalChildren = new Drawable[]
                {
                    ring = new Circle
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Size = new Vector2(dot_size),
                        Colour = TypeBeatStyle.TypedChar,
                    },
                    // The fill: the background colour, so the dot reads as a ring.
                    dot = new Circle
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Size = new Vector2(dot_size - 4),
                        Colour = TypeBeatStyle.Background,
                    },
                };
            }

            public override bool HandlePositionalInput => true;

            public void UpdateLayout(LyricTimeline parent)
            {
                var words = HitObject.Line.BackingVocals;

                // Every anchor sits in the one row under track 0, whichever track its word is on (an
                // anchor says where across the line, which no track changes), and scrolls with it.
                float y = parent.backingAnchorRowY;

                if (Index >= words.Count || state.HiddenByTapScope(HitObject) || (y >= 1 && !dragging))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = state.ActiveLine.Value == HitObject ? 1 : 0.55f;
                X = parent.backingAnchorX(HitObject, Index);
                Y = y;

                // Hovered or dragged, the ring turns the caret's yellow and grows a little, keeping its
                // dark centre; otherwise it is the plain white ring. Placing it changes nothing (it used
                // to turn solid blue, which read as a selection; backlog 477).
                bool hot = dragging || IsHovered;
                ring.Colour = hot ? TypeBeatStyle.Caret : TypeBeatStyle.TypedChar;
                ring.Size = new Vector2(hot ? dot_size + 2 : dot_size);
            }

            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                strip.SetEdgeHovered(true);
                return false;
            }

            protected override void OnHoverLost(HoverLostEvent e) => strip.SetEdgeHovered(false);

            // The anchor owns the press, so neither the band nor the strip sees the gesture; claiming
            // the click is what makes the double click reachable (see BoundaryHandle).
            protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e);

            protected override bool OnClick(ClickEvent e)
            {
                strip.selectBackingWord(HitObject, Index);
                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return true;

                TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, HitObject, Index, null);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                if (Index >= HitObject.Line.BackingVocals.Count)
                    return false;

                strip.selectBackingWord(HitObject, Index);

                // Grabbed off-centre, the dot keeps that offset rather than jumping to the cursor.
                float screenX(float x) => strip.ToScreenSpace(new Vector2(x, 0)).X;

                bandLeft = screenX(strip.PositionOf(HitObject.Line.StartTime));
                bandWidth = screenX(strip.PositionOf(HitObject.Line.EndTime)) - bandLeft;
                grabOffset = e.ScreenSpaceMouseDownPosition.X - screenX(strip.backingAnchorX(HitObject, Index));

                dragging = true;
                // The resize cursor stays up for the whole drag, as it does for every other edge.
                strip.SetEdgeDragging(true);
                state.BeginInteraction();
                editorBeatmap.BeginChange();
                strip.beginBackingPreview(editorBeatmap, HitObject, Index);
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                if (bandWidth > 0)
                    TypeBeatEditorOperations.SetBackingVocalAnchor(editorBeatmap, HitObject, Index, Math.Clamp((e.ScreenSpaceMousePosition.X - grabOffset - bandLeft) / bandWidth, 0, 1));
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                strip.endBackingPreview();
                dragging = false;
                strip.SetEdgeDragging(false);
                editorBeatmap.EndChange();
                state.EndInteraction();
            }
        }

        /// <summary>
        /// Where the lane is scrolled among its tracks (backlog 460), drawn only while there is more
        /// than one: a thin rail down its right edge whose thumb is the lane's share of the stacked
        /// tracks, at the bottom while track 0 sits in its place. Takes no input.
        /// </summary>
        private partial class BackingTrackScrollbar : CompositeDrawable
        {
            private readonly Box thumb;

            public override bool HandlePositionalInput => false;

            public BackingTrackScrollbar()
            {
                Anchor = Anchor.TopRight;
                Origin = Anchor.TopRight;
                RelativeSizeAxes = Axes.Y;
                Width = 3;
                X = -2;
                Alpha = 0;

                InternalChildren = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.TypedChar, Alpha = 0.12f },
                    thumb = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        RelativePositionAxes = Axes.Y,
                        Colour = TypeBeatStyle.TypedChar,
                        Alpha = 0.6f,
                    },
                };
            }

            /// <param name="maxScroll">How far the lane scrolls, in lane heights (0: one track, nothing to scroll).</param>
            /// <param name="scroll">How far it is scrolled now.</param>
            public void UpdateLayout(float maxScroll, float scroll)
            {
                Alpha = maxScroll > 0 ? 1 : 0;

                if (maxScroll <= 0)
                    return;

                thumb.Height = 1 / (1 + maxScroll);
                thumb.Y = (maxScroll - scroll) / (1 + maxScroll);
            }
        }

        /// <summary>
        /// The dotted line from a backing word's anchor up to the centre of its block's bottom edge: one
        /// rotated, masked row of dashes, so moving either end costs a transform, and dashes are only
        /// ever added (when the line grows past the ones it has), never per frame.
        /// </summary>
        private partial class BackingConnector : CompositeDrawable
        {
            private const float dash = 3;
            private const float gap = 3;

            private int dashCount;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public TypeBeatHitObject HitObject { get; }
            public int Index { get; }

            public BackingConnector(TypeBeatHitObject hitObject, int index)
            {
                HitObject = hitObject;
                Index = index;

                Origin = Anchor.CentreLeft;
                Height = 1.5f;
                Masking = true;
                Colour = TypeBeatStyle.TypedChar;
            }

            /// <summary>Where the line starts (the block's bottom-centre) and ends (the anchor's top), in screen space.</summary>
            public (Vector2 Block, Vector2 Anchor) ScreenSpaceEnds
                => (ToScreenSpace(new Vector2(0, DrawHeight / 2)), ToScreenSpace(new Vector2(DrawWidth, DrawHeight / 2)));

            public void UpdateLayout(LyricTimeline parent, float laneHeight)
            {
                var words = HitObject.Line.BackingVocals;

                float offset = parent.backingRowOffset(HitObject, Index);

                // From the block, on whichever track, down to the anchor in the shared row under track 0.
                float blockBottom = backing_block_top + backing_block_height + offset;
                float anchorY = parent.backingAnchorRowY;

                if (Index >= words.Count || state.HiddenByTapScope(HitObject) || outOfLane(blockBottom - backing_block_height, anchorY))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = state.ActiveLine.Value == HitObject ? 0.6f : 0.3f;

                var (x, width) = parent.backingBlockSpan(words[Index]);
                var from = new Vector2(x + width / 2, blockBottom * laneHeight);
                var to = new Vector2(parent.backingAnchorX(HitObject, Index), anchorY * laneHeight - backing_anchor_radius);
                var delta = to - from;
                float length = delta.Length;

                Position = from;
                Width = length;
                Rotation = MathF.Atan2(delta.Y, delta.X) * 180 / MathF.PI;

                while (dashCount * (dash + gap) < length)
                {
                    AddInternal(new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = dash,
                        X = dashCount * (dash + gap),
                    });
                    dashCount++;
                }
            }
        }
    }
}
