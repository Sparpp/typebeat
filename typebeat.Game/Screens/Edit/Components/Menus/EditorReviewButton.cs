// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.Components.Menus
{
    /// <summary>
    /// The top bar's "review" control, beside the mode tabs: opens the review tray, and says when a review is
    /// being placed or shown.
    /// </summary>
    public partial class EditorReviewButton : OsuClickableContainer, IHasPopover
    {
        private const double transition_length = 500;

        [Resolved]
        private EditorReviewSession session { get; set; } = null!;

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        private Box background = null!;
        private OsuSpriteText label = null!;

        private int shownRevision = -1;

        public EditorReviewButton()
        {
            AutoSizeAxes = Axes.X;
            RelativeSizeAxes = Axes.Y;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Children = new Drawable[]
            {
                background = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = colourProvider.Background2,
                },
                label = new OsuSpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Margin = new MarginPadding(10),
                    Font = OsuFont.TorusAlternate,
                },
            };

            Action = toggleTray;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Reviews belong to an uploaded set; a map that was never uploaded has nothing to show or review.
            if ((editorBeatmap.BeatmapInfo.BeatmapSet?.OnlineID ?? -1) <= 0)
                Hide();
        }

        protected override void Update()
        {
            base.Update();

            if (session.Revision == shownRevision)
                return;

            shownRevision = session.Revision;

            switch (session.Mode.Value)
            {
                case ReviewSessionMode.Placing:
                    label.Text = EditorReviewStrings.ReviewButtonPlacing;
                    break;

                case ReviewSessionMode.Viewing:
                    label.Text = ReviewTrayPopover.AuthorName(session.Selected);
                    break;

                default:
                    label.Text = EditorReviewStrings.ReviewButton;
                    break;
            }

            label.Colour = session.Mode.Value == ReviewSessionMode.None ? colourProvider.Content2 : colourProvider.Highlight1;
        }

        private void toggleTray()
        {
            if (this.FindClosestParent<PopoverContainer>()?.CurrentTarget == this)
            {
                this.HidePopover();
                return;
            }

            session.Refresh();
            this.ShowPopover();
        }

        protected override bool OnHover(HoverEvent e)
        {
            background.FadeColour(colourProvider.Background1, transition_length, Easing.OutQuint);
            return base.OnHover(e);
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            background.FadeColour(colourProvider.Background2, transition_length, Easing.OutQuint);
            base.OnHoverLost(e);
        }

        public Popover GetPopover() => new ReviewTrayPopover();
    }
}
