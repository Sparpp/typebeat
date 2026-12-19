// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Overlays;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapMetadataWedge
    {
        /// <summary>
        /// The strip under the title panel that drops the tags and the typing pace down, with the same arrow as the dropdowns.
        /// </summary>
        public partial class DropdownButton : OsuClickableContainer
        {
            private const float visible_height = 24;

            public readonly BindableBool Expanded = new BindableBool();

            private Box hover = null!;
            private SpriteIcon chevron = null!;

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                RelativeSizeAxes = Axes.X;

                // The top of the strip is the part of the panel that sits out of sight.
                Height = corner_radius + visible_height;

                Children = new Drawable[]
                {
                    new WedgeBackground(),
                    hover = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colourProvider.Light4,
                        Alpha = 0,
                    },
                    chevron = new SpriteIcon
                    {
                        Anchor = Anchor.TopLeft,
                        Origin = Anchor.Centre,
                        Position = new Vector2(SongSelect.WEDGE_CONTENT_MARGIN + 5, corner_radius + visible_height / 2),
                        Icon = FontAwesome.Solid.ChevronDown,
                        Size = new Vector2(10),
                    },
                };

                Action = Expanded.Toggle;
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                Expanded.BindValueChanged(e => chevron.ScaleTo(e.NewValue ? new Vector2(1f, -1f) : Vector2.One, 300, Easing.OutQuint), true);
                FinishTransforms(true);
            }

            protected override bool OnHover(HoverEvent e)
            {
                hover.FadeTo(0.2f, 300, Easing.OutQuint);
                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                hover.FadeOut(300, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }
    }
}
