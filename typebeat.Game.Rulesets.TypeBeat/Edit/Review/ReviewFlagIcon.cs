// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// One flag on a field of the setup or timing screen, or on a screen tab, in the look of the word strip's flags: the
    /// icon font's flag in the kind's colour, solid for must fix and outlined for a suggestion, dimmed once the owner has
    /// answered it, with a dot when it was added after the review's first submission.
    /// </summary>
    /// <remarks>
    /// Placed by its top-right corner. A tab's icons only show, so a press on one goes to the tab beneath.
    /// </remarks>
    public partial class ReviewFlagIcon : ReviewFlagMarker
    {
        private readonly bool takesInput;

        private readonly Container flag;
        private readonly SpriteIcon icon;
        private readonly Circle dot;

        public ReviewFlagIcon(float size, bool takesInput)
            : base(false)
        {
            this.takesInput = takesInput;

            Size = new Vector2(size);
            Anchor = Anchor.TopLeft;
            Origin = Anchor.TopRight;
            Alpha = 0;

            InternalChild = flag = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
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
                        Size = new Vector2(Math.Max(4, size * 0.35f)),
                        Colour = Colour4.White,
                        Alpha = 0,
                    },
                },
            };
        }

        public override bool PropagatePositionalInputSubTree => takesInput && base.PropagatePositionalInputSubTree;

        protected override void ShowLook(Colour4 colour, bool filled, bool answered, bool later)
        {
            icon.Icon = filled ? FontAwesome.Solid.Flag : FontAwesome.Regular.Flag;
            icon.Colour = colour;
            flag.Alpha = answered ? RESOLVED_ALPHA : 1;
            dot.Alpha = later ? 1 : 0;
        }

        // The icon grows about its own centre, so the fan it sits in does not shift.
        protected override bool OnHover(HoverEvent e)
        {
            flag.ScaleTo(1.25f, 100, Easing.OutQuint);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            flag.ScaleTo(1, 100, Easing.OutQuint);
        }
    }
}
