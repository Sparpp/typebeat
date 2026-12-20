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
    /// The lower part of song select's left wing: the beatmap's details, scrolling inside the panel when they are taller than it.
    /// </summary>
    public partial class BeatmapDetailsArea : VisibilityContainer
    {
        private BeatmapMetadataWedge metadataWedge = null!;

        /// <summary>
        /// The height the details take when none of them need scrolling to.
        /// </summary>
        public float ContentHeight => metadataWedge.DrawHeight;

        public BeatmapDetailsArea()
        {
            RelativeSizeAxes = Axes.X;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChild = new OsuScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = false,
                Child = metadataWedge = new BeatmapMetadataWedge(),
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
