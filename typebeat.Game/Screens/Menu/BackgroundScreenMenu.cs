// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Screens;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The sky of the main menu, which stays behind every screen that is opened from there and has no background of its own.
    /// It is always in the same place: it neither follows the cursor nor moves as screens come and go.
    /// </summary>
    public partial class BackgroundScreenMenu : BackgroundScreen
    {
        private const double fade_in_duration = 500;
        private const double fade_out_duration = 3000;

        private ToolbarIndependentContainer place = null!;

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChild = place = new ToolbarIndependentContainer { Child = new MenuSky() };
        }

        /// <summary>
        /// See <see cref="MainMenu.UpdatePlace"/>.
        /// </summary>
        public void UpdatePlace()
        {
            if (place?.Parent != null)
                place.UpdatePlace();
        }

        protected override void Update()
        {
            // Not the base, which leaves some room at the sides to move in.
        }

        public override void OnEntering(ScreenTransitionEvent e) => this.FadeInFromZero(fade_in_duration);

        // There until the next background has faded in over it.
        public override void OnSuspending(ScreenTransitionEvent e) => this.Delay(TRANSITION_LENGTH).FadeTo(1);

        public override void OnResuming(ScreenTransitionEvent e)
        {
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            this.FadeOut(fade_out_duration);
            return false;
        }
    }
}
