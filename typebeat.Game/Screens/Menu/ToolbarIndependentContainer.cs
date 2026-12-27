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
    /// </summary>
    [Cached]
    public partial class ToolbarIndependentContainer : Container
    {
        /// <summary>
        /// Whether to stay in place. Otherwise this makes way like the rest.
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// How far down the toolbar reaches at the moment, in the space of what is in here.
        /// </summary>
        public float ToolbarBottom => -Y / Scale.Y;

        [Resolved]
        private OsuGame? game { get; set; }

        // The area of the screen with the toolbar away and the scale things in it have, both as seen by what makes way for the toolbar.
        private RectangleF area;
        private float areaScale;

        public ToolbarIndependentContainer()
        {
            RelativeSizeAxes = Axes.Both;
        }

        protected override void Update()
        {
            base.Update();

            if (game == null || Parent == null)
                return;

            var offset = game.ScreenOffsetContainer;
            var target = game.ScalingContainerTargetDrawSize;

            var screen = offset.ToLocalSpace(Parent.ScreenSpaceDrawQuad).AABBFloat;
            float growth = offset.DrawHeight / Math.Max(1, offset.DrawHeight - offset.Padding.Top);

            area = new RectangleF(screen.X, (screen.Y - offset.Padding.Top) * growth, screen.Width, screen.Height * growth);

            // Screens are scaled to fit the target size, which may take less with the height the toolbar leaves.
            Vector2 fit = Vector2.Divide(Parent.DrawSize, target);
            areaScale = screen.Width / Parent.DrawWidth * Math.Min(fit.X, fit.Y * growth) / Math.Min(fit.X, fit.Y);
        }

        /// <summary>
        /// Goes back in place. To be called after the screens have made way for the toolbar, or this would be a frame late.
        /// </summary>
        public void UpdatePlace()
        {
            if (!Enabled || game == null || Parent == null || areaScale == 0)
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
