// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Logging;
using typebeat.Game.Input;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using osuTK.Input;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The main menu's buttons and what they do to the logo: <see cref="ButtonSystem"/>, or the classic <see cref="Legacy.ButtonSystem"/>.
    /// </summary>
    public abstract partial class MenuButtonSystem : Container, IStateful<ButtonSystemState>, IKeyBindingHandler<GlobalAction>
    {
        public event Action<ButtonSystemState>? StateChanged;

        public Action<UIEvent>? OnExit;
        public Action? OnImportLyrics;
        public Action? OnBrowse;
        public Action? OnSolo;
        public Action? OnMultiplayer;
        public Action? OnSettings;

        public bool ReturnToTopOnIdle { get; set; } = true;

        private readonly IBindable<bool> isIdle = new BindableBool();

        [Resolved]
        protected OsuGame? OsuGame { get; private set; }

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private LoginOverlay? loginOverlay { get; set; }

        protected MenuButtonSystem()
        {
            RelativeSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load(IdleTracker? idleTracker)
        {
            isIdle.ValueChanged += idle => updateIdleState(idle.NewValue);

            if (idleTracker != null) isIdle.BindTo(idleTracker.IsIdle);
        }

        public OsuLogo? Logo { get; private set; }

        /// <summary>
        /// Assign the <see cref="OsuLogo"/> that this should manage the position of.
        /// </summary>
        /// <param name="logo">The instance of the logo to be assigned. If null, we are suspending from the screen that uses this.</param>
        public virtual void SetOsuLogo(OsuLogo? logo) => Logo = logo;

        /// <summary>
        /// Called every frame once the screens have made way for the toolbar, to put the logo where it belongs.
        /// </summary>
        public virtual void PlaceLogo()
        {
        }

        public abstract void StopSamplePlayback();

        /// <summary>
        /// Brings the buttons out if they are away, for the player has come back.
        /// </summary>
        /// <returns>Whether the buttons were away.</returns>
        protected abstract bool Wake();

        /// <summary>
        /// Triggers the main button of those showing, or brings the buttons out if they are away.
        /// </summary>
        protected abstract void Select();

        /// <returns>Whether there was a step to go back from.</returns>
        protected abstract bool GoBack();

        protected abstract void UpdateState(ButtonSystemState lastState);

        protected void OpenMultiplayer()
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

            if (Wake())
                return true;

            return base.OnKeyDown(e);
        }

        protected override bool OnJoystickPress(JoystickPressEvent e)
        {
            if (Wake())
                return true;

            return base.OnJoystickPress(e);
        }

        protected override bool OnMidiDown(MidiDownEvent e)
        {
            if (Wake())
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
                    return GoBack();

                case GlobalAction.Select:
                    Select();
                    return true;

                default:
                    return false;
            }
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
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

                UpdateState(lastState);

                StateChanged?.Invoke(State);
            }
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
