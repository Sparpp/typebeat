// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// One flag's mark, in the line list and on the review banner: a small rounded mark in the kind's colour, filled for
    /// must fix and outlined for a suggestion, dimmed once the owner has answered it, with a dot when it was added after
    /// the review's first submission. Its tooltip is the flag's description; clicking it opens the flag.
    /// </summary>
    public partial class ReviewFlagMarker : CompositeDrawable, IHasTooltip
    {
        public const float WIDTH = 8;
        public const float HEIGHT = 16;

        /// <summary>How opaque a flag the owner has answered is drawn.</summary>
        protected const float RESOLVED_ALPHA = 0.35f;

        /// <summary>The key of the flag it was last given (see <see cref="APIMapReviewFlag.Key"/>).</summary>
        public long Key { get; private set; }

        public LocalisableString TooltipText { get; private set; }

        /// <summary>Called when the mark is clicked.</summary>
        public Action<ReviewFlagMarker>? Clicked;

        [Resolved(canBeNull: true)]
        private LyricReviewState? review { get; set; }

        private readonly Container? shape;
        private readonly Box? fill;
        private readonly Circle? dot;

        public ReviewFlagMarker()
            : this(true)
        {
        }

        /// <param name="drawMark">Whether to draw the rounded mark. A subclass drawing its own look passes false and
        /// overrides <see cref="ShowLook"/>.</param>
        protected ReviewFlagMarker(bool drawMark)
        {
            Size = new Vector2(WIDTH, HEIGHT);
            Anchor = Anchor.CentreLeft;
            Origin = Anchor.CentreLeft;

            if (!drawMark)
                return;

            InternalChildren = new Drawable[]
            {
                shape = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 3,
                    BorderThickness = 2,
                    Child = fill = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        AlwaysPresent = true,
                    },
                },
                dot = new Circle
                {
                    Anchor = Anchor.TopRight,
                    Origin = Anchor.Centre,
                    Size = new Vector2(5),
                    Colour = Colour4.White,
                    Alpha = 0,
                },
            };
        }

        /// <summary>
        /// Shows <paramref name="flag"/>. The mark keeps its key and look, never the flag itself.
        /// </summary>
        public void Set(APIMapReviewFlag flag)
        {
            Key = flag.Key;

            var status = ReviewFlags.StatusOf(flag);

            ShowLook(ReviewFlagColours.For(ReviewFlags.KindOf(flag)),
                ReviewFlags.SeverityOf(flag) != ReviewFlagSeverity.Suggestion,
                status == ReviewFlagStatus.Fixed || status == ReviewFlagStatus.WontFix,
                flag.Batch > 1);

            TooltipText = ReviewFlagText.Describe(flag);
        }

        /// <summary>
        /// Draws the flag's look.
        /// </summary>
        /// <param name="colour">The kind's colour.</param>
        /// <param name="filled">Filled for must fix, outlined for a suggestion.</param>
        /// <param name="answered">Whether the owner has answered it, which dims it.</param>
        /// <param name="later">Whether it was added after the review's first submission, which shows a dot.</param>
        protected virtual void ShowLook(Colour4 colour, bool filled, bool answered, bool later)
        {
            if (shape == null || fill == null || dot == null)
                return;

            shape.BorderColour = colour;
            fill.Colour = colour;
            fill.Alpha = filled ? 1 : 0;
            shape.Alpha = answered ? RESOLVED_ALPHA : 1;
            dot.Alpha = later ? 1 : 0;
        }

        /// <summary>What grows while the mark is hovered.</summary>
        protected virtual Drawable Grown => this;

        protected override bool OnHover(HoverEvent e)
        {
            if (review != null)
                review.HoveredMarker = this;

            Grown.ScaleTo(1.25f, 100, Easing.OutQuint);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            Grown.ScaleTo(1, 100, Easing.OutQuint);
        }

        // Taken so a press on the mark never starts anything on what lies beneath it.
        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (review != null)
                review.HoveredMarker = null;

            return true;
        }

        protected override bool OnClick(ClickEvent e)
        {
            Clicked?.Invoke(this);

            // Handled, so the line list row under it neither selects the line nor seeks to it.
            return true;
        }
    }
}
