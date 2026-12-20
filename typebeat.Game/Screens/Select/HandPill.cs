// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Graphics;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The look of the group tabs and the buttons above song select's hand: a dark pill with some text and something small after it.
    /// </summary>
    public partial class HandPill : CompositeDrawable
    {
        private static readonly Color4 background_colour = Color4Extensions.FromHex(@"141824").Opacity(0.86f);
        private static readonly Color4 content_colour = Color4Extensions.FromHex(@"e8eaf2");
        private static readonly Color4 highlighted_content_colour = Color4Extensions.FromHex(@"08121c");

        /// <summary>
        /// The font of a pill's text.
        /// </summary>
        public static FontUsage Font => OsuFont.GetFont(size: HandGeometry.TAB_TEXT_SIZE, weight: FontWeight.SemiBold);

        private readonly Container pill;
        private readonly Box background;
        private readonly FillFlowContainer content;
        private readonly Box flashLayer;

        private Color4 highlightColour = Color4Extensions.FromHex(@"4EBFFF");

        /// <summary>
        /// The colour the pill fills with while it is <see cref="Highlighted"/>.
        /// </summary>
        public Color4 HighlightColour
        {
            get => highlightColour;
            set
            {
                highlightColour = value;
                updateState();
            }
        }

        private bool highlighted;

        public bool Highlighted
        {
            get => highlighted;
            set
            {
                highlighted = value;
                updateState();
            }
        }

        private bool hovered;

        /// <summary>
        /// Whether the pill is drawn as hovered.
        /// </summary>
        public bool Hovered
        {
            get => hovered;
            set
            {
                hovered = value;
                updateState();
            }
        }

        /// <param name="contents">What the pill shows, from left to right.</param>
        public HandPill(params Drawable[] contents)
        {
            AutoSizeAxes = Axes.X;
            Height = HandGeometry.TAB_HEIGHT;

            foreach (var drawable in contents)
                drawable.Anchor = drawable.Origin = Anchor.CentreLeft;

            InternalChild = pill = new Container
            {
                RelativeSizeAxes = Axes.Y,
                AutoSizeAxes = Axes.X,
                Masking = true,
                CornerRadius = HandGeometry.TAB_HEIGHT / 2,
                BorderThickness = 1,
                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                    content = new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.Y,
                        AutoSizeAxes = Axes.X,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(HandGeometry.TAB_COUNT_SPACING, 0),
                        Padding = new MarginPadding { Horizontal = HandGeometry.TAB_PADDING },
                        Children = contents,
                    },
                    flashLayer = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.White.Opacity(0.9f),
                        Blending = BlendingParameters.Additive,
                        Alpha = 0,
                    },
                }
            };

            updateState();
        }

        /// <summary>
        /// Lights the pill up for a moment.
        /// </summary>
        public void Flash() => flashLayer.FadeOutFromOne(800, Easing.OutQuint);

        private void updateState()
        {
            background.Colour = highlighted ? highlightColour : background_colour;
            content.Colour = highlighted ? highlighted_content_colour : content_colour;

            if (hovered)
                pill.BorderColour = Color4.White.Opacity(0.6f);
            else
                pill.BorderColour = highlighted ? highlightColour : Color4.White.Opacity(0.16f);
        }
    }
}
