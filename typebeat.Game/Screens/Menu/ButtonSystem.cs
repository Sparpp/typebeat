// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Threading;
using typebeat.Game.Graphics;
using typebeat.Game.Input;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Toolbar;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The main menu: a logo to be looked at, the lyrics of the song that is playing and a row of buttons, which comes out by itself.
    /// </summary>
    public partial class ButtonSystem : Container, IStateful<ButtonSystemState>, IKeyBindingHandler<GlobalAction>
    {
        public event Action<ButtonSystemState>? StateChanged;

        public Action<UIEvent>? OnExit;
        public Action? OnImportLyrics;
        public Action? OnBrowse;
        public Action? OnSolo;
        public Action? OnMultiplayer;
        public Action? OnSettings;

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

        private readonly IBindable<bool> isIdle = new BindableBool();

        public OsuLogo? Logo { get; private set; }

        /// <summary>
        /// Assign the <see cref="OsuLogo"/> which sits above this ButtonSystem's buttons.
        /// It is there to be looked at only: the buttons come out by themselves.
        /// </summary>
        /// <param name="logo">The instance of the logo to be assigned. If null, we are suspending from the screen that uses this ButtonSystem.</param>
        public void SetOsuLogo(OsuLogo? logo)
        {
            // First, as what it was doing may end with taking it away from here.
            logo?.ClearTransforms(targetMember: nameof(Position));
            logo?.ClearTransforms(targetMember: nameof(Scale));

            Logo = logo;

            if (logo == null)
                return;

            logo.Action = null;
            logo.Interactive = false;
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

        private float contentScale => Math.Clamp(DrawHeight / full_height, 0.1f, 1);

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

        /// <summary>
        /// Puts the logo where it belongs. Called every frame once the screens have made way for the toolbar.
        /// </summary>
        public void PlaceLogo()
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
        private readonly MenuDanmu danmu;

        private MainMenuTile playTile = null!;
        private MainMenuTile backTile = null!;
        private MainMenuTile soloTile = null!;

        private Sample? sampleLogoSwoosh;

        public bool ReturnToTopOnIdle { get; set; } = true;

        public ButtonSystem()
        {
            RelativeSizeAxes = Axes.Both;

            lyrics = new MenuLyrics
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            };

            Children = new Drawable[]
            {
                danmu = new MenuDanmu(lyrics),
                lyrics,
                row = new MainMenuTileRow
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                },
            };
        }

        [Resolved]
        private OsuGame? game { get; set; }

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private LoginOverlay? loginOverlay { get; set; }

        [Resolved]
        private GameHost host { get; set; } = null!;

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, IdleTracker? idleTracker)
        {
            var topLevel = new List<MainMenuTile>
            {
                new MainMenuTile(ButtonSystemStrings.Settings, string.Empty, OsuIcon.Settings, Color4Extensions.FromHex(@"d5d9da"), _ => OnSettings?.Invoke(), Key.O, Key.S),
                (playTile = new MainMenuTile(ButtonSystemStrings.Play, @"button-play-select", OsuIcon.PlaySquare, Color4Extensions.FromHex(@"b9a4ff"), _ => State = ButtonSystemState.Play, Key.P, Key.M, Key.L)),
            };

            if (game?.AllowEditing != false)
                topLevel.Add(new MainMenuTile(ButtonSystemStrings.Import, @"button-default-select", OsuIcon.Import, Color4Extensions.FromHex(@"d9f665"), _ => OnImportLyrics?.Invoke(), Key.I));

            topLevel.Add(new MainMenuTile(ButtonSystemStrings.Browse, @"button-default-select", OsuIcon.Beatmap, Color4Extensions.FromHex(@"8fd0f5"), _ => OnBrowse?.Invoke(), Key.B));

            if (host.CanExit)
                topLevel.Add(new MainMenuTile(ButtonSystemStrings.Exit, string.Empty, OsuIcon.CrossCircle, Color4Extensions.FromHex(@"ff9c90"), e => OnExit?.Invoke(e), Key.Q));

            row.AddRow(ButtonSystemState.TopLevel, topLevel, topLevel.Count);

            backTile = new MainMenuTile(ButtonSystemStrings.Back, @"back-to-top", OsuIcon.PrevCircle, Color4Extensions.FromHex(@"d5d9da"), _ => State = ButtonSystemState.TopLevel);
            soloTile = new MainMenuTile(ButtonSystemStrings.Solo, @"button-default-select", OsuIcon.Player, Color4Extensions.FromHex(@"b9a4ff"), _ => OnSolo?.Invoke(), Key.P);
            // Realtime rooms only: upstream's multi submenu (quick play, ranked play) and playlists are not offered, so this opens the lounge directly.
            var multiTile = new MainMenuTile(ButtonSystemStrings.Multi, @"button-default-select", OsuIcon.Online, Color4Extensions.FromHex(@"a18cf2"), _ => openMultiplayer(), Key.M);

            // From where the first row starts, which has solo come out where play was.
            row.AddRow(ButtonSystemState.Play, new[] { backTile, soloTile, multiTile }, topLevel.Count);

            isIdle.ValueChanged += idle => updateIdleState(idle.NewValue);

            if (idleTracker != null) isIdle.BindTo(idleTracker.IsIdle);

            sampleLogoSwoosh = audio.Samples.Get(@"Menu/tb-logo-swoosh");
        }

        private void openMultiplayer()
        {
            if (api.State.Value != APIState.Online)
            {
                loginOverlay?.Show();
                return;
            }

            OnMultiplayer?.Invoke();
        }

        private void updateIdleState(bool isIdle)
        {
            if (!ReturnToTopOnIdle)
                return;

            if (isIdle && State != ButtonSystemState.Exit && State != ButtonSystemState.EnteringMode)
                State = ButtonSystemState.Initial;
        }

        /// <summary>
        /// Brings the buttons out if they are away, for the player has come back.
        /// </summary>
        /// <returns>Whether the buttons were away.</returns>
        private bool wake()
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
                wake();

            return base.OnMouseMove(e);
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (e.Repeat || e.ControlPressed || e.ShiftPressed || e.AltPressed || e.SuperPressed)
                return false;

            if (e.Key >= Key.F1 && e.Key <= Key.F35)
                return false;

            if (e.Key >= Key.Mute && e.Key <= Key.TrackNext)
                return false;

            switch (e.Key)
            {
                case Key.Escape:
                    return false;
            }

            if (wake())
                return true;

            return base.OnKeyDown(e);
        }

        protected override bool OnJoystickPress(JoystickPressEvent e)
        {
            if (wake())
                return true;

            return base.OnJoystickPress(e);
        }

        protected override bool OnMidiDown(MidiDownEvent e)
        {
            if (wake())
                return true;

            return base.OnMidiDown(e);
        }

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Repeat)
                return false;

            switch (e.Action)
            {
                case GlobalAction.Back:
                    return goBack();

                case GlobalAction.Select:
                    select();
                    return true;

                default:
                    return false;
            }
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        /// <summary>
        /// Triggers the main button of those showing, or brings the buttons out if they are away.
        /// </summary>
        private void select()
        {
            if (wake())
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

        private bool goBack()
        {
            if (State != ButtonSystemState.Play)
                return false;

            StopSamplePlayback();
            backTile.TriggerClick();
            return true;
        }

        public void StopSamplePlayback()
        {
            foreach (var tile in row)
                tile.StopSamplePlayback();

            Logo?.StopSamplePlayback();
        }

        private ButtonSystemState state = ButtonSystemState.Initial;

        public override bool HandleNonPositionalInput => state != ButtonSystemState.Exit;
        public override bool HandlePositionalInput => state != ButtonSystemState.Exit;

        public ButtonSystemState State
        {
            get => state;

            set
            {
                if (state == value) return;

                ButtonSystemState lastState = state;
                state = value;

                Logger.Log($"{nameof(ButtonSystem)}'s state changed from {lastState} to {state}");

                updateState(lastState);

                StateChanged?.Invoke(State);
            }
        }

        private ScheduledDelegate? toolbarDelayedAction;

        private void updateState(ButtonSystemState lastState)
        {
            row.ShowRow(State);

            switch (State)
            {
                case ButtonSystemState.Exit:
                case ButtonSystemState.Initial:
                    toolbarDelayedAction?.Cancel();
                    toolbarDelayedAction = Scheduler.AddDelayed(() => game?.Toolbar.Hide(), 150);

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
                        toolbarDelayedAction = Scheduler.AddDelayed(() => game?.Toolbar.Show(), 200);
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

            // Danmu fly between the logo's letters and the lyrics.
            float bandTop = danmu.ToLocalSpace(logoSpace.ToScreenSpace(new Vector2(0, logoPosition.Y + MenuDanmu.LOGO_CLEARANCE * contentScale))).Y;
            danmu.SetBand(bandTop, DrawHeight / 2 - MenuDanmu.LYRICS_CLEARANCE * contentScale);

            PlaceLogo();
        }
    }

    public enum ButtonSystemState
    {
        Exit,
        Initial,
        TopLevel,
        Play,
        EnteringMode,
    }
}
