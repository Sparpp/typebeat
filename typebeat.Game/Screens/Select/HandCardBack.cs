// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The back of a card of the hand: diagonal stripes inside a thin inset frame.
    /// </summary>
    public partial class HandCardBack : CompositeDrawable
    {
        private const float stripe_width = 10;

        public HandCardBack()
        {
            Masking = true;
            CornerRadius = HandGeometry.CORNER_RADIUS;

            var dark = Color4Extensions.FromHex(@"1b2134");
            var light = Color4Extensions.FromHex(@"232a40");

            // Large enough to cover the card at any rotation of the stripes.
            float span = new Vector2(HandGeometry.CARD_WIDTH, HandGeometry.CARD_HEIGHT).Length;
            int stripes = (int)(span / stripe_width) + 1;

            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = dark,
                },
                new FillFlowContainer
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(span),
                    Rotation = 45,
                    Direction = FillDirection.Horizontal,
                    ChildrenEnumerable = Enumerable.Range(0, stripes).Select(i => new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = stripe_width,
                        Colour = i % 2 == 0 ? light : dark,
                    }),
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding(10),
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 8,
                        BorderThickness = 2,
                        BorderColour = Color4.White.Opacity(0.16f),
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = 0,
                            AlwaysPresent = true,
                        },
                    },
                },
            };
        }
    }
}
