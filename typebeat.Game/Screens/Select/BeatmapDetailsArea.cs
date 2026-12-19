// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Localisation;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The lower part of song select's left wing: the beatmap's details under their heading, scrolling inside the panel
    /// when they are taller than it.
    /// </summary>
    public partial class BeatmapDetailsArea : VisibilityContainer
    {
        public const float HEADER_HEIGHT = 35f;

        private BeatmapMetadataWedge metadataWedge = null!;

        public BeatmapDetailsArea()
        {
            RelativeSizeAxes = Axes.X;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = HEADER_HEIGHT,
                    Padding = new MarginPadding { Left = SongSelect.WEDGE_CONTENT_MARGIN },
                    Child = new SectionHeading(SongSelectStrings.Details)
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Margin = new MarginPadding { Top = 2f },
                    },
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Top = HEADER_HEIGHT },
                    Depth = 1f,
                    Child = new OsuScrollContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        ScrollbarVisible = false,
                        Child = metadataWedge = new BeatmapMetadataWedge(),
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            metadataWedge.Show();
        }

        protected override void PopIn()
        {
            this.MoveToX(0, SongSelect.ENTER_DURATION, Easing.OutQuint)
                .FadeIn(SongSelect.ENTER_DURATION / 3, Easing.In);
        }

        protected override void PopOut()
        {
            this.MoveToX(-150, SongSelect.ENTER_DURATION, Easing.OutQuint)
                .FadeOut(SongSelect.ENTER_DURATION / 3, Easing.In);
        }
    }
}
