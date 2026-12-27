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
using typebeat.Game.Overlays.Toolbar;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The main menu: a logo to be looked at, the lyrics of the song that is playing and a row of buttons, which comes out by itself.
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
        /// How far the middle of the logo is below the top of the screen.
        /// </summary>
        private const float logo_y = 130;

        /// <summary>
        /// The least there is from the bottom of the toolbar to the middle of the logo, which does not make way for the toolbar.
        /// </summary>
        private const float logo_clearance = 52;

        /// <summary>
        /// How far the top of the logo's letters is above the middle of the logo.
        /// </summary>
        private const float logo_ascent = 27;

        /// <summary>
        /// Assign the <see cref="OsuLogo"/> which sits above this ButtonSystem's buttons.
        /// It is there to be looked at only: the buttons come out by themselves.
        /// </summary>
        /// <param name="logo">The instance of the logo to be assigned. If null, we are suspending from the screen that uses this ButtonSystem.</param>
        public override void SetOsuLogo(OsuLogo? logo)
        {
            // First, as what it was doing may end with taking it away from here.
            logo?.ClearTransforms(targetMember: nameof(Position));
            logo?.ClearTransforms(targetMember: nameof(Scale));

            base.SetOsuLogo(logo);

            if (logo == null)
                return;

            logo.Action = null;
            logo.Interactive = false;
            // It hangs from the top of the screen instead.
            logo.Visualiser = false;
            logo.Wordmark = true;

            bool returning = State == ButtonSystemState.EnteringMode;
            bool hidden = logo.Alpha == 0;

            // It comes up as the words, and in its place, rather than changing into them on its way there.
            if (returning || hidden)
                logo.FinishTransitions();

            // Coming back from another screen, which had the logo in a place of its own, it only grows.
            logoStartPosition = returning || logo.Parent == null ? logoPosition : logoSpace.ToLocalSpace(logo.Parent.ToScreenSpace(logo.Position * logo.Parent.ChildSize));
            logoStartScale = logo.Scale.X / logoSpace.Scale.X;

            ClearTransforms(targetMember: nameof(logoArrival));
            logoArrival = 0;
            this.TransformTo(nameof(logoArrival), 1f, hidden ? 0 : returning ? 200 : 800, returning ? Easing.OutQuint : Easing.OutExpo);

            // Coming from the intro, it comes down into its place as the buttons come up into theirs.
            ClearTransforms(targetMember: nameof(logoLift));
            logoLift = hidden && !returning ? MainMenuTile.RISE : 0;
            this.TransformTo(nameof(logoLift), 0f, MainMenuTile.RISE_DURATION, Easing.OutQuint);

            PlaceLogo();
        }

        [Resolved]
        private ToolbarIndependentContainer? toolbarIndependentContainer { get; set; }

        /// <summary>
        /// What the logo is placed in. Not this, which moves with the mouse.
        /// </summary>
        private Drawable logoSpace => toolbarIndependentContainer ?? (Drawable)this;

        private float contentScale => ScaleFor(DrawHeight);

        /// <summary>
        /// The scale of what is in the menu on a screen as tall as <paramref name="height"/>.
        /// </summary>
        public static float ScaleFor(float height) => Math.Clamp(height / full_height, 0.1f, 1);

        private Vector2 logoPosition => new Vector2(DrawWidth / 2, Math.Max(logo_y * contentScale, Toolbar.HEIGHT + logo_clearance * contentScale));

        private Vector2 logoStartPosition;
        private float logoStartScale;

        /// <summary>
        /// How far the logo is on its way from where it was to its place, from 0 to 1.
        /// </summary>
        private float logoArrival { get; set; } = 1;

        /// <summary>
        /// How far the logo is above its place.
        /// </summary>
        private float logoLift { get; set; }

        public override void PlaceLogo()
        {
            if (Logo?.Parent == null)
                return;

            Vector2 position = Vector2.Lerp(logoStartPosition, logoPosition, logoArrival) - new Vector2(0, logoLift * contentScale);
            Logo.Position = Vector2.Divide(Logo.Parent.ToLocalSpace(logoSpace.ToScreenSpace(position)), Logo.Parent.ChildSize);

            // On the way to another screen it shrinks.
            if (State != ButtonSystemState.EnteringMode)
                Logo.Scale = new Vector2((logoStartScale + (logo_scale * contentScale - logoStartScale) * logoArrival) * logoSpace.Scale.X);
        }

        private readonly MainMenuTileRow row;
        private readonly MenuLyrics lyrics;

        private MainMenuTile playTile = null!;
        private MainMenuTile backTile = null!;
        private MainMenuTile soloTile = null!;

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
                row = new MainMenuTileRow
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                },
            };
        }

        [Resolved]
        private GameHost host { get; set; } = null!;

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            var topLevel = new List<MainMenuTile>
            {
                new MainMenuTile(ButtonSystemStrings.Settings, string.Empty, OsuIcon.Settings, new Color4(85, 85, 85, 255), _ => OnSettings?.Invoke(), Key.O, Key.S),
                (playTile = new MainMenuTile(ButtonSystemStrings.Play, @"button-play-select", OsuIcon.PlaySquare, new Color4(102, 68, 204, 255), _ => State = ButtonSystemState.Play, Key.P, Key.M, Key.L)),
            };

            // type!beat: Import snaps to the brand's deep lime (#8db12e: the accent itself is too
            // light behind white text); Exit was osu-pink #ee3399, now the website's coral --bad.
            if (OsuGame?.AllowEditing != false)
                topLevel.Add(new MainMenuTile(ButtonSystemStrings.Import, @"button-default-select", OsuIcon.Import, new Color4(141, 177, 46, 255), _ => OnImportLyrics?.Invoke(), Key.I));

            topLevel.Add(new MainMenuTile(ButtonSystemStrings.Browse, @"button-default-select", OsuIcon.Beatmap, new Color4(51, 153, 204, 255), _ => OnBrowse?.Invoke(), Key.B));

            if (host.CanExit)
                topLevel.Add(new MainMenuTile(ButtonSystemStrings.Exit, string.Empty, OsuIcon.CrossCircle, new Color4(255, 106, 90, 255), e => OnExit?.Invoke(e), Key.Q));

            row.AddRow(ButtonSystemState.TopLevel, topLevel, topLevel.Count);

            backTile = new MainMenuTile(ButtonSystemStrings.Back, @"back-to-top", OsuIcon.PrevCircle, new Color4(51, 58, 94, 255), _ => State = ButtonSystemState.TopLevel);
            soloTile = new MainMenuTile(ButtonSystemStrings.Solo, @"button-default-select", OsuIcon.Player, new Color4(102, 68, 204, 255), _ => OnSolo?.Invoke(), Key.P);
            // Realtime rooms only: upstream's multi submenu (quick play, ranked play) and playlists are not offered, so this opens the lounge directly.
            var multiTile = new MainMenuTile(ButtonSystemStrings.Multi, @"button-default-select", OsuIcon.Online, new Color4(94, 63, 186, 255), _ => OpenMultiplayer(), Key.M);

            // From where the first row starts, which has solo come out where play was.
            row.AddRow(ButtonSystemState.Play, new[] { backTile, soloTile, multiTile }, topLevel.Count);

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
                    playTile.TriggerClick();
                    break;

                case ButtonSystemState.Play:
                    soloTile.TriggerClick();
                    break;
            }
        }

        protected override bool GoBack()
        {
            if (State != ButtonSystemState.Play)
                return false;

            StopSamplePlayback();
            backTile.TriggerClick();
            return true;
        }

        public override void StopSamplePlayback()
        {
            foreach (var tile in row)
                tile.StopSamplePlayback();

            Logo?.StopSamplePlayback();
        }

        private ScheduledDelegate? toolbarDelayedAction;

        protected override void UpdateState(ButtonSystemState lastState)
        {
            row.ShowRow(State);

            switch (State)
            {
                case ButtonSystemState.Exit:
                case ButtonSystemState.Initial:
                    toolbarDelayedAction?.Cancel();
                    toolbarDelayedAction = Scheduler.AddDelayed(() => OsuGame?.Toolbar.Hide(), 150);

                    if (lastState == ButtonSystemState.TopLevel)
                        sampleLogoSwoosh?.Play();

                    // The menu fades it out with this.
                    if (State == ButtonSystemState.Exit)
                        this.TransformTo(nameof(logoLift), MainMenuTile.RISE, MainMenuTile.SINK_DURATION, Easing.InQuad);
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

        protected override void Update()
        {
            base.Update();

            row.Scale = lyrics.Scale = new Vector2(contentScale);

            // As far from the bottom of the screen as the logo's letters are from the top. What moves with the mouse is a little larger for it.
            float edge = logoPosition.Y - logo_ascent * contentScale;
            row.Y = (DrawHeight / 2 - edge) / (Parent?.Scale.Y ?? 1) - MainMenuTile.HEIGHT / 2 * contentScale;

            PlaceLogo();
        }
    }
}
