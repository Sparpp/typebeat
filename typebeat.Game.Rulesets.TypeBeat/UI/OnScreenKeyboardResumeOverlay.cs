// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Bindables;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using typebeat.Game.Input;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// Shows nothing: it holds a resumed play until the phone's keyboard, closed for the pause, is up again.
    /// </summary>
    public partial class OnScreenKeyboardResumeOverlay : ResumeOverlay
    {
        /// <summary>How long the keyboard takes to slide up once it starts to.</summary>
        private const double slide_time = 300;

        /// <summary>The longest to wait for it to start. It may never, when another keyboard is connected or it floats.</summary>
        private const double longest_wait = 1000;

        protected override LocalisableString Message => string.Empty;

        private readonly TypeBeatPlayfield playfield;
        private readonly IBindable<float> keyboardHeight;

        /// <summary>When to resume, on this overlay's clock.</summary>
        private double resumeAt;

        public OnScreenKeyboardResumeOverlay(TypeBeatPlayfield playfield, IOnScreenKeyboard keyboard)
        {
            this.playfield = playfield;
            keyboardHeight = keyboard.CoveredHeight.GetBoundCopy();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            keyboardHeight.BindValueChanged(height =>
            {
                if (height.OldValue == 0)
                    resumeAt = Time.Current + slide_time;
            });
        }

        protected override void PopIn()
        {
            base.PopIn();

            resumeAt = Time.Current + longest_wait;
            playfield.OpenOnScreenKeyboard();
        }

        protected override void PopOut()
        {
            base.PopOut();
            playfield.CloseOnScreenKeyboardIfPaused();
        }

        protected override void Update()
        {
            base.Update();

            if (State.Value == Visibility.Visible && Time.Current >= resumeAt)
                Resume();
        }
    }
}
