// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osuTK;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public partial class LyricTimeline
    {
        /// <summary>Where the strip shows a review flag's popover from (test support).</summary>
        internal ReviewPopoverAnchor ReviewPopoverAnchor => reviewLayer.PopoverAnchor;

        /// <summary>The first showing pin or line mark of the flag with <paramref name="key"/>, or null (test support).</summary>
        internal Drawable? ReviewPinFor(long key) => reviewLayer.PinFor(key);

        /// <summary>Every showing pin or line mark of the flag with <paramref name="key"/> (test support).</summary>
        internal IReadOnlyList<Drawable> ReviewPinsFor(long key) => reviewLayer.PinsFor(key).ToArray();

        /// <summary>How many pins and line marks are showing in the window (test support).</summary>
        internal int ReviewPinCount => reviewLayer.ShownPins;

        /// <summary>How many "should be at" ghost lines are showing in the window (test support).</summary>
        internal int ReviewGhostCount => reviewLayer.ShownGhosts;

        /// <summary>The ghost line of the flag that is open, which blinks (test support).</summary>
        internal Drawable ReviewOpenGhost => reviewLayer.OpenGhost;

        /// <summary>The time a drag being placed as a flag is at, or null when none is under way (test support).</summary>
        internal double? ReviewDragTime => reviewLayer.DragTime;

        /// <summary>The top of the main track's word blocks, in screen space (test support).</summary>
        internal float ReviewWordBlocksTop => reviewLayer.ToScreenSpace(new Vector2(0, reviewLayer.WordBlocksTop)).Y;

        /// <summary>Subdivision <paramref name="boundaryIndex"/> of word <paramref name="unitIndex"/> on <paramref name="hitObject"/>'s line (test support).</summary>
        internal Drawable SyllableHandleOf(TypeBeatHitObject hitObject, int unitIndex, int boundaryIndex)
        {
            foreach (var handle in syllableHandles)
            {
                if (handle.HitObject == hitObject && handle.UnitIndex == unitIndex && handle.BoundaryIndex == boundaryIndex)
                    return handle;
            }

            throw new InvalidOperationException("No such subdivision on the strip.");
        }

        /// <summary>
        /// The strip's review layer, on top of everything else in it.
        /// <list type="bullet">
        /// <item>Whenever a review's flags are shown, it draws a flag icon standing on the top of the word blocks for each
        /// flag on the strip: on the flagged edge or subdivision, on the start of a flagged whole word, and on the start
        /// of every line a lines flag covers. Flags on the same spot stack upwards. It also draws a faint ghost line at
        /// each flag's "should be at" time, and while a flag is open its own ghost blinks, so it can be told from its
        /// neighbours'. Clicking a flag opens it. Only the flags take input, so the owner's editing around them is
        /// untouched.</item>
        /// <item>While a review is being placed (the compose screen is read-only), it claims every press on the strip,
        /// so none of the strip's own gestures can change the map. Hover, the resize cursor and the wheel still reach
        /// the strip, since only presses are claimed. A click on a word, a word edge, a subdivision or a line start
        /// picks it to be flagged; a drag from an edge, a subdivision or a line start shows where it was dragged to
        /// and picks it with that time; any other drag pans, and a click elsewhere seeks. As outside review, Shift+drag
        /// on an edge two words share is about both words, and on a subdivision it opens a pause. While the player is
        /// asked whether to flag the same mistake elsewhere, the words asked about are framed, and a click on one leaves
        /// it out or puts it back in instead.</item>
        /// <item>While placing, the player's own too early, too late and subdivision flags can be dragged along their word.
        /// They snap from spot to spot (its start, its subdivisions and its end, those the kind can go on) and never
        /// stop in between. Dropping an unsent flag moves it; dropping a sent one withdraws it and leaves the moved copy
        /// unsent (see <see cref="typebeat.Game.Screens.Edit.Review.EditorReviewSession.MoveSent"/>).</item>
        /// </list>
        /// </summary>
        /// <remarks>
        /// Pins and ghosts are pooled and rebuilt only when the review's flag index is; between rebuilds they only
        /// move. A pin keeps line and word indexes into the ordered lines, never a drawable or hit object, and reads
        /// its time from the lines each frame.
        /// </remarks>
        internal partial class ReviewLayer : CompositeDrawable
        {
            // The top of the main track's word blocks, which sit at 55% of the main track, centred on the strip. The
            // flags stand on it, in the room the backing lane leaves above them.
            private const float pin_y = 0.5f - MAIN_TRACK_HEIGHT * 0.55f / 2;

            // A flag icon, and the room between flags stacked on one spot.
            private const float flag_size = 14;
            private const float stack_spacing = 2;

            // How far into the icon's square the flag's pole is drawn: the icon is moved left by this, so the pole
            // stands on the spot.
            private const float flag_pole_inset = flag_size * 0.06f;

            // How far left of its pole a flag still takes a press.
            private const float pole_grab = 4;

            private const float ghost_width = 2;
            private const float ghost_alpha = 0.4f;
            private const float drag_ghost_alpha = 0.8f;

            // The open flag's ghost blinks: lit, then nearly gone, each for this long, starting lit.
            private const double open_ghost_blink_ms = 400;
            private const float open_ghost_dim_alpha = 0.1f;

            private readonly LyricTimeline strip;

            [Resolved(canBeNull: true)]
            private LyricReviewState? review { get; set; }

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public readonly ReviewPopoverAnchor PopoverAnchor;

            private readonly Container<Box> ghostContainer;
            private readonly Box dragGhost;
            private readonly Box openGhost;
            private readonly Container<Pin> pinContainer;

            private readonly List<Pin> pins = new List<Pin>();
            private readonly List<Box> ghosts = new List<Box>();
            private readonly List<double> ghostTimes = new List<double>();
            private readonly List<long> ghostKeys = new List<long>();

            // The open flag the ghost blinks for, and when it started blinking.
            private long blinkingKey;
            private double blinkStart;

            private int usedPins;
            private int usedGhosts;
            private int builtRevision = -1;

            // The window as the strip laid it out this frame.
            private double windowStart, windowEnd;

            // What the press that started the current gesture landed on.
            private Pick pressed;

            // A drag being placed as a flag: the time the picked thing is at, and where it was dragged to.
            private double dragFrom;
            private double? dragTo;

            // Shift latched at the drag's start, as the strip's own gestures latch it.
            private bool shiftDrag;

            // For a popover opened on something new, the time it hangs from.
            private double? openedAt;

            // For a popover opened on an existing flag, the pin or mark it hangs from.
            private Pin? followed;

            // A flag being dragged along its word: the spots it may take, the one it was on, and the one it is over.
            private Pin? moving;
            private readonly List<Spot> spots = new List<Spot>();
            private int homeSpot;
            private int overSpot;

            public ReviewLayer(LyricTimeline strip)
            {
                this.strip = strip;

                RelativeSizeAxes = Axes.Both;

                InternalChildren = new Drawable[]
                {
                    repeatFrames = new Container<RepeatFrame> { RelativeSizeAxes = Axes.Both },
                    suggestionPanels = new Container<SuggestionPanel> { RelativeSizeAxes = Axes.Both },
                    suggestedLines = new Container<SuggestedMark> { RelativeSizeAxes = Axes.Both },
                    ghostContainer = new Container<Box> { RelativeSizeAxes = Axes.Both },
                    // Over the other ghosts, so a neighbour on the same time cannot cover it.
                    openGhost = new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = ghost_width,
                        Origin = Anchor.TopCentre,
                        Alpha = 0,
                    },
                    dragGhost = new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = ghost_width,
                        Origin = Anchor.TopCentre,
                        Alpha = 0,
                    },
                    pinContainer = new Container<Pin> { RelativeSizeAxes = Axes.Both },
                    // Every popover opens upward, so it never covers the word blocks it is about (see popoverDrop).
                    PopoverAnchor = new ReviewPopoverAnchor { AllowedSides = new[] { Anchor.TopCentre } },
                };
            }

            /// <summary>The top of the main track's word blocks, in this layer's space: the flags stand on it.</summary>
            internal float WordBlocksTop => pin_y * DrawHeight;

            /// <summary>Where a popover on <paramref name="near"/> hangs from: straight above it, at <see cref="popoverDrop"/>.</summary>
            private Vector2 above(Drawable near) => new Vector2(ToLocalSpace(near.ScreenSpaceDrawQuad.Centre).X, popoverDrop());

            /// <summary>
            /// How far below the strip's top a popover hangs from, opening upward from there. Nothing when the room above the
            /// strip holds it. When it does not (the rows above the strip are only so tall), as far down as it has to, into the
            /// strip's band above the word blocks, but never past the blocks' top: a popover that did not fit above its point
            /// would be put over it, blocks and all.
            /// </summary>
            private float popoverDrop()
            {
                if (PopoverAnchor.Popover is not ReviewFlagPopover popover || popover.FindClosestParent<PopoverContainer>() is not PopoverContainer container
                    || container.DrawHeight <= 0 || DrawHeight <= 0)
                    return 0;

                var area = container.ScreenSpaceDrawQuad.AABBFloat;
                var layer = ScreenSpaceDrawQuad.AABBFloat;

                // In screen space: the popover's full height as the container measures it, the room above the strip.
                float needed = popover.FullHeight * area.Height / container.DrawHeight + 1;
                float shortBy = needed - (layer.Top - area.Top);

                return Math.Clamp(shortBy * DrawHeight / layer.Height, 0, WordBlocksTop);
            }

            /// <summary>Whether the map is under review: every press on the strip is the layer's.</summary>
            private bool placing => state.ReadOnly.Value;

            public int ShownPins
            {
                get
                {
                    int shown = 0;

                    for (int i = 0; i < usedPins; i++)
                    {
                        if (pins[i].Alpha > 0)
                            shown++;
                    }

                    return shown;
                }
            }

            public int ShownGhosts
            {
                get
                {
                    int shown = 0;

                    for (int i = 0; i < usedGhosts; i++)
                    {
                        if (ghosts[i].Alpha > 0)
                            shown++;
                    }

                    return openGhostShown ? shown + 1 : shown;
                }
            }

            public double? DragTime => dragTo;

            public Drawable OpenGhost => openGhost;

            private bool openGhostShown;

            public Drawable? PinFor(long key) => shownPin(key);

            /// <summary>Every showing pin or line mark of the flag with <paramref name="key"/>, in the order they were laid out.</summary>
            public IEnumerable<Drawable> PinsFor(long key)
            {
                for (int i = 0; i < usedPins; i++)
                {
                    if (pins[i].Key == key && pins[i].Alpha > 0)
                        yield return pins[i];
                }
            }

            private Pin? shownPin(long key)
            {
                for (int i = 0; i < usedPins; i++)
                {
                    if (pins[i].Key == key && pins[i].Alpha > 0)
                        return pins[i];
                }

                return null;
            }

            /// <summary>
            /// Lays the pins, line marks and ghosts out against the strip's window, after the strip's own layout. Pooled
            /// drawables are reassigned only when the review's flag index changed.
            /// </summary>
            public void UpdateLayout(IReadOnlyList<TypeBeatHitObject> ordered)
            {
                windowStart = strip.windowStart;
                windowEnd = strip.windowStart + strip.windowLength;

                if (review != null)
                {
                    review.Refresh();

                    if (review.Index.Revision != builtRevision)
                    {
                        builtRevision = review.Index.Revision;
                        assign(review.Index.TimelineEntries, review.Index.UnanchoredAndDetached, ordered);
                    }
                }

                updateRepeats();
                updateSuggestion(ordered);

                for (int i = 0; i < usedPins; i++)
                    layOut(pins[i], ordered);

                long openKey = PopoverAnchor.IsOpen && PopoverAnchor.Target is ReviewFlagTarget { IsNew: false } openTarget ? openTarget.Key : 0;

                if (openKey != blinkingKey)
                {
                    blinkingKey = openKey;
                    blinkStart = Time.Current;
                }

                openGhostShown = false;

                for (int i = 0; i < usedGhosts; i++)
                {
                    double time = ghostTimes[i];
                    bool shown = inWindow(time);

                    // The open flag's ghost is drawn blinking, over the rest.
                    if (shown && openKey != 0 && ghostKeys[i] == openKey && !openGhostShown)
                    {
                        openGhostShown = true;
                        openGhost.Colour = ghosts[i].Colour;
                        openGhost.X = strip.PositionOf(time);
                        shown = false;
                    }

                    ghosts[i].Alpha = shown ? ghost_alpha : 0;

                    if (shown)
                        ghosts[i].X = strip.PositionOf(time);
                }

                openGhost.Alpha = openGhostShown ? ((Time.Current - blinkStart) % (open_ghost_blink_ms * 2) < open_ghost_blink_ms ? 1 : open_ghost_dim_alpha) : 0;

                if (dragTo is double to && inWindow(to))
                {
                    dragGhost.Alpha = drag_ghost_alpha;
                    dragGhost.X = strip.PositionOf(to);
                }
                else
                    dragGhost.Alpha = 0;

                followPopover();
            }

            private bool inWindow(double time) => time >= windowStart && time <= windowEnd;

            /// <summary>
            /// Hands the pooled pins and ghosts to <paramref name="entries"/>, hiding the ones left over. A flag in
            /// <paramref name="unplaced"/> has no pin, but a "should be at" time it carries still means a time in the
            /// song, so it keeps its ghost.
            /// </summary>
            private void assign(IReadOnlyList<ReviewFlagEntry> entries, IReadOnlyList<ReviewFlagEntry> unplaced, IReadOnlyList<TypeBeatHitObject> ordered)
            {
                usedPins = 0;
                usedGhosts = 0;

                // The pins go to other flags: a drag under way is dropped where it is, moving nothing.
                if (moving != null)
                {
                    moving.DragTime = null;
                    moving = null;
                }

                for (int e = 0; e < entries.Count; e++)
                {
                    var flag = entries[e].Flag;
                    var anchor = entries[e].Anchor;

                    if (!anchor.IsPlaced)
                        continue;

                    if (ReviewFlags.ScopeOf(flag) == ReviewFlagScope.Lines)
                    {
                        for (int line = anchor.LineIndex; line < anchor.LineIndex + anchor.LineCount; line++)
                            nextPin().Set(flag, PinPlace.LineStart, line, -1, -1);
                    }
                    else
                        nextPin().Set(flag, placeOf(flag, anchor), anchor.LineIndex, anchor.UnitIndex, anchor.BoundaryIndex);

                    if (flag.TargetMs is double target && double.IsFinite(target))
                        nextGhost(ReviewFlagColours.For(ReviewFlags.KindOf(flag)), target, flag.Key);
                }

                for (int e = 0; e < unplaced.Count; e++)
                {
                    var flag = unplaced[e].Flag;

                    if (flag.TargetMs is double target && double.IsFinite(target))
                        nextGhost(ReviewFlagColours.For(ReviewFlags.KindOf(flag)), target, flag.Key);
                }

                // Flags on the same spot stack upwards rather than covering each other. That is decided by
                // where they are drawn, not by what they point at: the end of one word and the start of the next
                // that touches it share a spot, as do a line's start, its first word's start and a flag on that
                // whole word.
                for (int i = 0; i < usedPins; i++)
                {
                    int stack = 0;

                    if (pins[i].TimeIn(ordered) is double time)
                    {
                        for (int j = 0; j < i; j++)
                        {
                            if (pins[j].TimeIn(ordered) == time)
                                stack++;
                        }
                    }

                    pins[i].SetStack(stack);
                }

                for (int i = usedPins; i < pins.Count; i++)
                    pins[i].Alpha = 0;

                for (int i = usedGhosts; i < ghosts.Count; i++)
                    ghosts[i].Alpha = 0;
            }

            private Pin nextPin()
            {
                if (usedPins == pins.Count)
                {
                    var pin = new Pin(this) { Clicked = pinClicked };
                    pins.Add(pin);
                    pinContainer.Add(pin);
                }

                return pins[usedPins++];
            }

            private void nextGhost(Colour4 colour, double time, long key)
            {
                if (usedGhosts == ghosts.Count)
                {
                    var ghost = new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = ghost_width,
                        Origin = Anchor.TopCentre,
                        Alpha = 0,
                    };

                    ghosts.Add(ghost);
                    ghostTimes.Add(0);
                    ghostKeys.Add(0);
                    ghostContainer.Add(ghost);
                }

                ghosts[usedGhosts].Colour = colour;
                ghostTimes[usedGhosts] = time;
                ghostKeys[usedGhosts] = key;
                usedGhosts++;
            }

            private void layOut(Pin pin, IReadOnlyList<TypeBeatHitObject> ordered)
            {
                double? time = pin.DragTime ?? pin.TimeIn(ordered);

                if (time is not double t || !inWindow(t) || hiddenByTapScope(ordered[pin.LineIndex], pin.UnitIndex))
                {
                    pin.Alpha = 0;
                    return;
                }

                pin.Alpha = 1;
                pin.X = strip.PositionOf(t);
            }

            private bool hiddenByTapScope(TypeBeatHitObject line, int unitIndex) =>
                unitIndex < 0 ? state.HiddenByTapScope(line) : state.HiddenByTapScope(line, unitIndex);

            private void pinClicked(ReviewFlagMarker pin)
            {
                openedAt = null;
                followed = pin as Pin;
                PopoverAnchor.Open(ReviewFlagTarget.ForFlag(pin.Key), above(pin));
            }

            /// <summary>
            /// A drag starting on <paramref name="pin"/>. While placing it is always the pin's, so nothing beneath pans or
            /// places a flag; it moves the flag only when the flag is one the player may move and has somewhere to go.
            /// </summary>
            private bool beginMove(Pin pin)
            {
                if (!placing)
                    return false;

                moving = null;

                if (findSpots(pin))
                {
                    moving = pin;
                    overSpot = homeSpot;
                    pin.DragTime = spots[homeSpot].Time;
                }

                return true;
            }

            private void moveTo(Pin pin, Vector2 screenSpacePos)
            {
                if (moving != pin)
                    return;

                double cursor = strip.TimeAt(strip.ToLocalSpace(screenSpacePos).X);
                double nearest = double.MaxValue;

                for (int i = 0; i < spots.Count; i++)
                {
                    double distance = Math.Abs(spots[i].Time - cursor);

                    if (distance < nearest)
                    {
                        nearest = distance;
                        overSpot = i;
                    }
                }

                pin.DragTime = spots[overSpot].Time;
            }

            private void endMove(Pin pin)
            {
                if (moving != pin)
                    return;

                moving = null;
                pin.DragTime = null;

                // A drag that outlived placing moves nothing.
                if (placing && overSpot != homeSpot)
                    move(pin.Key, pin.LineIndex, pin.UnitIndex, spots[overSpot]);
            }

            /// <summary>
            /// The spots on <paramref name="pin"/>'s word its flag may be moved to, in time order, with the one it is on
            /// as <see cref="homeSpot"/>. False when the flag can't be moved: a lines flag, someone else's, one already
            /// answered, a kind that takes only the whole word, or one with nowhere else to go.
            /// </summary>
            private bool findSpots(Pin pin)
            {
                spots.Clear();
                homeSpot = -1;

                if (review?.Session == null || pin.Place == PinPlace.LineStart || review.Find(pin.Key) is not APIMapReviewFlag flag)
                    return false;

                if (!flag.IsDraft && !review.CanWithdraw(flag))
                    return false;

                var kind = ReviewFlags.KindOf(flag);
                bool edges = kind == ReviewFlagKind.Early || kind == ReviewFlagKind.Late;

                // Only too early and too late move along the word. Subdivision and other flags stand on its centre.
                if (!edges)
                    return false;

                var ordered = EditorLineSnapshot.For(strip.editorBeatmap).Lines;

                if (pin.LineIndex < 0 || pin.LineIndex >= ordered.Count)
                    return false;

                var units = ordered[pin.LineIndex].Line.Units;

                if (pin.UnitIndex < 0 || pin.UnitIndex >= units.Count)
                    return false;

                var unit = units[pin.UnitIndex];

                // A whole-word flag stands on the word's start: it may stay whole there, but not become a flag on the
                // start edge without being moved off it first.
                if (pin.Place == PinPlace.WordWhole)
                    addSpot(pin, ReviewFlagPart.Whole, -1, unit.StartTime);
                else if (edges)
                    addSpot(pin, ReviewFlagPart.Start, -1, unit.StartTime);

                for (int i = 0; i < unit.SyllableBoundaries.Count; i++)
                    addSpot(pin, ReviewFlagPart.Boundary, i, unit.SyllableBoundaries[i]);

                if (edges)
                    addSpot(pin, ReviewFlagPart.End, -1, unit.EndTime);

                return homeSpot >= 0 && spots.Count > 1;
            }

            private void addSpot(Pin pin, ReviewFlagPart part, int boundaryIndex, double time)
            {
                if (homeSpot < 0 && pin.Points(part, boundaryIndex))
                    homeSpot = spots.Count;

                spots.Add(new Spot(part, boundaryIndex, time));
            }

            /// <summary>
            /// Moves the flag with <paramref name="key"/> onto <paramref name="spot"/> of the word at
            /// <paramref name="unitIndex"/> on line <paramref name="lineIndex"/>, keeping what it says. A time it should
            /// be at stays, so whether that is too early or too late is worked out again from where it points now.
            /// </summary>
            private void move(long key, int lineIndex, int unitIndex, Spot spot)
            {
                var session = review?.Session;

                if (session == null || review!.Find(key) is not APIMapReviewFlag flag)
                    return;

                var ordered = EditorLineSnapshot.For(strip.editorBeatmap).Lines;
                var lines = new List<LyricLine>(ordered.Count);

                for (int i = 0; i < ordered.Count; i++)
                    lines.Add(ordered[i].Line);

                var moved = ReviewAnchors.CaptureWord(lines, lineIndex, unitIndex, spot.Part, spot.BoundaryIndex);

                moved.Kind = flag.Kind;
                moved.Severity = flag.Severity;
                moved.TargetMs = flag.TargetMs;
                moved.TargetCount = flag.TargetCount;
                moved.TargetSplit = flag.TargetSplit;
                moved.Text = flag.Text;

                var kind = ReviewFlags.KindOf(flag);

                if ((kind == ReviewFlagKind.Early || kind == ReviewFlagKind.Late) && moved.TargetMs is double target && moved.AnchorMs is double at)
                {
                    var suggested = ReviewFlagDetail.SuggestKind(at, target);

                    if (suggested != ReviewFlagKind.Unknown)
                        moved.Kind = ReviewFlags.ToWire(suggested);
                }

                // Where it was moved to is what was picked now, so a kind changed back later goes back onto it.
                moved.PickedPart = moved.Part;
                moved.PickedBoundaryIndex = moved.BoundaryIndex;
                moved.PickedAnchorMs = moved.AnchorMs;

                if (ReviewFlagDetail.Refusal(moved) != null)
                    return;

                // A popover open on the flag holds where it was; saving it would put the flag back.
                if (PopoverAnchor.Target?.Key == key)
                    PopoverAnchor.Close();

                if (flag.IsDraft)
                {
                    session.UpdateDraft(key, moved);
                    session.LookForRepeats(key);
                }
                else
                    session.MoveSent(flag.Id, moved);
            }

            /// <summary>
            /// Keeps an open popover on what it was opened on. Once that leaves the window (the song plays on, or a zoom)
            /// the popover waits at the strip's edge rather than closing, so nothing typed into it is lost.
            /// </summary>
            private void followPopover()
            {
                if (!PopoverAnchor.IsOpen || PopoverAnchor.Target is not ReviewFlagTarget target)
                    return;

                if (target.IsNew)
                {
                    if (openedAt is double time)
                        PopoverAnchor.Position = new Vector2(Math.Clamp(strip.PositionOf(time), 0, DrawWidth), popoverDrop());

                    return;
                }

                // The mark that was clicked, while it still shows this flag: a lines flag has one on every line of its
                // run, and the popover stays on the one the player chose. Failing that, the flag's first showing pin.
                if (followed == null || followed.Key != target.Key || followed.Alpha <= 0)
                    followed = shownPin(target.Key);

                if (followed != null)
                    PopoverAnchor.Position = above(followed);
                else
                    PopoverAnchor.X = Math.Clamp(PopoverAnchor.X, 0, DrawWidth);
            }

            // Not placing: only the pins take input, so every other press falls through to the strip as always.
            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => placing && base.ReceivePositionalInputAt(screenSpacePos);

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                // A right press opens the layer's menu (LyricTimeline.ContextMenus.cs) instead.
                if (!ownsPress(e))
                    return false;

                pressed = pickAt(e.ScreenSpaceMouseDownPosition);

                // Claimed whatever it landed on: nothing beneath gets the click, double click or drag.
                return true;
            }

            protected override bool OnClick(ClickEvent e)
            {
                switch (pressed.What)
                {
                    case PickKind.Nothing:
                        strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);
                        strip.selectTrackAt(e.ScreenSpaceMousePosition);
                        break;

                    case PickKind.LineBand:
                        strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);
                        state.DropSection();
                        state.SelectedLine.Value = pressed.HitObject;
                        strip.selectTrackAt(e.ScreenSpaceMousePosition);
                        break;

                    default:
                        // Placing may have stopped since the press (a refresh found a newer upload): flag nothing then.
                        if (!placing)
                            break;

                        // Ctrl (Command) and Shift on a word of the active line select words as they do outside review, so several can
                        // have their flags copied or pasted onto; such a click flags nothing.
                        if ((e.ControlPressed || e.SuperPressed || e.ShiftPressed) && selectWith(e, pressed))
                            break;

                        if (toggleRepeat(pressed))
                            break;

                        select(pressed);
                        open(pressed, null);
                        break;
                }

                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                // Two quick clicks leave a word out and put it back in.
                if (toggleRepeat(pressed))
                    return true;

                // Whatever the first click opened is not what a double click asks for.
                if (PopoverAnchor.Target?.IsNew == true)
                    PopoverAnchor.Close();

                strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (pressed.What is PickKind.WordEdge or PickKind.Subdivision or PickKind.LineStart && timeOf(pressed) is double from)
                {
                    dragFrom = from;
                    dragTo = from;
                    shiftDrag = e.ShiftPressed;

                    if (pressed.What == PickKind.WordEdge)
                        strip.SetEdgeDragging(true);
                }
                else
                {
                    pressed = default;
                    strip.beginPan();
                }

                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                if (dragTo == null)
                {
                    strip.panWith(e);
                    return;
                }

                double to = snapDrag(strip.TimeAt(strip.ToLocalSpace(e.ScreenSpaceMousePosition).X));

                if (shiftDrag)
                    to = stopShiftDrag(to);

                dragTo = to;

                var kind = pausesTo(to) ? ReviewFlagKind.Other : ReviewFlagDetail.SuggestKind(dragFrom, to);
                dragGhost.Colour = kind == ReviewFlagKind.Unknown ? TypeBeatStyle.TypedChar : ReviewFlagColours.For(kind);
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                if (dragTo is double to)
                {
                    strip.SetEdgeDragging(false);
                    dragTo = null;

                    // A drag that outlived placing ends without a popover: there is nothing left to add a flag to.
                    if (placing)
                    {
                        select(pressed);
                        open(pressed, to == dragFrom ? null : to);
                    }
                }

                pressed = default;
            }

            /// <summary>Whether the drag asks for a pause: a Shift+drag of a subdivision, once long enough to be one.</summary>
            private bool pausesTo(double to) => shiftDrag && pressed.What == PickKind.Subdivision && Math.Abs(to - dragFrom) >= TypeBeatEditorOperations.MIN_SYLLABLE_MS;

            /// <summary>
            /// Where a Shift+drag stops, as the editor's own does: a pause at the word's edges, other subdivisions, pauses and
            /// holds, and a shared edge at the far ends of its two words.
            /// </summary>
            private double stopShiftDrag(double to)
            {
                if (timeOf(pressed) == null)
                    return to;

                var units = pressed.HitObject!.Line.Units;
                double min, max;

                if (pressed.What == PickKind.Subdivision)
                {
                    var unit = units[pressed.UnitIndex];
                    var holds = HoldPlacement.DividerBounds(unit, pressed.BoundaryIndex);

                    // A subdivision on or inside a pause can't be dragged into it.
                    min = unit.SyllableBoundaries.Where(b => b < dragFrom).Concat(unit.Pauses.Where(p => p.StartTime < dragFrom).Select(p => p.EndTime))
                              .Append(unit.StartTime).Max() + TypeBeatEditorOperations.MIN_SYLLABLE_MS;
                    max = unit.SyllableBoundaries.Where(b => b > dragFrom).Concat(unit.Pauses.Where(p => p.EndTime > dragFrom).Select(p => p.StartTime))
                              .Append(unit.EndTime).Min() - TypeBeatEditorOperations.MIN_SYLLABLE_MS;

                    min = Math.Min(dragFrom, Math.Max(holds.Lower, min));
                    max = Math.Max(dragFrom, Math.Min(holds.Upper, max));
                }
                else if (pressed.What == PickKind.WordEdge && otherSideOf(pressed).What == PickKind.WordEdge)
                {
                    int left = pressed.Part == ReviewFlagPart.End ? pressed.UnitIndex : pressed.UnitIndex - 1;

                    min = units[left].StartTime + TypeBeatEditorOperations.MIN_WORD_SPAN_MS;
                    max = units[left + 1].EndTime - TypeBeatEditorOperations.MIN_WORD_SPAN_MS;
                }
                else
                    return to;

                return max < min ? dragFrom : Math.Clamp(to, min, max);
            }

            /// <summary>
            /// Where a drag placing a flag lands with the cursor at <paramref name="cursor"/>, one rule for every kind (a
            /// word's edge, a subdivision, a line's start). The start or end of any OTHER word in reach of the magnet takes
            /// it, the nearest winning, and with the grid on that beats the grid line too: lining up with a real word is
            /// the point. Otherwise the grid when it is on; when it is off the caret pulls alongside the words. Neither the
            /// dragged word's own edges nor the time the drag started from pull, so a small nudge is not drawn back to
            /// where it began. And never the gestures' clamps: a reviewer may say a word should end past where its
            /// neighbour starts now. Only a Shift+drag stops (<see cref="stopShiftDrag"/>).
            /// </summary>
            private double snapDrag(double cursor)
            {
                double reach = strip.MagnetReachMs;
                double? caught = null;

                for (int i = 0; i < strip.blocks.Count; i++)
                {
                    var block = strip.blocks[i];
                    var units = block.HitObject.Line.Units;

                    if ((block.HitObject == pressed.HitObject && block.Index == pressed.UnitIndex) || block.Index >= units.Count)
                        continue;

                    considerWordBoundary(units[block.Index].StartTime, ref caught);
                    considerWordBoundary(units[block.Index].EndTime, ref caught);
                }

                if (strip.timingSettings.SnapToGrid.Value)
                    return caught ?? strip.SnapToGrid(cursor);

                if (strip.CaretMagnet is double caret)
                    EditorSnapMagnet.Consider(cursor, caret, reach, ref caught);

                return caught ?? cursor;

                void considerWordBoundary(double boundary, ref double? nearest)
                {
                    if (boundary != dragFrom)
                        EditorSnapMagnet.Consider(cursor, boundary, reach, ref nearest);
                }
            }

            /// <summary>
            /// What a press at <paramref name="screenSpacePos"/> lands on, in the order the strip's own handles take it:
            /// a subdivision, a word edge, a line start, a word, a line's band, or nothing. Rests, holds and backing
            /// vocals are not flagged on their own: a press on one counts as the word beneath it, or as nothing.
            /// </summary>
            private Pick pickAt(Vector2 screenSpacePos)
            {
                // A backing word's anchor or divider is drawn over the line boundaries, so a press on one that sits on a
                // line's start is the anchor's, not the line's. Backing vocals are not flagged on their own, and nothing
                // lies beneath them in the backing lane but the band: the press picks nothing.
                for (int i = 0; i < strip.backingAnchors.Count; i++)
                {
                    if (strip.takesInputAt(strip.backingAnchors[i], screenSpacePos))
                        return default;
                }

                for (int i = 0; i < strip.backingDividers.Count; i++)
                {
                    if (strip.takesInputAt(strip.backingDividers[i], screenSpacePos))
                        return default;
                }

                // Topmost first, as the input queue is: a later handle is drawn over an earlier one.
                for (int i = strip.syllableHandles.Count - 1; i >= 0; i--)
                {
                    var handle = strip.syllableHandles[i];

                    if (strip.takesInputAt(handle, screenSpacePos))
                        return new Pick(PickKind.Subdivision, handle.HitObject, handle.UnitIndex, handle.BoundaryIndex, ReviewFlagPart.Boundary);
                }

                for (int i = strip.blocks.Count - 1; i >= 0; i--)
                {
                    var block = strip.blocks[i];

                    if (!strip.takesInputAt(block, screenSpacePos))
                        continue;

                    switch (block.GrabAt(screenSpacePos))
                    {
                        case WordBlock.Grab.ResizeStart:
                            return new Pick(PickKind.WordEdge, block.HitObject, block.Index, -1, ReviewFlagPart.Start);

                        case WordBlock.Grab.ResizeEnd:
                            return new Pick(PickKind.WordEdge, block.HitObject, block.Index, -1, ReviewFlagPart.End);
                    }
                }

                for (int i = strip.boundaryHandles.Count - 1; i >= 0; i--)
                {
                    var handle = strip.boundaryHandles[i];

                    if (strip.takesInputAt(handle, screenSpacePos))
                        return new Pick(PickKind.LineStart, handle.HitObject, -1, -1, ReviewFlagPart.Unknown);
                }

                for (int i = strip.blocks.Count - 1; i >= 0; i--)
                {
                    var block = strip.blocks[i];

                    if (strip.takesInputAt(block, screenSpacePos))
                        return new Pick(PickKind.Word, block.HitObject, block.Index, -1, ReviewFlagPart.Whole);
                }

                for (int i = strip.bands.Count - 1; i >= 0; i--)
                {
                    var band = strip.bands[i];

                    if (strip.takesInputAt(band, screenSpacePos))
                        return new Pick(PickKind.LineBand, band.HitObject, -1, -1, ReviewFlagPart.Unknown);
                }

                return default;
            }

            /// <summary>The time the picked edge, subdivision or line start is at now, or null when it is gone.</summary>
            private static double? timeOf(Pick pick)
            {
                if (pick.HitObject == null)
                    return null;

                var line = pick.HitObject.Line;

                if (pick.What == PickKind.LineStart)
                    return line.StartTime;

                if (pick.UnitIndex < 0 || pick.UnitIndex >= line.Units.Count)
                    return null;

                var unit = line.Units[pick.UnitIndex];

                switch (pick.Part)
                {
                    case ReviewFlagPart.Start:
                        return unit.StartTime;

                    case ReviewFlagPart.End:
                        return unit.EndTime;

                    case ReviewFlagPart.Boundary:
                        return pick.BoundaryIndex >= 0 && pick.BoundaryIndex < unit.SyllableBoundaries.Count ? unit.SyllableBoundaries[pick.BoundaryIndex] : null;

                    default:
                        return (unit.StartTime + unit.EndTime) / 2;
                }
            }

            /// <summary>The same edge on the word touching <paramref name="edge"/>'s, or nothing when none does.</summary>
            private static Pick otherSideOf(Pick edge)
            {
                bool end = edge.Part == ReviewFlagPart.End;
                var other = edge with { UnitIndex = edge.UnitIndex + (end ? 1 : -1), Part = end ? ReviewFlagPart.Start : ReviewFlagPart.End };

                return timeOf(other) == timeOf(edge) ? other : default;
            }

            /// <summary>Selects what was picked, as a click on it selects it outside review.</summary>
            private void select(Pick pick)
            {
                if (pick.HitObject == null)
                    return;

                state.DropSection();

                if (pick.UnitIndex < 0)
                    state.SelectedLine.Value = pick.HitObject;
                else if (state.ActiveLine.Value != pick.HitObject)
                    state.SelectLineAtWord(pick.HitObject, pick.UnitIndex);
                else
                    state.SelectUnit(pick.UnitIndex);
            }

            /// <summary>
            /// A Ctrl or Shift click on a word of the active line (its body or an edge), as the word block takes it outside
            /// review: Ctrl adds or removes the word, Shift selects the run from the focused word. False for anything else.
            /// </summary>
            private bool selectWith(ClickEvent e, Pick pick)
            {
                if (pick.What is not (PickKind.Word or PickKind.WordEdge) || pick.HitObject == null || state.ActiveLine.Value != pick.HitObject)
                    return false;

                state.DropSection();

                if (e.ControlPressed || e.SuperPressed)
                    state.ToggleUnit(pick.UnitIndex);
                else if (state.SelectedUnitIndex.Value >= 0)
                    state.SelectUnitRange(state.SelectedUnitIndex.Value, pick.UnitIndex);
                else
                    state.SelectUnit(pick.UnitIndex);

                return true;
            }

            /// <summary>
            /// Opens the popover to flag what was picked, prefilled with the time it was dragged to when it was dragged.
            /// </summary>
            private void open(Pick pick, double? draggedTo)
            {
                if (review?.Session == null || pick.HitObject == null || timeOf(pick) is not double at)
                    return;

                var ordered = EditorLineSnapshot.For(strip.editorBeatmap).Lines;
                int lineIndex = -1;

                for (int i = 0; i < ordered.Count; i++)
                {
                    if (ordered[i] == pick.HitObject)
                    {
                        lineIndex = i;
                        break;
                    }
                }

                if (lineIndex < 0)
                    return;

                var lines = new List<LyricLine>(ordered.Count);

                for (int i = 0; i < ordered.Count; i++)
                    lines.Add(ordered[i].Line);

                var anchor = pick.What == PickKind.LineStart
                    ? ReviewAnchors.CaptureLines(lines, lineIndex, 1)
                    : ReviewAnchors.CaptureWord(lines, lineIndex, pick.UnitIndex, pick.Part, pick.BoundaryIndex);

                var target = ReviewFlagTarget.ForNew(anchor);

                if (draggedTo is double to)
                {
                    // Worded as converting a copy with that change words it.
                    string? note = pausesTo(to) ? $"{ReviewChangeText.Quote(anchor.WordText!)} should have a pause {ReviewChangeText.Span(Math.Min(at, to), Math.Max(at, to))}" : null;

                    if (shiftDrag && pick.What == PickKind.WordEdge && otherSideOf(pick) is { What: PickKind.WordEdge } other)
                    {
                        int left = Math.Min(pick.UnitIndex, other.UnitIndex);
                        var units = lines[lineIndex].Units;

                        anchor = ReviewAnchors.CaptureWord(lines, lineIndex, left, ReviewFlagPart.End);
                        note = ReviewChangeText.SharedEdge(units[left].Text, units[left + 1].Text, to);
                    }

                    target = ReviewFlagTarget.ForNew(anchor, to, pausesTo(to) ? ReviewFlagKind.Other : ReviewFlagDetail.SuggestKind(at, to), note);
                }

                openedAt = at;
                PopoverAnchor.Open(target, new Vector2(strip.PositionOf(at), 0));
            }

            private enum PickKind
            {
                Nothing,
                LineBand,
                Word,
                LineStart,
                WordEdge,
                Subdivision,
            }

            private readonly record struct Pick(PickKind What, TypeBeatHitObject? HitObject, int UnitIndex, int BoundaryIndex, ReviewFlagPart Part);

            /// <summary>Where a flag on a word stands.</summary>
            private static PinPlace placeOf(APIMapReviewFlag flag, ResolvedAnchor anchor)
                // Subdivision and other flags are about the word, not a moment in it, so they stand on the
                // word's centre wherever they point. Only too early and too late stand on a time.
                => ReviewFlags.KindOf(flag) is ReviewFlagKind.Subdivisions or ReviewFlagKind.Other
                    ? PinPlace.WordCentre
                    : ReviewFlags.PartOf(flag) switch
                    {
                        ReviewFlagPart.Start => PinPlace.WordStart,
                        ReviewFlagPart.End => PinPlace.WordEnd,
                        // A boundary flag whose word has no subdivisions left points at the whole word.
                        ReviewFlagPart.Boundary when anchor.BoundaryIndex >= 0 => PinPlace.Boundary,
                        _ => PinPlace.WordWhole,
                    };

            /// <summary>The time of a place in <paramref name="ordered"/>, or null when that is gone.</summary>
            private static double? timeOf(PinPlace place, int lineIndex, int unitIndex, int boundaryIndex, IReadOnlyList<TypeBeatHitObject> ordered)
            {
                if (lineIndex < 0 || lineIndex >= ordered.Count)
                    return null;

                var line = ordered[lineIndex].Line;

                if (place == PinPlace.LineStart)
                    return line.StartTime;

                if (unitIndex < 0 || unitIndex >= line.Units.Count)
                    return null;

                var unit = line.Units[unitIndex];

                switch (place)
                {
                    case PinPlace.WordCentre:
                        return (unit.StartTime + unit.EndTime) / 2;

                    case PinPlace.WordEnd:
                        return unit.EndTime;

                    case PinPlace.Boundary:
                        return boundaryIndex < unit.SyllableBoundaries.Count ? unit.SyllableBoundaries[boundaryIndex] : null;

                    // A start, or a whole word, which stands on its start.
                    default:
                        return unit.StartTime;
                }
            }

            private enum PinPlace
            {
                WordWhole,
                WordCentre,
                WordStart,
                WordEnd,
                Boundary,
                LineStart,
            }

            /// <summary>A spot a dragged flag may be dropped on: a part of its word, and the time it is at.</summary>
            private readonly record struct Spot(ReviewFlagPart Part, int BoundaryIndex, double Time);

            /// <summary>
            /// One flag on the strip: the icon font's flag in the kind's colour, solid for must fix and outlined for a
            /// suggestion, standing on the top of the word blocks with its pole on its spot. Flags on one spot stack
            /// upwards, each higher one taller. It takes the press ahead of the block beneath, and keeps the resize cursor
            /// of a nearby edge from lingering over it.
            /// </summary>
            /// <remarks>
            /// Twice the icon wide, with the icon in the right half, so its centre is on its spot.
            /// </remarks>
            private partial class Pin : ReviewFlagMarker
            {
                private readonly ReviewLayer layer;

                private readonly Container flag;
                private readonly SpriteIcon icon;
                private readonly Circle dot;

                public PinPlace Place { get; private set; }
                public int LineIndex { get; private set; }
                public int UnitIndex { get; private set; }
                public int BoundaryIndex { get; private set; }

                /// <summary>How many flags stand below this one on its spot.</summary>
                public int Stack { get; private set; }

                /// <summary>While the flag is being dragged, the time of the spot it is over; it is drawn there.</summary>
                public double? DragTime;

                public Pin(ReviewLayer layer)
                    : base(false)
                {
                    this.layer = layer;

                    Size = new Vector2(flag_size * 2, flag_size);
                    Anchor = Anchor.TopLeft;
                    Origin = Anchor.BottomCentre;
                    RelativePositionAxes = Axes.Y;
                    Y = pin_y;
                    Alpha = 0;

                    InternalChild = flag = new Container
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopLeft,
                        X = -flag_pole_inset,
                        Size = new Vector2(flag_size),
                        Children = new Drawable[]
                        {
                            icon = new SpriteIcon
                            {
                                RelativeSizeAxes = Axes.Both,
                                Icon = FontAwesome.Solid.Flag,
                            },
                            dot = new Circle
                            {
                                Anchor = Anchor.TopRight,
                                Origin = Anchor.Centre,
                                Size = new Vector2(5),
                                Colour = Colour4.White,
                                Alpha = 0,
                            },
                        },
                    };
                }

                public void Set(APIMapReviewFlag flag, PinPlace place, int lineIndex, int unitIndex, int boundaryIndex)
                {
                    Set(flag);

                    Place = place;
                    LineIndex = lineIndex;
                    UnitIndex = unitIndex;
                    BoundaryIndex = boundaryIndex;
                    DragTime = null;
                }

                public void SetStack(int stack)
                {
                    Stack = stack;
                    Height = flag_size + stack * (flag_size + stack_spacing);
                }

                protected override void ShowLook(Colour4 colour, bool filled, bool answered, bool later)
                {
                    icon.Icon = filled ? FontAwesome.Solid.Flag : FontAwesome.Regular.Flag;
                    icon.Colour = colour;
                    flag.Alpha = answered ? RESOLVED_ALPHA : 1;
                    dot.Alpha = later ? 1 : 0;
                }

                /// <summary>Whether the flag stands on <paramref name="part"/> of its word.</summary>
                public bool Points(ReviewFlagPart part, int boundaryIndex)
                {
                    switch (Place)
                    {
                        case PinPlace.WordWhole:
                            return part == ReviewFlagPart.Whole;

                        case PinPlace.WordStart:
                            return part == ReviewFlagPart.Start;

                        case PinPlace.WordEnd:
                            return part == ReviewFlagPart.End;

                        case PinPlace.Boundary:
                            return part == ReviewFlagPart.Boundary && boundaryIndex == BoundaryIndex;

                        default:
                            return false;
                    }
                }

                /// <summary>Where the pin belongs in <paramref name="ordered"/> now, or null when that is gone.</summary>
                public double? TimeIn(IReadOnlyList<TypeBeatHitObject> ordered) => timeOf(Place, LineIndex, UnitIndex, BoundaryIndex, ordered);

                /// <summary>
                /// The icon, and a little left of its pole. A flag high on a stack takes only its own icon, at its top: the
                /// flags beneath it take their own presses.
                /// </summary>
                public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
                {
                    var local = ToLocalSpace(screenSpacePos);

                    if (local.X < DrawWidth / 2 - pole_grab || local.X > DrawWidth + 1 || local.Y < -1)
                        return false;

                    return local.Y <= flag_size + 1;
                }

                // Only the icon grows, so a tall flag high on a stack does not jump upwards.
                protected override Drawable Grown => flag;

                protected override bool OnMouseMove(MouseMoveEvent e)
                {
                    layer.strip.SetEdgeHovered(false);
                    return true;
                }

                protected override bool OnDragStart(DragStartEvent e) => layer.beginMove(this);

                protected override void OnDrag(DragEvent e) => layer.moveTo(this, e.ScreenSpaceMousePosition);

                protected override void OnDragEnd(DragEndEvent e) => layer.endMove(this);
            }
        }
    }
}
