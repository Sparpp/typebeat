// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Graphics;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Select;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay
{
    /// <summary>
    /// The mods each player may choose from, as a wedge (see <see cref="HandWedge"/>). Those mods are on a label at the side of the screen,
    /// above the mods wedge, which stands on this one: clear of the cards. With freestyle on every mod is allowed, so there is nothing to
    /// choose here.
    /// </summary>
    public partial class HandWedgeFreeMods : HandWedge
    {
        private const float label_height = 26;

        public override float ReachUp => HEIGHT * 2 + SPACING * 2 + label_height;

        public readonly Bindable<IReadOnlyList<Mod>> FreeMods = new Bindable<IReadOnlyList<Mod>>([]);
        public readonly Bindable<bool> Freestyle = new Bindable<bool>();

        private Container allowedMods = null!;
        private ModDisplay modDisplay = null!;
        private FooterButtonMods.ModCountText modCount = null!;

        private bool displayVisible;

        public HandWedgeFreeMods()
            : base(HandWedgeEntry.Left)
        {
            // Over the mods wedge.
            ExtraAbove = HEIGHT + SPACING * 2;
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours, OverlayColourProvider colourProvider)
        {
            Text = OnlinePlayStrings.FooterButtonFreemods;
            Icon = FontAwesome.Solid.Users;
            AccentColour = colours.Lime1;
            TooltipText = MultiplayerMatchStrings.FreeModsButtonTooltip;

            // As wide as the wedges, and as they do reaching on past the side of the screen, so only its inner corners are round.
            Extra.Child = allowedMods = new Container
            {
                Name = "Allowed mods",
                Size = new Vector2(WIDTH + CORNER_RADIUS, label_height),
                Margin = new MarginPadding { Left = -CORNER_RADIUS },
                Masking = true,
                CornerRadius = CORNER_RADIUS,
                Alpha = 0,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colourProvider.Background4,
                    },
                    modDisplay = new ModDisplay(showExtendedInformation: true)
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        X = CORNER_RADIUS / 2,
                        Scale = new Vector2(0.5f),
                        Current = { BindTarget = FreeMods },
                        ExpansionMode = ExpansionMode.AlwaysContracted,
                        // Its width is what says whether the count is shown in its place.
                        AlwaysPresent = true,
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Left = CORNER_RADIUS },
                        Child = modCount = new FooterButtonMods.ModCountText
                        {
                            Mods = { BindTarget = FreeMods },
                            StraightEdges = true,
                        },
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Freestyle.BindValueChanged(f =>
            {
                Enabled.Value = !f.NewValue;
                modCount.CustomText = f.NewValue ? ModSelectOverlayStrings.AllMods.ToUpper() : (LocalisableString?)null;
            }, true);
        }

        protected override void Update()
        {
            base.Update();

            // Mod select, while open, shows them itself.
            bool visible = (FreeMods.Value.Count > 0 || Freestyle.Value) && Overlay?.State.Value != Visibility.Visible;

            if (visible != displayVisible)
            {
                displayVisible = visible;
                allowedMods.FadeTo(visible ? 1 : 0, 300, Easing.OutQuint);
            }

            // Mods without a width are still loading. Going by that would flash the count.
            if (!Freestyle.Value && FreeMods.Value.Count > 0 && Precision.AlmostEquals(modDisplay.DrawWidth, 0))
                return;

            // More mods than fit are given as a number, and freestyle as all of them.
            bool counted = Freestyle.Value || modDisplay.DrawWidth * modDisplay.Scale.X > WIDTH - 12;

            modCount.State.Value = counted ? Visibility.Visible : Visibility.Hidden;
            modDisplay.Alpha = counted ? 0 : 1;
        }
    }
}
