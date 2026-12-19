// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Inside a mapset, the card one slot left of its difficulties: the rest of the mapsets as a face down deck.
    /// Activating it comes back out to the mapsets.
    /// </summary>
    public partial class HandCardDeck : HandCard
    {
        private OsuSpriteText countText = null!;

        private int mapsetCount;

        /// <summary>
        /// The number of mapsets the hand shows when coming back out.
        /// </summary>
        public int MapsetCount
        {
            get => mapsetCount;
            set
            {
                mapsetCount = value;

                if (IsLoaded)
                    updateCount();
            }
        }

        protected override bool HasFace => false;

        [BackgroundDependencyLoader]
        private void load()
        {
            Underlay.Children = new Drawable[]
            {
                createSheet(new Vector2(-13, 11), -4.4f),
                createSheet(new Vector2(-7, 5), -2.2f),
            };

            Content.Children = new Drawable[]
            {
                new HandCardBack
                {
                    RelativeSizeAxes = Axes.Both,
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0, 4),
                    Padding = new MarginPadding { Top = 26, Horizontal = 14 },
                    Children = new Drawable[]
                    {
                        new SpriteIcon
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Icon = FontAwesome.Solid.ArrowLeft,
                            Size = new Vector2(26),
                            Margin = new MarginPadding { Bottom = 4 },
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Text = CollectionsStrings.AllBeatmaps,
                            Font = OsuFont.Style.Heading2.With(weight: FontWeight.Bold),
                        },
                        countText = new OsuSpriteText
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Font = OsuFont.Style.Caption1,
                            Alpha = 0.8f,
                        },
                    }
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            updateCount();
        }

        private void updateCount() => countText.Text = mapsetCount.ToLocalisableString(@"N0");

        private static Drawable createSheet(Vector2 offset, float rotation) => new Container
        {
            RelativeSizeAxes = Axes.Both,
            Position = offset,
            Rotation = rotation,
            Masking = true,
            CornerRadius = HandGeometry.CORNER_RADIUS,
            EdgeEffect = new EdgeEffectParameters
            {
                Type = EdgeEffectType.Shadow,
                Colour = Color4.Black.Opacity(0.5f),
                Radius = 22,
                Offset = new Vector2(0, 8),
            },
            Child = new HandCardBack
            {
                RelativeSizeAxes = Axes.Both,
            },
        };

        public override MenuItem[]? ContextMenuItems => null;
    }
}
