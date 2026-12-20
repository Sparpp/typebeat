// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.UserInterface;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Where a host (the line list, the review banner, the timeline) shows its <see cref="ReviewFlagPopover"/> from: one
    /// invisible point per host, moved next to whatever was clicked. The popover hangs off this point rather than off a
    /// marker or pin, so redrawing those never closes it; the host may keep moving the point while it is open.
    /// </summary>
    /// <remarks>
    /// Add it straight to the host's own children (not inside padding or a scroll), so the positions it is given map
    /// onto the host.
    /// </remarks>
    public partial class ReviewPopoverAnchor : Drawable, IHasPopover
    {
        /// <summary>What the popover was last opened on.</summary>
        public ReviewFlagTarget? Target { get; private set; }

        /// <summary>Which sides of the point the popover may open on, or null for any (the popover's own choice).</summary>
        public Anchor[]? AllowedSides { get; init; }

        private ReviewFlagPopover? popover;

        public ReviewPopoverAnchor()
        {
            Size = new Vector2(1);
            Origin = Anchor.Centre;
            AlwaysPresent = true;
        }

        /// <summary>Whether this anchor's popover is showing.</summary>
        public bool IsOpen => popover?.State.Value == Visibility.Visible;

        /// <summary>The popover this anchor last showed (test support).</summary>
        public ReviewFlagPopover? Popover => popover;

        /// <summary>
        /// Opens the popover on <paramref name="target"/>, next to <paramref name="near"/>.
        /// </summary>
        public void Open(ReviewFlagTarget target, Drawable near)
        {
            MoveNextTo(near);
            Open(target, Position);
        }

        /// <summary>
        /// Opens the popover on <paramref name="target"/> at <paramref name="position"/> in the host's space.
        /// </summary>
        public void Open(ReviewFlagTarget target, Vector2 position)
        {
            Target = target;
            Position = position;

            this.ShowPopover();
        }

        /// <summary>
        /// Moves the point onto the centre of <paramref name="near"/>, taking an open popover with it.
        /// </summary>
        public void MoveNextTo(Drawable near)
        {
            if (Parent == null)
                return;

            Position = Parent.ToLocalSpace(near.ScreenSpaceDrawQuad.Centre);
        }

        /// <summary>Closes this anchor's popover, if it is showing.</summary>
        public void Close()
        {
            if (IsOpen)
                this.HidePopover();
        }

        public Popover? GetPopover()
        {
            if (Target == null)
                return null;

            popover = new ReviewFlagPopover(Target);

            if (AllowedSides != null)
                popover.AllowableAnchors = AllowedSides;

            return popover;
        }
    }
}
