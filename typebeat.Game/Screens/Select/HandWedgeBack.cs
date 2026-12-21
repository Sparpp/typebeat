// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Graphics;
using typebeat.Game.Localisation;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Back, as a wedge (see <see cref="HandWedge"/>): does what the back key does.
    /// </summary>
    public partial class HandWedgeBack : HandWedge
    {
        public HandWedgeBack()
            : base(HandWedgeEntry.Left)
        {
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            Text = CommonStrings.Back;
            Icon = FontAwesome.Solid.ChevronLeft;
            AccentColour = colours.Orange1;
        }
    }
}
