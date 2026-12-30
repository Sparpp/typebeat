// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osuTK;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public partial class LyricTimeline
    {
        /// <summary>How many hold tick dots the strip is drawing. A test seam.</summary>
        internal int HoldTickCount => handleLayer.OfType<HoldRegion>().Sum(r => r.VisibleTickCount);

        /// <summary>The drawn hold tick dots, in strip order. A test seam.</summary>
        internal IReadOnlyList<Drawable> HoldTickDots => handleLayer.OfType<HoldRegion>().SelectMany(r => r.VisibleTicks).ToList();

        /// <summary>The <paramref name="index"/>-th hold band. A test seam.</summary>
        internal Drawable HoldRegionAt(int index) => handleLayer.OfType<HoldRegion>().ElementAt(index);

        /// <summary>
        /// A word's part of the rebuild signature: (character, tick count) per usable hold. Adding or removing
        /// a hold or tick changes it; dragging one does not, so the dragged band survives.
        /// </summary>
        internal static int[] HeldCharsOf(TimedUnit unit)
        {
            if (unit.Objects.Holds.Count == 0)
                return Array.Empty<int>();

            return HeldWord.UsableHolds(unit).SelectMany(h => new[] { h.Char, HoldTicks.UsableTicks(h).Length }).ToArray();
        }

        /// <summary>
        /// <paramref name="runs"/>, which tile <paramref name="unit"/>'s text, cut again at each usable hold so its
        /// letter sits alone over the hold, as a subdivision's letters sit over theirs.
        /// </summary>
        internal static IReadOnlyList<PausedWord.Run> HeldRuns(IReadOnlyList<PausedWord.Run> runs, TimedUnit unit)
        {
            var holds = HeldWord.UsableHolds(unit);

            if (holds.Count == 0)
                return runs;

            var cut = new List<PausedWord.Run>(runs.Count + 2 * holds.Count);
            int first = 0;

            foreach (var run in runs)
            {
                int from = 0;
                double start = run.StartTime;

                foreach (var hold in holds)
                {
                    int at = hold.Char - first;

                    if (at < 0 || at >= run.Text.Length)
                        continue;

                    if (at > from)
                        cut.Add(new PausedWord.Run(run.Text[from..at], start, hold.StartTime));

                    cut.Add(new PausedWord.Run(run.Text.Substring(at, 1), hold.StartTime, hold.EndTime));
                    from = at + 1;
                    start = hold.EndTime;
                }

                if (from < run.Text.Length)
                    cut.Add(new PausedWord.Run(run.Text[from..], start, run.EndTime));

                first += run.Text.Length;
            }

            return cut;
        }

        /// <summary>Whether <paramref name="unit"/>'s signature is <paramref name="chars"/>. Only called for a line that changed.</summary>
        internal static bool SameHeldChars(TimedUnit unit, int[] chars) => HeldCharsOf(unit).AsSpan().SequenceEqual(chars);

        /// <summary>The index in the word's holds of the one on <paramref name="holdChar"/>, or -1. Allocation-free.</summary>
        internal static int HoldIndexOf(TypeBeatHitObject hitObject, int unitIndex, int holdChar)
        {
            var units = hitObject.Line.Units;

            if (unitIndex < 0 || unitIndex >= units.Count)
                return -1;

            var holds = units[unitIndex].Objects.Holds;

            for (int i = 0; i < holds.Count; i++)
            {
                if (holds[i].Char == holdChar)
                    return i;
            }

            return -1;
        }

        /// <summary>One hold on the strip: a purple band with draggable edges and tick dots.</summary>
        private partial class HoldRegion : CompositeDrawable
        {
            private readonly TypeBeatHitObject hitObject;
            private readonly int unitIndex;
            private readonly int holdChar;

            private readonly HoldEdgeHandle startEdge;
            private readonly HoldEdgeHandle endEdge;
            private readonly HoldTickHandle[] tickHandles;

            // The hold's length, for a reviewer to judge.
            private readonly OsuSpriteText duration;
            private double shownDuration = double.NaN;

            internal TypeBeatHitObject HitObject => hitObject;
            internal int UnitIndex => unitIndex;

            internal int VisibleTickCount => Alpha > 0 ? tickHandles.Count(h => h.Alpha > 0) : 0;

            internal IEnumerable<Drawable> VisibleTicks => Alpha > 0 ? tickHandles.Where(h => h.Alpha > 0).Select(h => h.Dot) : Enumerable.Empty<Drawable>();

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            public HoldRegion(LyricTimeline strip, TypeBeatHitObject hitObject, int unitIndex, int holdChar, int tickCount)
            {
                this.hitObject = hitObject;
                this.unitIndex = unitIndex;
                this.holdChar = holdChar;

                tickHandles = Enumerable.Range(0, tickCount).Select(k => new HoldTickHandle(strip, hitObject, unitIndex, holdChar, k)).ToArray();

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.CentreLeft;
                RelativeSizeAxes = Axes.Y;
                Height = 0.55f;

                startEdge = new HoldEdgeHandle(strip, hitObject, unitIndex, holdChar, start: true);
                endEdge = new HoldEdgeHandle(strip, hitObject, unitIndex, holdChar, start: false);

                // Edges last, so they win over ticks at the ends.
                InternalChildren = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = TypeBeatStyle.HoldChar,
                            Alpha = 0.55f,
                        },
                        duration = new OsuSpriteText
                        {
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.BottomCentre,
                            Font = TypeBeatStyle.Mono(13),
                            Colour = TypeBeatStyle.TypedChar,
                        },
                    }
                    .Concat(tickHandles)
                    .Concat(new Drawable[] { startEdge, endEdge })
                    .ToArray();
            }

            public void UpdateLayout(LyricTimeline parent)
            {
                int holdIndex = HoldIndexOf(hitObject, unitIndex, holdChar);

                // Gone before the next rebuild, or out of the tap pass's scope.
                if (holdIndex < 0 || state.HiddenByTapScope(hitObject, unitIndex))
                {
                    Alpha = 0;
                    return;
                }

                Alpha = 1;

                var unit = hitObject.Line.Units[unitIndex];
                var hold = unit.Objects.Holds[holdIndex];
                float x = parent.PositionOf(hold.StartTime);
                X = x;
                Width = Math.Max(2, parent.PositionOf(hold.EndTime) - x);

                // Kept inside the word, whose own edge zones win: a hold edge on or beside one is grabbed just inside it.
                startEdge.X = Math.Max(0, parent.PositionOf(unit.StartTime) - x + startEdge.Width / 2);
                startEdge.LineX = -startEdge.X;
                endEdge.X = Math.Min(Width, parent.PositionOf(unit.EndTime) - x - endEdge.Width / 2);
                endEdge.LineX = Width - endEdge.X;

                if (hold.EndTime - hold.StartTime != shownDuration)
                {
                    shownDuration = hold.EndTime - hold.StartTime;
                    duration.Text = $"{shownDuration:0} ms";
                }

                // As the word's letters: hidden where too narrow, and a little dimmer.
                duration.Alpha = Width < duration.DrawWidth ? 0 : state.ActiveLine.Value == hitObject ? 0.75f : 0.4f;

                double[] ticks = HoldTicks.UsableTicks(hold);

                for (int k = 0; k < tickHandles.Length; k++)
                {
                    tickHandles[k].Alpha = k < ticks.Length ? 1 : 0;

                    if (k < ticks.Length)
                        tickHandles[k].X = parent.PositionOf(ticks[k]) - x;
                }
            }

            /// <summary>Whether a press at this point grabs one of the hold's handles (see <see cref="resizeHandleAt"/>).</summary>
            public bool ResizesAt(Vector2 screenSpacePos)
            {
                if (startEdge.ResizesAt(screenSpacePos) || endEdge.ResizesAt(screenSpacePos))
                    return true;

                foreach (var tick in tickHandles)
                {
                    if (tick.ResizesAt(screenSpacePos))
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// A draggable handle on a hold, which names its hold by character and looks it up at each use.
        /// A click selects the word; a drag is one undo step.
        /// </summary>
        private abstract partial class HoldHandle : CompositeDrawable
        {
            protected readonly LyricTimeline Strip;
            protected readonly TypeBeatHitObject HitObject;
            protected readonly int UnitIndex;
            private readonly int holdChar;

            [Resolved]
            protected EditorBeatmap EditorBeatmap { get; private set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            protected HoldHandle(LyricTimeline strip, TypeBeatHitObject hitObject, int unitIndex, int holdChar, float grabWidth)
            {
                Strip = strip;
                HitObject = hitObject;
                UnitIndex = unitIndex;
                this.holdChar = holdChar;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Y;
                Width = grabWidth;
            }

            /// <summary>The hold's index in the word's holds right now, or -1 when it is gone.</summary>
            protected int HoldIndex => HoldIndexOf(HitObject, UnitIndex, holdChar);

            protected abstract void SetHovered(bool hovered);

            public override bool HandlePositionalInput => true;

            // The word's own edges win where they overlap.
            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
                => base.ReceivePositionalInputAt(screenSpacePos) && !Strip.wordEdgeAt(screenSpacePos);

            /// <summary>Whether a press at this point grabs this handle (see <see cref="resizeHandleAt"/>).</summary>
            public bool ResizesAt(Vector2 screenSpacePos) => Strip.takesInputAt(this, screenSpacePos);

            // Hover through OnMouseMove, as PauseEdgeHandle does, and handled for the same reason.
            protected override bool OnHover(HoverEvent e) => false;

            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                SetHovered(true);
                Strip.SetEdgeHovered(true);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                SetHovered(false);
                // This arrives after the move onto a word's edge, which has its own resize cursor.
                Strip.SetEdgeHovered(Strip.wordEdgeAt(e.ScreenSpaceMousePosition));
            }

            // Owning the press makes the double click reachable.
            protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e);

            protected override bool OnClick(ClickEvent e)
            {
                Strip.selectWord(HitObject, UnitIndex);

                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                if (state.RefuseDuringTapPass())
                    return false;

                Strip.selectWord(HitObject, UnitIndex);
                Strip.SetEdgeDragging(true);
                state.BeginInteraction();
                EditorBeatmap.BeginChange();
                baseline = DragBaseline.Capture(EditorBeatmap);
                return true;
            }

            /// <summary>
            /// Puts the map back as the drag found it, before a step applies the edit for where the cursor
            /// is now: a tick a shortened hold dropped comes back if the end is dragged out again before the
            /// release (backlog 466).
            /// </summary>
            protected void RestoreDragStart() => baseline?.Restore();

            private DragBaseline? baseline;

            protected override void OnDragEnd(DragEndEvent e)
            {
                Strip.SetEdgeDragging(false);
                baseline = null;
                EditorBeatmap.EndChange();
                state.EndInteraction();
            }

            protected double CursorTime(DragEvent e) => Strip.TimeAt(Strip.ToLocalSpace(e.ScreenSpaceMousePosition).X);
        }

        /// <summary>One hold tick: a dot dragged along its band (magneted to the playhead), removed by a double-click.</summary>
        private partial class HoldTickHandle : HoldHandle
        {
            private readonly int tickIndex;

            /// <summary>The visible dot. A test seam.</summary>
            internal readonly Circle Dot;

            public HoldTickHandle(LyricTimeline strip, TypeBeatHitObject hitObject, int unitIndex, int holdChar, int tickIndex)
                : base(strip, hitObject, unitIndex, holdChar, grabWidth: 12)
            {
                this.tickIndex = tickIndex;

                // White: a purple dot would vanish on the purple band.
                InternalChild = Dot = new Circle
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(7),
                    Colour = TypeBeatStyle.TypedChar,
                };
            }

            protected override void SetHovered(bool hovered) => Dot.Scale = new Vector2(hovered ? 1.4f : 1);

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                if (Strip.state.RefuseDuringTapPass())
                    return true;

                TypeBeatEditorOperations.RemoveHoldTick(EditorBeatmap, HitObject, UnitIndex, HoldIndex, tickIndex);
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                RestoreDragStart();
                double cursorTime = CursorTime(e);
                double time = Strip.timingSettings.SnapToGrid.Value ? Strip.SnapToGrid(cursorTime) : Strip.MagnetToCaret(cursorTime);

                TypeBeatEditorOperations.SetHoldTickTime(EditorBeatmap, HitObject, UnitIndex, HoldIndex, tickIndex, time);
            }
        }

        /// <summary>One draggable edge of a hold; a double-click removes the hold.</summary>
        private partial class HoldEdgeHandle : HoldHandle
        {
            private readonly bool start;
            private readonly bool startsWord;
            private readonly Box line;

            /// <summary>Where the line is drawn, from the middle of the grab zone.</summary>
            public float LineX { set => line.X = value; }

            public HoldEdgeHandle(LyricTimeline strip, TypeBeatHitObject hitObject, int unitIndex, int holdChar, bool start)
                // Reaches past the word's 7 px edge zone, but no further than it must, or it covers ticks.
                : base(strip, hitObject, unitIndex, holdChar, grabWidth: 13)
            {
                this.start = start;
                startsWord = start && holdChar == 0;

                InternalChild = line = new Box
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Y,
                    Width = 2,
                    Colour = TypeBeatStyle.TypedChar,
                };
            }

            // A first-letter hold starts with its word, so only the word's edge moves its start.
            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
                => !startsWord && base.ReceivePositionalInputAt(screenSpacePos);

            protected override void SetHovered(bool hovered) => line.Width = hovered ? 4 : 2;

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                if (Strip.state.RefuseDuringTapPass())
                    return true;

                TypeBeatEditorOperations.RemoveHold(EditorBeatmap, HitObject, UnitIndex, HoldIndex);
                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                RestoreDragStart();
                double time = Strip.SnapToGrid(CursorTime(e));

                if (start)
                    TypeBeatEditorOperations.SetHoldStart(EditorBeatmap, HitObject, UnitIndex, HoldIndex, time);
                else
                    TypeBeatEditorOperations.SetHoldEnd(EditorBeatmap, HitObject, UnitIndex, HoldIndex, time);
            }
        }
    }
}
