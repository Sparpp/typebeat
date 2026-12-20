// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Utils;
using typebeat.Game.Screens.Select;
using osuTK;

namespace typebeat.Game.Screens.Footer
{
    /// <summary>
    /// The footer's buttons, in a row above song select's hand of cards. While an overlay's content is on the footer's bar, they come
    /// down to it: the button of the overlay is what closes it.
    /// </summary>
    public partial class ScreenFooterButtonRow : CompositeDrawable
    {
        private const float above_hand_y = -(HandGeometry.TOP_FROM_BOTTOM + HandGeometry.BUTTONS_LIFT) * HandGeometry.SCALE;

        private readonly FillFlowContainer<ScreenFooterButton> visibleFlow;
        private readonly Container<ScreenFooterButton> hiddenContainer;

        /// <summary>
        /// Whether the buttons belong on the footer's bar.
        /// </summary>
        public bool OnBar { get; set; }

        /// <summary>
        /// How far above the bottom of the screen the middle of the buttons is on the bar.
        /// </summary>
        public float BarMiddle { get; init; }

        public ScreenFooterButtonRow()
        {
            Anchor = Anchor.BottomLeft;
            Origin = Anchor.BottomLeft;
            AutoSizeAxes = Axes.Both;
            Y = above_hand_y;

            InternalChildren = new Drawable[]
            {
                visibleFlow = new FillFlowContainer<ScreenFooterButton>
                {
                    Name = "Visible footer buttons",
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(HandGeometry.TAB_SPACING, 0),
                    AutoSizeAxes = Axes.Both,
                },
                hiddenContainer = new Container<ScreenFooterButton>
                {
                    Name = "Hidden footer buttons",
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    AutoSizeAxes = Axes.Both,
                },
            };
        }

        public IReadOnlyList<ScreenFooterButton> VisibleButtons => visibleFlow.Children;

        /// <summary>
        /// The width the visible buttons take.
        /// </summary>
        public float ButtonsWidth => visibleFlow.LayoutSize.X;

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

            Y = (float)Interpolation.DampContinuously(Y, OnBar ? HandGeometry.TAB_HEIGHT / 2 - BarMiddle : above_hand_y, HandGeometry.SETTLE_HALF_TIME, Math.Abs(Time.Elapsed));
        }
    }
}
