// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Ranking.Expanded.Statistics
{
    /// <summary>
    /// A statistic among the <see cref="ScoreDetails"/>, with its name above its value.
    /// </summary>
    public partial class StatisticDisplay : CompositeDrawable
    {
        public static readonly Color4 HEADER_COLOUR = Color4Extensions.FromHex(@"b8c7c9");

        public LocalisableString Value
        {
            get => valueText.Text;
            set => valueText.Text = value;
        }

        /// <summary>
        /// The most the value could be. It is smaller than the value and comes after it.
        /// </summary>
        public int Maximum
        {
            set => maximumText.Text = $"/{value}";
        }

        public Color4 HeaderColour
        {
            set => headerText.Colour = value;
        }

        private readonly OsuSpriteText headerText;
        private readonly OsuSpriteText valueText;
        private readonly OsuSpriteText maximumText;

        /// <summary>
        /// Creates a new <see cref="StatisticDisplay"/>.
        /// </summary>
        /// <param name="header">The name of the statistic.</param>
        /// <param name="value">The value of the statistic, if it is known yet.</param>
        public StatisticDisplay(LocalisableString header, LocalisableString value = default)
        {
            AutoSizeAxes = Axes.Both;

            InternalChild = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Children = new Drawable[]
                {
                    headerText = new OsuSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Font = OsuFont.Torus.With(size: 18, weight: FontWeight.SemiBold),
                        Colour = HEADER_COLOUR,
                        Text = header.ToUpper(),
                    },
                    new FillFlowContainer
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Children = new Drawable[]
                        {
                            valueText = new OsuSpriteText
                            {
                                Font = OsuFont.Torus.With(size: 38),
                                Text = value,
                            },
                            maximumText = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                // On the same line as the value.
                                Margin = new MarginPadding { Bottom = 4 },
                                Font = OsuFont.Torus.With(size: 20),
                            },
                        },
                    },
                },
            };
        }
    }
}
