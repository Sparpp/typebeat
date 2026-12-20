// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics.Containers;

namespace typebeat.Game.Screens.Select
{
    public partial class FilterControl
    {
        /// <summary>
        /// One of the controls that start with a label, against the right side. Clicking the label narrows the control down to
        /// the label, which goes to the right, and back.
        /// </summary>
        public partial class CollapsibleRow : CompositeDrawable
        {
            // As high as a closed dropdown, so an open menu lies over the rows below instead of pushing them down.
            private const float height = 30;

            /// <summary>
            /// Whether the whole control is shown. Kept while the selection changes.
            /// </summary>
            public readonly BindableBool Expanded = new BindableBool(true);

            /// <summary>
            /// The control's width while it is all shown.
            /// </summary>
            public float ExpandedWidth { get; set; }

            private readonly Func<float> labelWidth;
            private readonly Action<bool> showControl;
            private readonly LabelButton labelButton;

            /// <summary>
            /// From 0 for the label only to 1 for the whole control.
            /// </summary>
            private float progress { get; set; } = 1;

            /// <param name="control">The control, with its label at the left.</param>
            /// <param name="labelWidth">The width of the label.</param>
            /// <param name="showControl">Shows or hides what is to the right of the label.</param>
            public CollapsibleRow(Drawable control, Func<float> labelWidth, Action<bool> showControl)
            {
                this.labelWidth = labelWidth;
                this.showControl = showControl;

                Anchor = Anchor.TopRight;
                Origin = Anchor.TopRight;
                Height = height;

                control.RelativeSizeAxes = Axes.X;

                InternalChildren = new Drawable[]
                {
                    control,
                    labelButton = new LabelButton
                    {
                        RelativeSizeAxes = Axes.Y,
                        Action = Expanded.Toggle,
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                Expanded.BindValueChanged(expanded =>
                {
                    showControl(expanded.NewValue);
                    this.TransformTo(nameof(progress), expanded.NewValue ? 1f : 0f, 300, Easing.OutQuint);
                });
            }

            protected override void Update()
            {
                base.Update();

                labelButton.Width = labelWidth();
                Width = labelButton.Width + (ExpandedWidth - labelButton.Width) * progress;
            }

            /// <summary>
            /// Lies over the label, in front of the control, which would take the click otherwise.
            /// </summary>
            public partial class LabelButton : OsuClickableContainer
            {
                private Box hover = null!;

                [BackgroundDependencyLoader]
                private void load()
                {
                    Masking = true;
                    CornerRadius = 5;

                    Child = hover = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Alpha = 0,
                    };
                }

                protected override bool OnHover(HoverEvent e)
                {
                    hover.FadeTo(0.15f, 300, Easing.OutQuint);
                    base.OnHover(e);
                    return true;
                }

                protected override void OnHoverLost(HoverLostEvent e)
                {
                    hover.FadeOut(300, Easing.OutQuint);
                    base.OnHoverLost(e);
                }
            }
        }
    }
}
