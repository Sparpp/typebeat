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
    /// The heading of song select's ranking panel, drawn as the chosen tab of the switch between them used to be.
    /// </summary>
    internal partial class SectionHeading : CompositeDrawable
    {
        private readonly LocalisableString text;
        private readonly OverlayColourProvider? colours;

        private OsuSpriteText textSprite = null!;
        private Circle strip = null!;

        /// <param name="text">The heading.</param>
        /// <param name="colours">The colours to use where the surroundings provide none, as on the game's top bar.</param>
        public SectionHeading(LocalisableString text, OverlayColourProvider? colours = null)
        {
            this.text = text;
            this.colours = colours;

            AutoSizeAxes = Axes.X;
            Height = 22;
        }

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider? surroundingColours)
        {
            var colourProvider = colours ?? surroundingColours ?? new OverlayColourProvider(OverlayColourScheme.Blue);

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
