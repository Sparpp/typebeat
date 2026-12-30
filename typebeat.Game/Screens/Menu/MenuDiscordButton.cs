// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Graphics;
using typebeat.Game.Localisation;
using typebeat.Game.Online;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Discord's icon in the bottom left corner of the main menu, which opens the invite to the type!beat server.
    /// </summary>
    public partial class MenuDiscordButton : VisibilityContainer, IHasTooltip
    {
        /// <summary>
        /// The type!beat Discord invite.
        /// </summary>
        public const string URL = @"https://discord.gg/yAR2PDPgBB";

        /// <summary>
        /// From the corner to the middle of the icon, the same as for the cap in the other corner.
        /// </summary>
        private const float distance = 45;

        private const float icon_size = 40;
        private const float rest_alpha = 0.6f;

        private static readonly Color4 blurple = Color4Extensions.FromHex(@"5865f2");

        [Resolved]
        private ILinkHandler? linkHandler { get; set; }

        private readonly SpriteIcon icon;

        private Sample? sampleHover;
        private Sample? sampleClick;

        public LocalisableString TooltipText => MenuTipStrings.JoinDiscord;

        public MenuDiscordButton()
        {
            Size = new Vector2(distance * 2);

            Child = icon = new SpriteIcon
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Size = new Vector2(icon_size),
                Icon = OsuIcon.Discord,
                Alpha = rest_alpha,
            };
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            sampleHover = audio.Samples.Get(@"Menu/button-hover");
            sampleClick = audio.Samples.Get(@"UI/button-select");
        }

        protected override bool OnHover(HoverEvent e)
        {
            sampleHover?.Play();

            icon.FadeTo(1, 200, Easing.OutQuint);
            icon.FadeColour(blurple, 200, Easing.OutQuint);
            icon.ScaleTo(1.15f, 450, Easing.OutBack);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            icon.FadeTo(rest_alpha, 400, Easing.OutQuint);
            icon.FadeColour(Color4.White, 400, Easing.OutQuint);
            icon.ScaleTo(1, 400, Easing.OutQuint);
        }

        protected override bool OnClick(ClickEvent e)
        {
            sampleClick?.Play();
            linkHandler?.HandleLink(URL);
            return true;
        }

        protected override void PopIn() => this.FadeIn(500, Easing.OutQuint);

        protected override void PopOut() => this.FadeOut(200, Easing.OutQuint);
    }
}
