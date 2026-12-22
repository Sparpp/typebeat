// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Graphics;
using typebeat.Game.Localisation;
using typebeat.Game.Screens.Select;

namespace typebeat.Game.Screens.OnlinePlay
{
    /// <summary>
    /// Freestyle, as a wedge (see <see cref="HandWedge"/>): a click turns it on or off, and it is lit while on.
    /// </summary>
    public partial class HandWedgeFreestyle : HandWedge
    {
        public readonly Bindable<bool> Freestyle = new Bindable<bool>();

        public HandWedgeFreestyle()
            : base(HandWedgeEntry.Right)
        {
            Action = () => Freestyle.Value = !Freestyle.Value;
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            Text = OnlinePlayStrings.FooterButtonFreestyle;
            Icon = FontAwesome.Solid.SlidersH;
            AccentColour = colours.Purple1;
            TooltipText = MultiplayerMatchStrings.FreestyleButtonTooltip;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            Freestyle.BindValueChanged(f => Lit = f.NewValue, true);
        }
    }
}
