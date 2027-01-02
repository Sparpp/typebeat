// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The part of the main menu that is always where it is with the toolbar away. The rest makes way for the toolbar, like every screen does.
    /// It stays there whatever is done to the background it may be in, too.
    /// </summary>
    [Cached]
    public partial class ToolbarIndependentContainer : Container
    {
        [Resolved]
        private OsuGame? game { get; set; }

        // What all screens fill.
        private Drawable? screens;

        // The area of the screen with the toolbar away and the scale things in it have, both as seen by what makes way for the toolbar.
        private RectangleF area;
        private float areaScale;

        public ToolbarIndependentContainer()
        {
            RelativeSizeAxes = Axes.Both;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            screens = this.FindClosestParent<OsuScreenStack>();
        }

        protected override void Update()
        {
            base.Update();

            if (game == null || screens == null)
                return;

            var offset = game.ScreenOffsetContainer;
            var target = game.ScalingContainerTargetDrawSize;

            var screen = offset.ToLocalSpace(screens.ScreenSpaceDrawQuad).AABBFloat;
            float growth = offset.DrawHeight / Math.Max(1, offset.DrawHeight - offset.Padding.Top);

            area = new RectangleF(screen.X, (screen.Y - offset.Padding.Top) * growth, screen.Width, screen.Height * growth);

            // Screens are scaled to fit the target size, which may take less with the height the toolbar leaves.
            Vector2 fit = Vector2.Divide(screens.DrawSize, target);
            areaScale = screen.Width / screens.DrawWidth * Math.Min(fit.X, fit.Y * growth) / Math.Min(fit.X, fit.Y);
        }

        /// <summary>
        /// Goes back in place. To be called after the screens have made way for the toolbar, or this would be a frame late.
        /// </summary>
        public void UpdatePlace()
        {
            if (game == null || Parent == null || areaScale == 0)
            {
                RelativeSizeAxes = Axes.Both;
                Position = Vector2.Zero;
                Size = Scale = Vector2.One;
                return;
            }

            var offset = game.ScreenOffsetContainer;
            Vector2 topLeft = Parent.ToLocalSpace(offset.ToScreenSpace(area.TopLeft));
            Vector2 bottomRight = Parent.ToLocalSpace(offset.ToScreenSpace(area.BottomRight));

            Position = topLeft;
            Scale = new Vector2((bottomRight.X - topLeft.X) / area.Width * areaScale);
            // Not relative, for the size to be the same whatever the toolbar does.
            RelativeSizeAxes = Axes.None;
            Size = area.Size / areaScale;
        }
    }
}
