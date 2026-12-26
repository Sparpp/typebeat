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
    /// The lower part of song select's left wing: the beatmap's details, scrolling inside the panel when they are taller than it, or
    /// with the whole wing on a screen that leaves them no room (see <see cref="ScrollsWithWing"/>).
    /// </summary>
    public partial class BeatmapDetailsArea : VisibilityContainer
    {
        private BeatmapMetadataWedge metadataWedge = null!;

        /// <summary>
        /// The height the details take when none of them need scrolling to.
        /// </summary>
        public float ContentHeight => metadataWedge.DrawHeight;

        /// <summary>
        /// Whether the details have their whole height and leave the scrolling to the wing around them.
        /// </summary>
        public bool ScrollsWithWing
        {
            get => scroll.LeavesScrolling;
            set => scroll.LeavesScrolling = value;
        }

        /// <summary>
        /// Whether the tags and the typing pace are dropped down, or on their way.
        /// </summary>
        public bool DropdownOpen => metadataWedge.Expanded;

        private DetailsScrollContainer scroll = null!;

        public BeatmapDetailsArea()
        {
            RelativeSizeAxes = Axes.X;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChild = scroll = new DetailsScrollContainer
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

        private partial class DetailsScrollContainer : OsuScrollContainer
        {
            public bool LeavesScrolling;

            public override bool HandlePositionalInput => !LeavesScrolling && base.HandlePositionalInput;

            public override bool HandleNonPositionalInput => !LeavesScrolling && base.HandleNonPositionalInput;
        }
    }
}
