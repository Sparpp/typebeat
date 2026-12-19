// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Overlays;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The heading of one of song select's panels (Details, Ranking), drawn as the chosen tab of the switch between them used to be.
    /// </summary>
    internal partial class SectionHeading : CompositeDrawable
    {
        private readonly LocalisableString text;

        private OsuSpriteText textSprite = null!;
        private Circle strip = null!;

        public SectionHeading(LocalisableString text)
        {
            this.text = text;

            AutoSizeAxes = Axes.X;
            Height = 22;
        }

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            InternalChildren = new Drawable[]
            {
                textSprite = new OsuSpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Text = text,
                    Font = OsuFont.Style.Body.With(weight: FontWeight.SemiBold),
                    Colour = colourProvider.Content1,
                },
                strip = new Circle
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    Height = 2,
                    Colour = colourProvider.Highlight1,
                },
            };
        }

        protected override void Update()
        {
            base.Update();

            strip.Width = textSprite.DrawWidth;
        }
    }
}
