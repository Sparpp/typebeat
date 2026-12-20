// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Utils;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Graphics.Carousel
{
    /// <summary>
    /// A highly efficient vertical list display that is used primarily for the song select screen,
    /// but flexible enough to be used for other use cases.
    /// </summary>
    public abstract partial class Carousel<T> where T : notnull
    {
        /// <summary>
        /// Implementation of scroll container which handles very large lists by internally using <c>double</c> precision
        /// for pre-display positions. It scrolls horizontally and leaves placing the panels to the carousel
        /// (see <see cref="UpdatePanelLayout"/>), so the list axis can be drawn as any shape.
        /// </summary>
        protected partial class ScrollContainer : UserTrackingScrollContainer, IKeyBindingHandler<GlobalAction>, IKeyBindingHandler<PlatformAction>
        {
            public Action? OnPageUp { get; init; }
            public Action? OnPageDown { get; init; }
            public Action? OnListStart { get; init; }
            public Action? OnListEnd { get; init; }

            /// <summary>
            /// Where the scroll container takes positional input. Panels are not limited by this.
            /// </summary>
            public Func<Vector2, bool>? InputArea { get; init; }

            /// <summary>
            /// Limits where the user can scroll to.
            /// </summary>
            public Func<double, double>? ClampUserScroll { get; init; }

            public readonly Container Panels;

            public void SetLayoutLength(float length) => Panels.Width = length;

            protected override ScrollbarContainer CreateScrollbar(Direction direction) => new ScrollBar(direction);

            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => InputArea?.Invoke(screenSpacePos) ?? true;

            /// <summary>
            /// Whether the user is currently dragging the list around.
            /// </summary>
            public bool IsUserDragging => IsDragging;

            /// <summary>
            /// The time of the last scroll the user made (wheel, drag or the end of a drag's fling).
            /// </summary>
            public double LastUserScrollTime { get; private set; } = double.MinValue;

            public ScrollContainer()
                : base(Direction.Horizontal)
            {
                ScrollbarVisible = false;

                // Managing our own custom layout within ScrollContent causes feedback with public ScrollContainer calculations,
                // so we must maintain one level of separation from ScrollContent.
                base.Add(Panels = new Container
                {
                    Name = "Layout content",
                    RelativeSizeAxes = Axes.Y,
                });
            }

            protected override void OnUserScroll(double value, bool animated = true, double? distanceDecay = null)
            {
                LastUserScrollTime = Time.Current;
                base.OnUserScroll(ClampUserScroll?.Invoke(value) ?? value, animated, distanceDecay);
            }

            /// <summary>
            /// Moves the view to rest at <paramref name="value"/> after the user turned it, without claiming the move as
            /// the carousel's own (unlike <see cref="UserTrackingScrollContainer{T}.ScrollTo"/>, which clears <see cref="UserTrackingScrollContainer{T}.UserScrolling"/>).
            /// </summary>
            public void SettleTo(double value) => ((ScrollContainer<Drawable>)this).ScrollTo(value);

            /// <summary>
            /// Moves the view to <paramref name="value"/> at once, even in the frame the length of the list changed.
            /// A plain <c>ScrollTo</c> clamps to the scrollable extent, which only catches up with a new length after the
            /// next layout pass, so a jump made right after a much shorter list grew back would stop short.
            /// </summary>
            public void JumpTo(double value)
            {
                ScrollTo(value, animated: false);

                double remaining = value - Current;

                if (remaining != 0)
                    base.OffsetScrollPosition(remaining);
            }

            public override void OffsetScrollPosition(double offset)
            {
                base.OffsetScrollPosition(offset);

                foreach (var panel in Panels)
                    ((ICarouselPanel)panel).DrawYPosition += offset;
            }

            public override void Clear(bool disposeChildren)
            {
                Panels.Height = 0;
                Panels.Clear(disposeChildren);
            }

            public override void Add(Drawable drawable)
            {
                if (drawable is not ICarouselPanel)
                    throw new InvalidOperationException($"Carousel panel drawables must implement {typeof(ICarouselPanel)}");

                Panels.Add(drawable);
            }

            public override double GetChildPosInContent(Drawable d, Vector2 offset)
            {
                if (d is not ICarouselPanel panel)
                    return base.GetChildPosInContent(d, offset);

                return panel.DrawYPosition + offset.X;
            }

            protected override void ApplyCurrentToContent()
            {
                // Panels are placed by the carousel from their position along the axis and the current scroll position,
                // see `Carousel.UpdatePanelLayout`.
            }

            #region Scrollbar padding

            public float ScrollbarPaddingTop { get; set; } = 5;
            public float ScrollbarPaddingBottom { get; set; } = 5;

            protected override float ToScrollbarPosition(double scrollPosition)
            {
                if (Precision.AlmostEquals(0, ScrollableExtent))
                    return 0;

                return (float)(ScrollbarPaddingTop + (ScrollbarMovementExtent - (ScrollbarPaddingTop + ScrollbarPaddingBottom)) * (scrollPosition / ScrollableExtent));
            }

            protected override float FromScrollbarPosition(float scrollbarPosition)
            {
                if (Precision.AlmostEquals(0, ScrollbarMovementExtent))
                    return 0;

                return (float)(ScrollableExtent * ((scrollbarPosition - ScrollbarPaddingTop) / (ScrollbarMovementExtent - (ScrollbarPaddingTop + ScrollbarPaddingBottom))));
            }

            #endregion

            #region Absolute scrolling

            /// <summary>
            /// Whether absolute scrolling is currently triggered.
            /// </summary>
            public bool AbsoluteScrolling { get; private set; }

            protected override bool IsDragging => base.IsDragging || AbsoluteScrolling;

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                switch (e.Key)
                {
                    case Key.PageUp:
                        OnPageUp?.Invoke();
                        return true;

                    case Key.PageDown:
                        OnPageDown?.Invoke();
                        return true;
                }

                return base.OnKeyDown(e);
            }

            public new bool OnPressed(KeyBindingPressEvent<PlatformAction> e)
            {
                if (IsHandlingKeyboardScrolling)
                {
                    switch (e.Action)
                    {
                        case PlatformAction.MoveBackwardLine:
                            OnListStart?.Invoke();
                            return true;

                        case PlatformAction.MoveForwardLine:
                            OnListEnd?.Invoke();
                            return true;
                    }
                }

                return base.OnPressed(e);
            }

            public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
            {
                switch (e.Action)
                {
                    case GlobalAction.AbsoluteScrollSongList:
                        beginAbsoluteScrolling(e);
                        return true;
                }

                return false;
            }

            public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
            {
                switch (e.Action)
                {
                    case GlobalAction.AbsoluteScrollSongList:
                        endAbsoluteScrolling();
                        break;
                }
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (e.Button == MouseButton.Right)
                {
                    // To avoid conflicts with context menus, disallow absolute scroll if it looks like things will fall over.
                    if (GetContainingInputManager()!.HoveredDrawables.OfType<IHasContextMenu>().Any())
                        return false;

                    beginAbsoluteScrolling(e);
                }

                return base.OnMouseDown(e);
            }

            protected override void OnMouseUp(MouseUpEvent e)
            {
                if (e.Button == MouseButton.Right)
                    endAbsoluteScrolling();
                base.OnMouseUp(e);
            }

            protected override bool OnMouseMove(MouseMoveEvent e)
            {
                if (AbsoluteScrolling)
                {
                    ScrollToAbsolutePosition(e.CurrentState.Mouse.Position);
                    return true;
                }

                return base.OnMouseMove(e);
            }

            private void beginAbsoluteScrolling(UIEvent e)
            {
                ScrollToAbsolutePosition(e.CurrentState.Mouse.Position);
                AbsoluteScrolling = true;
            }

            private void endAbsoluteScrolling() => AbsoluteScrolling = false;

            #endregion

            #region Scrollbar

            private partial class ScrollBar : ScrollbarContainer
            {
                private Color4 hoverColour;
                private Color4 defaultColour;
                private Color4 highlightColour;

                private readonly Drawable box;

                private bool capturingMouseDown;

                protected override float MinimumDimSize => SCROLL_BAR_WIDTH * 3;

                private const float expanded_size_ratio = 2;

                public ScrollBar(Direction direction)
                    : base(direction)
                {
                    Blending = BlendingParameters.Additive;

                    // needs to be set initially for the ResizeTo to respect minimum size
                    Size = new Vector2(SCROLL_BAR_WIDTH * expanded_size_ratio, SCROLL_BAR_WIDTH);

                    const float margin = 3;

                    Margin = new MarginPadding
                    {
                        Left = margin,
                        Right = margin,
                    };

                    Child = box = new Circle
                    {
                        Anchor = Anchor.TopRight,
                        Origin = Anchor.TopRight,
                        RelativeSizeAxes = Axes.Both,
                        Width = 1 / expanded_size_ratio,
                    };
                }

                [BackgroundDependencyLoader(true)]
                private void load(OverlayColourProvider? colourProvider, OsuColour colours)
                {
                    Colour = defaultColour = colours.Gray8;
                    hoverColour = colours.GrayF;
                    highlightColour = colourProvider?.Highlight1 ?? colours.Green;
                }

                public override void ResizeTo(float val, int duration = 0, Easing easing = Easing.None)
                {
                    this.ResizeTo(new Vector2(SCROLL_BAR_WIDTH * expanded_size_ratio)
                    {
                        [(int)ScrollDirection] = val
                    }, duration, easing);
                }

                protected override bool OnHover(HoverEvent e)
                {
                    updateVisuals(e);
                    return true;
                }

                protected override void OnHoverLost(HoverLostEvent e)
                {
                    updateVisuals(e);
                }

                protected override bool OnMouseDown(MouseDownEvent e)
                {
                    if (!base.OnMouseDown(e)) return false;

                    capturingMouseDown = true;
                    updateVisuals(e);
                    return true;
                }

                protected override void OnDragEnd(DragEndEvent e)
                {
                    updateVisuals(e);
                    base.OnDragEnd(e);
                }

                protected override void OnMouseUp(MouseUpEvent e)
                {
                    if (e.Button != MouseButton.Left) return;

                    capturingMouseDown = false;
                    updateVisuals(e);
                    base.OnMouseUp(e);
                }

                private void updateVisuals(MouseEvent e)
                {
                    if (capturingMouseDown)
                        box.FadeColour(highlightColour, 100);
                    else if (IsHovered)
                        box.FadeColour(hoverColour, 100);
                    else
                        box.FadeColour(defaultColour, 100);

                    if (IsHovered || IsDragged)
                        box.ResizeWidthTo(1, 300, Easing.OutElasticHalf);
                    else
                        box.ResizeWidthTo(1 / expanded_size_ratio, 200, Easing.OutQuint);
                }
            }

            #endregion
        }
    }
}
