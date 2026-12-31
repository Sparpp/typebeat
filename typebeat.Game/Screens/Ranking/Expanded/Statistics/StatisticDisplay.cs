// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;

namespace typebeat.Game.Screens.Ranking.Expanded.Statistics
{
    /// <summary>
    /// A statistic from the score to be displayed in the <see cref="ExpandedPanelContent"/>.
    /// </summary>
    public abstract partial class StatisticDisplay : CompositeDrawable
    {
        protected SpriteText HeaderText { get; private set; } = null!;

        /// <summary>
        /// The least space left beside the value, both sides together.
        /// </summary>
        private const float content_padding = 6;

        private readonly LocalisableString header;
        private Container contentContainer = null!;
        private Drawable content = null!;

        /// <summary>
        /// Creates a new <see cref="StatisticDisplay"/>.
        /// </summary>
        /// <param name="header">The name of the statistic.</param>
        protected StatisticDisplay(LocalisableString header)
        {
            this.header = header;
            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChild = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Children = new Drawable[]
                {
                    new CircularContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 12,
                        Masking = true,
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = Color4Extensions.FromHex("#222")
                            },
                            HeaderText = new OsuSpriteText
                            {
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                Font = OsuFont.Torus.With(size: 12, weight: FontWeight.SemiBold),
                                Text = header.ToUpper(),
                            }
                        }
                    },
                    contentContainer = new Container
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        AutoSizeAxes = Axes.X,
                        Child = content = CreateContent().With(d =>
                        {
                            d.Anchor = Anchor.Centre;
                            d.Origin = Anchor.Centre;
                            d.Alpha = 0;
                            d.AlwaysPresent = true;
                        }),
                    }
                }
            };
        }

        protected override void Update()
        {
            base.Update();

            // Such as a combo of four digits with the full one beside it.
            content.Scale = new Vector2(content.DrawWidth > 0 ? Math.Min(1, (ChildSize.X - content_padding) / content.DrawWidth) : 1);
            contentContainer.Height = content.DrawHeight;
        }

        /// <summary>
        /// Shows the statistic value.
        /// </summary>
        public virtual void Appear() => content.FadeIn(100);

        /// <summary>
        /// Creates the content for this <see cref="StatisticDisplay"/>.
        /// </summary>
        protected abstract Drawable CreateContent();
    }
}
