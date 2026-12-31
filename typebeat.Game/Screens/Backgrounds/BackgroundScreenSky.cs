// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Screens.Backgrounds
{
    /// <summary>
    /// The night sky of the main menu.
    /// </summary>
    public partial class BackgroundScreenSky : BackgroundScreen
    {
        private MenuSky sky = null!;

        /// <inheritdoc cref="MenuSky.Whirl"/>
        public void Whirl(Vector2 screenSpacePlace, float share) => sky.Whirl(screenSpacePlace, share);

        /// <inheritdoc cref="MenuSky.StopWhirl"/>
        public void StopWhirl() => sky.StopWhirl();

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = Color4.Black,
                },
                sky = new MenuSky(),
            };
        }
    }
}
