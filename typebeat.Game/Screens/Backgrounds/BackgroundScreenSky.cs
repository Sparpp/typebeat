// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osuTK.Graphics;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Screens.Backgrounds
{
    /// <summary>
    /// The night sky of the main menu.
    /// </summary>
    public partial class BackgroundScreenSky : BackgroundScreen
    {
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
                new MenuSky(),
            };
        }
    }
}
