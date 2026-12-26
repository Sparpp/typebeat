// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Graphics;
using osu.Framework.Input.Events;
using osu.Framework.Platform;
using osu.Framework.Threading;
using typebeat.Game.Graphics;
using typebeat.Game.Localisation;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The main menu: a logo to be looked at, the lyrics of the song that is playing and a hand of cards, which comes out by itself.
    /// </summary>
    public partial class ButtonSystem : MenuButtonSystem
    {
        /// <summary>
        /// The height of the screen from which on everything is at its own size. Where there is less, as with a larger UI scale, it is
        /// all smaller.
        /// </summary>
        private const float full_height = 768;

        private const float logo_scale = 0.75f;

        /// <summary>
        /// How far the middle of the logo is below the top of the screen. With the lyrics in the middle of the screen, this leaves the same
        /// space between the logo and the lyrics as between the lyrics and the cards, however high the screen is.
        /// </summary>
        private const float logo_y = 167;

        /// <summary>
        /// Assign the <see cref="OsuLogo"/> which sits above this ButtonSystem's hand of cards.
        /// It is there to be looked at only: the cards come out by themselves.
        /// </summary>
        /// <param name="logo">The instance of the logo to be assigned. If null, we are suspending from the screen that uses this ButtonSystem.</param>
        public override void SetOsuLogo(OsuLogo? logo)
        {
            base.SetOsuLogo(logo);

            if (logo == null)
                return;

            logo.Action = null;
            logo.Interactive = false;
            // It is behind the lyrics instead.
            logo.Visualiser = false;
            logo.ClearTransforms(targetMember: nameof(Position));

            if (State == ButtonSystemState.EnteringMode)
            {
                // Coming back from another screen, which had the logo in a place of its own.
                logo.Position = logoPosition;
                logo.ScaleTo(logo_scale * contentScale, 200, Easing.OutQuint);
            }
            else
                placeLogo();
        }

        private float contentScale => Math.Clamp(DrawHeight / full_height, 0.1f, 1);

        private Vector2 logoPosition => new Vector2(0.5f, logo_y * contentScale / Math.Max(1, DrawHeight));

        private void placeLogo()
        {
            Logo?.MoveTo(logoPosition, 800, Easing.OutExpo);
            Logo?.ScaleTo(logo_scale * contentScale, 800, Easing.OutExpo);
        }

        private readonly MainMenuHand hand;
        private readonly MenuLyrics lyrics;

        private MainMenuCard playCard = null!;
        private MainMenuCard backCard = null!;
        private MainMenuCard soloCard = null!;

        private Sample? sampleLogoSwoosh;

        public ButtonSystem()
        {
            Children = new Drawable[]
            {
                lyrics = new MenuLyrics
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                },
                hand = new MainMenuHand(),
            };
        }

        [Resolved]
        private GameHost host { get; set; } = null!;

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            var topLevel = new List<MainMenuCard>
            {
                new MainMenuCard(ButtonSystemStrings.Settings, string.Empty, OsuIcon.Settings, new Color4(85, 85, 85, 255), _ => OnSettings?.Invoke(), Key.O, Key.S),
                (playCard = new MainMenuCard(ButtonSystemStrings.Play, @"button-play-select", OsuIcon.Logo, new Color4(102, 68, 204, 255), _ => State = ButtonSystemState.Play, Key.P, Key.M, Key.L)),
            };

            // type!beat: Import snaps to the brand's deep lime (#8db12e: the accent itself is too
            // light behind white text); Exit was osu-pink #ee3399, now the website's coral --bad.
            if (OsuGame?.AllowEditing != false)
                topLevel.Add(new MainMenuCard(ButtonSystemStrings.Import, @"button-default-select", OsuIcon.Beatmap, new Color4(141, 177, 46, 255), _ => OnImportLyrics?.Invoke(), Key.I));

            topLevel.Add(new MainMenuCard(ButtonSystemStrings.Browse, @"button-default-select", OsuIcon.Beatmap, new Color4(51, 153, 204, 255), _ => OnBrowse?.Invoke(), Key.B));

            if (host.CanExit)
                topLevel.Add(new MainMenuCard(ButtonSystemStrings.Exit, string.Empty, OsuIcon.CrossCircle, new Color4(255, 106, 90, 255), e => OnExit?.Invoke(e), Key.Q));

            hand.AddHand(ButtonSystemState.TopLevel, playCard, topLevel);

            backCard = new MainMenuCard(ButtonSystemStrings.Back, @"back-to-top", OsuIcon.PrevCircle, new Color4(51, 58, 94, 255), _ => State = ButtonSystemState.TopLevel);
            soloCard = new MainMenuCard(ButtonSystemStrings.Solo, @"button-default-select", OsuIcon.Player, new Color4(102, 68, 204, 255), _ => OnSolo?.Invoke(), Key.P);
            // Realtime rooms only: upstream's multi submenu (quick play, ranked play) and playlists are not offered, so this opens the lounge directly.
            var multiCard = new MainMenuCard(ButtonSystemStrings.Multi, @"button-default-select", OsuIcon.Online, new Color4(94, 63, 186, 255), _ => OpenMultiplayer(), Key.M);

            hand.AddHand(ButtonSystemState.Play, soloCard, new[] { backCard, soloCard, multiCard });

            sampleLogoSwoosh = audio.Samples.Get(@"Menu/osu-logo-swoosh");
        }

        protected override bool Wake()
        {
            if (State != ButtonSystemState.Initial)
                return false;

            State = ButtonSystemState.TopLevel;
            return true;
        }

        // Moves reach this only with nothing open in front of the menu. They keep coming while another window is in use, when nobody is
        // at the game.
        protected override bool OnMouseMove(MouseMoveEvent e)
        {
            if (host.IsActive.Value)
                Wake();

            return base.OnMouseMove(e);
        }

        protected override void Select()
        {
            if (Wake())
                return;

            switch (State)
            {
                case ButtonSystemState.TopLevel:
                    playCard.TriggerClick();
                    break;

                case ButtonSystemState.Play:
                    soloCard.TriggerClick();
                    break;
            }
        }

        protected override bool GoBack()
        {
            if (State != ButtonSystemState.Play)
                return false;

            StopSamplePlayback();
            backCard.TriggerClick();
            return true;
        }

        public override void StopSamplePlayback()
        {
            foreach (var card in hand)
                card.StopSamplePlayback();

            Logo?.StopSamplePlayback();
        }

        private ScheduledDelegate? toolbarDelayedAction;

        protected override void UpdateState(ButtonSystemState lastState)
        {
            hand.ShowHand(State);

            switch (State)
            {
                case ButtonSystemState.Exit:
                case ButtonSystemState.Initial:
                    toolbarDelayedAction?.Cancel();
                    toolbarDelayedAction = Scheduler.AddDelayed(() => OsuGame?.Toolbar.Hide(), 150);

                    if (lastState == ButtonSystemState.TopLevel)
                        sampleLogoSwoosh?.Play();
                    break;

                case ButtonSystemState.TopLevel:
                    if (lastState == ButtonSystemState.Initial)
                    {
                        toolbarDelayedAction?.Cancel();
                        toolbarDelayedAction = Scheduler.AddDelayed(() => OsuGame?.Toolbar.Show(), 200);
                    }

                    break;
            }
        }

        private float lastHeight;

        protected override void Update()
        {
            base.Update();

            if (DrawHeight == lastHeight)
                return;

            hand.Scale = lyrics.Scale = new Vector2(contentScale);

            // The first time round, the logo is on its way already.
            if (lastHeight > 0 && State != ButtonSystemState.Exit && State != ButtonSystemState.EnteringMode)
                placeLogo();

            lastHeight = DrawHeight;
        }
    }
}
