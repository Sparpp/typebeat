// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Utils;
using osuTK;

namespace typebeat.Game.Screens.Footer
{
    /// <summary>
    /// The footer's buttons, in a row turned a quarter turn clockwise, so it runs down the left edge of the screen with the buttons'
    /// tops facing out of it (the first button at the top; the buttons keep their icon and text upright themselves). They sit in,
    /// with only their tops in view, and pop out while the mouse is near them, or stay out on a touch screen (<see cref="StayOut"/>).
    /// The row's origin, its bottom left before the turn, is the top of the column.
    ///
    /// The column can also stand at the right edge, as a mirror image of itself with the icons and text still readable
    /// (<see cref="WantsRightEdge"/>).
    /// </summary>
    public partial class ScreenFooterButtonRow : CompositeDrawable
    {
        /// <summary>
        /// How much of a button is in view while it sits in: enough for its icon.
        /// </summary>
        public const float LOW_DEPTH = 34;

        /// <summary>
        /// How much of a button is in view while it is out. The rest, its rounded bottom corners, stays out of sight.
        /// </summary>
        public const float UP_DEPTH = ScreenFooterButton.HEIGHT - ScreenFooterButton.CORNER_RADIUS;

        private const float low_height = LOW_DEPTH;

        private const float up_height = UP_DEPTH;

        /// <summary>
        /// How near the mouse has to come to the buttons, to either side of them and above them, for them to pop up.
        /// </summary>
        private const float near_distance = 60;

        private const double pop_half_time = 45;

        /// <summary>
        /// The space between two buttons.
        /// </summary>
        public const float SPACING = 7;

        private readonly Container buttons;
        private readonly ButtonFlow visibleFlow;
        private readonly Container<ScreenFooterButton> hiddenContainer;
        private readonly NearArea nearArea;

        private InputManager inputManager = null!;

        private bool up;

        /// <summary>
        /// How far past the edge the buttons go before they change sides, so their shadow is out of sight as well.
        /// </summary>
        private const float past_edge = 8;

        /// <summary>
        /// Whether the column belongs at the right edge of the screen rather than the left. It leaves at the one before it comes in at
        /// the other (see <see cref="AtRightEdge"/>).
        /// </summary>
        public bool WantsRightEdge { private get; set; }

        /// <summary>
        /// The edge the column is at for now: the footer places and mirrors the row by it.
        /// </summary>
        public bool AtRightEdge { get; private set; }

        /// <summary>
        /// Whether something one of the buttons opened is open.
        /// </summary>
        public bool AnythingOpen => visibleFlow.Any(b => b.OverlayState.Value == Visibility.Visible);

        public ScreenFooterButtonRow()
        {
            Anchor = Anchor.BottomLeft;
            Origin = Anchor.BottomLeft;
            AutoSizeAxes = Axes.Both;
            Rotation = 90;

            InternalChildren = new Drawable[]
            {
                // Behind the buttons, which take the mouse themselves.
                nearArea = new NearArea
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    BypassAutoSizeAxes = Axes.Both,
                    X = -near_distance,
                },
                buttons = new Container
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    AutoSizeAxes = Axes.Both,
                    Y = ScreenFooterButton.HEIGHT - low_height,
                    Children = new Drawable[]
                    {
                        visibleFlow = new ButtonFlow
                        {
                            Name = "Visible footer buttons",
                            Anchor = Anchor.BottomLeft,
                            Origin = Anchor.BottomLeft,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(SPACING, 0),
                            AutoSizeAxes = Axes.Both,
                        },
                        hiddenContainer = new Container<ScreenFooterButton>
                        {
                            Name = "Hidden footer buttons",
                            Anchor = Anchor.BottomLeft,
                            Origin = Anchor.BottomLeft,
                            AutoSizeAxes = Axes.Both,
                        },
                    }
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            inputManager = GetContainingInputManager()!;
        }

        public IReadOnlyList<ScreenFooterButton> VisibleButtons => visibleFlow.Children;

        /// <summary>
        /// The length of two columns of buttons with <paramref name="rows"/> in the longer one.
        /// </summary>
        public static float LengthOfTwoColumns(int rows) => rows * (ScreenFooterButton.BUTTON_WIDTH_IN_TWO_COLUMNS + SPACING) - SPACING;

        /// <summary>
        /// Whether the buttons stand in two columns (see <see cref="ScreenFooterButton.Column"/>).
        /// </summary>
        public bool TwoColumns => allButtons.Any(b => b.Column != null);

        // Without the ones of the screen before, on their way out.
        private IEnumerable<ScreenFooterButton> allButtons => visibleFlow.Concat(hiddenContainer.Where(b => b.LifetimeEnd == double.MaxValue));

        /// <summary>
        /// Whether the buttons are out whatever the mouse does.
        /// </summary>
        public bool StayOut { private get; set; }

        /// <summary>
        /// Whether the buttons are out or on their way, rather than sitting in.
        /// </summary>
        public bool Out => up || buttons.Y < ScreenFooterButton.HEIGHT - low_height - 0.5f;

        /// <summary>
        /// The width the visible buttons take.
        /// </summary>
        public float ButtonsWidth => visibleFlow.LayoutSize.X;

        /// <summary>
        /// The length of the column with all of its buttons, the ones an open overlay hides too.
        /// </summary>
        public float FullLength => TwoColumns
            ? LengthOfTwoColumns(Math.Max(allButtons.Count(b => b.Column == 0), allButtons.Count(b => b.Column == 1)))
            : allButtons.Count() * (ScreenFooterButton.BUTTON_WIDTH + SPACING) - SPACING;

        public void AddButton(ScreenFooterButton button) => visibleFlow.Add(button);

        /// <summary>
        /// Takes a visible button out of the row. It stays where it can be seen leaving.
        /// </summary>
        public void HideButton(ScreenFooterButton button)
        {
            button.State.Value = Visibility.Hidden;
            visibleFlow.Remove(button, false);
            hiddenContainer.Add(button);
        }

        /// <summary>
        /// Puts a hidden button back, at the end of the row.
        /// </summary>
        public void ShowButton(ScreenFooterButton button)
        {
            button.State.Value = Visibility.Visible;
            hiddenContainer.Remove(button, false);
            visibleFlow.Add(button);
        }

        protected override void Update()
        {
            base.Update();

            nearArea.Size = visibleFlow.Count == 0 ? Vector2.Zero : new Vector2(ButtonsWidth + near_distance * 2, up_height + near_distance);

            // The button of an open overlay is what closes it, on the bar with the overlay's other controls.
            if (StayOut || AnythingOpen)
                up = true;
            // Not while something is being dragged past.
            else if (!inputManager.CurrentState.Mouse.Buttons.HasAnyButtonPressed)
                up = nearArea.IsHovered || visibleFlow.Any(b => b.IsHovered);

            bool leaving = AtRightEdge != WantsRightEdge;

            if (leaving)
                up = false;

            float target = leaving ? ScreenFooterButton.HEIGHT + past_edge : ScreenFooterButton.HEIGHT - (up ? up_height : low_height);
            buttons.Y = (float)Interpolation.DampContinuously(buttons.Y, target, pop_half_time, Math.Abs(Time.Elapsed));

            if (leaving && buttons.Y > target - 1)
                AtRightEdge = WantsRightEdge;

            float shown = Math.Max(0, ScreenFooterButton.HEIGHT - buttons.Y);

            foreach (var button in visibleFlow.Concat(hiddenContainer))
            {
                button.ShownDepth = shown;
                button.Mirrored = AtRightEdge;
            }
        }

        /// <summary>
        /// A row, or the two that make <see cref="TwoColumns"/>. With nothing left at the edge of the screen, as while the overlay of a
        /// button in the other column is open, that column takes its place, which the overlays leave free.
        /// </summary>
        private partial class ButtonFlow : FillFlowContainer<ScreenFooterButton>
        {
            protected override IEnumerable<Vector2> ComputeLayoutPositions()
            {
                if (Children.All(b => b.Column == null))
                    return base.ComputeLayoutPositions();

                int atTheEdge = Children.Min(b => b.Column ?? 0);

                return FlowingChildren.OfType<ScreenFooterButton>().Select(button =>
                {
                    int row = FlowingChildren.OfType<ScreenFooterButton>().TakeWhile(b => b != button).Count(b => b.Column == button.Column);

                    // Up, which the turn makes to the right.
                    return new Vector2(row * (button.Width + SPACING), -((button.Column ?? 0) - atTheEdge) * (ScreenFooterButton.HEIGHT + SPACING));
                }).ToArray();
            }
        }

        /// <summary>
        /// Knows whether the mouse is in it with nothing in front of it. Takes nothing from what is behind it.
        /// </summary>
        private partial class NearArea : Drawable
        {
            public override bool HandlePositionalInput => true;
        }
    }
}
