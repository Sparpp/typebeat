// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Screens.Footer
{
    public partial class ScreenStackFooter : CompositeDrawable
    {
        /// <summary>
        /// The back button was pressed.
        /// </summary>
        public Action? BackButtonPressed { private get; init; }

        /// <summary>
        /// The (legacy) back button.
        /// </summary>
        public readonly BackButton BackButton;

        /// <summary>
        /// The footer.
        /// </summary>
        public readonly ScreenFooter Footer;

        /// <summary>
        /// The classic song select's footer, shown in place of <see cref="Footer"/> while a screen that uses it
        /// (<see cref="IClassicFooterScreen"/>) is current.
        /// </summary>
        public readonly Select.Legacy.ScreenFooter ClassicFooter;

        /// <summary>Called when the classic footer starts or stops holding the logo, to bring the logo to the front or put it back.</summary>
        public Action<bool>? RequestLogoInFront
        {
            init => ClassicFooter.RequestLogoInFront = value;
        }

        private readonly ScreenFooter.BackReceptor? backReceptor;

        /// <summary>
        /// Whether the legacy back button is currently displayed.
        /// </summary>
        private readonly IBindable<bool> backButtonVisibility = new BindableBool();

        private readonly ScreenStackTracker screenTracker;

        /// <summary>The screen <see cref="Footer"/> has the buttons of.</summary>
        private OsuScreen? buttonsScreen;

        /// <param name="screenStack">The screen stack whose current screen decides what the footer shows.</param>
        /// <param name="backReceptor">Receives the back key binding; the footer makes its own when none is given.</param>
        public ScreenStackFooter(ScreenStack screenStack, ScreenFooter.BackReceptor? backReceptor = null)
        {
            RelativeSizeAxes = Axes.Both;

            this.backReceptor = backReceptor;

            InternalChildren = new Drawable[]
            {
                BackButton = new BackButton(backReceptor)
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    Action = () => BackButtonPressed?.Invoke(),
                },
                Footer = new ScreenFooter(backReceptor)
                {
                    BackButtonPressed = () => BackButtonPressed?.Invoke()
                },
                ClassicFooter = new Select.Legacy.ScreenFooter
                {
                    BackButtonPressed = () => BackButtonPressed?.Invoke()
                },
            };

            screenTracker = new ScreenStackTracker(screenStack);
            screenTracker.ScreenChanged += onScreenChanged;

            backButtonVisibility.ValueChanged += onBackButtonVisibilityChanged;
        }

        private void onScreenChanged(IScreen lastScreen, IScreen newScreen)
        {
            unbindScreen(lastScreen);
            bindScreen(newScreen);
        }

        private void onBackButtonVisibilityChanged(ValueChangedEvent<bool> visible)
        {
            if (visible.NewValue)
                BackButton.Show();
            else
                BackButton.Hide();
        }

        private void unbindScreen(IScreen screen)
        {
            if (screen is not OsuScreen osuScreen)
                return;

            backButtonVisibility.UnbindFrom(osuScreen.BackButtonVisibility);
        }

        private void bindScreen(IScreen screen)
        {
            if (screen is OsuScreen { ShowFooter: true } classicScreen and IClassicFooterScreen classic)
            {
                Footer.BehindContentSlot = null;
                ((BindableBool)backButtonVisibility).Value = false;

                Footer.SetButtons([]);
                Footer.Hide();
                routeBackKey(ClassicFooter.TriggerBack);

                ClassicFooter.Show();

                if (classicScreen.IsLoaded)
                    updateClassicButtons();
                else
                {
                    ClassicFooter.SetButtons([]);
                    classicScreen.OnLoadComplete += _ => updateClassicButtons();
                }

                void updateClassicButtons()
                {
                    var buttons = classic.CreateClassicFooterButtons();

                    classicScreen.LoadComponentsAgainstScreenDependencies(buttons);

                    ClassicFooter.SetButtons(buttons);
                    ClassicFooter.Show();
                }

                return;
            }

            ClassicFooter.SetButtons([]);
            ClassicFooter.Hide();
            routeBackKey(Footer.TriggerBack);

            Footer.BehindContentSlot = (screen as OsuScreen) is { ShowFooter: true } footerScreen ? footerScreen.FooterButtonsBehindContent : null;

            if (screen is not OsuScreen osuScreen)
            {
                ((BindableBool)backButtonVisibility).Value = true;

                Footer.SetButtons([]);
                Footer.Hide();
                return;
            }

            if (osuScreen.ShowFooter)
            {
                // the legacy back button never displays on screens which use the new footer.
                ((BindableBool)backButtonVisibility).Value = false;

                Footer.Show();

                if (osuScreen.IsLoaded)
                    updateFooterButtons();
                else
                {
                    // ensure the current buttons are immediately disabled on screen change (so they can't be pressed).
                    Footer.SetButtons([]);

                    osuScreen.OnLoadComplete += _ => updateFooterButtons();
                }

                void updateFooterButtons()
                {
                    var buttons = osuScreen.CreateFooterButtons();

                    osuScreen.LoadComponentsAgainstScreenDependencies(buttons);

                    Footer.SetButtons(buttons);
                    Footer.Show();

                    buttonsScreen = osuScreen;
                }
            }
            else
            {
                backButtonVisibility.BindTo(osuScreen.BackButtonVisibility);

                Footer.SetButtons([]);
                Footer.Hide();
            }
        }

        protected override void Update()
        {
            base.Update();

            // On a screen's way out the buttons leave from where they were.
            if (buttonsScreen?.IsCurrentScreen() == true)
            {
                Footer.ButtonsTop = buttonsScreen.FooterButtonsTop;
                Footer.ButtonsCoveredTo = buttonsScreen.FooterButtonsCoveredTo;
            }
        }

        // The game's one back key receptor goes to whichever footer is shown (the game's footer took it when it was made).
        private void routeBackKey(Action action)
        {
            if (backReceptor != null)
                backReceptor.OnBackPressed = action;
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            screenTracker.Dispose();
        }

        /// <summary>
        /// Recursively represents a single screen stack and any nested subscreen stack.
        /// </summary>
        private class ScreenStackTracker : IDisposable
        {
            /// <summary>
            /// Invoked when the leading screen changes.
            /// </summary>
            /// <remarks>
            /// This differs from <see cref="ScreenStack.ScreenPushed"/> and <see cref="ScreenStack.ScreenExited"/>
            /// because <c>lastScreen</c> and <c>newScreen</c> may be subscreens of the current screen stack.
            /// <br />
            /// As such, no assumptions may be made as to the relation of screens to this entry's <see cref="ScreenStack"/>.
            /// </remarks>
            public event ScreenChangedDelegate? ScreenChanged;

            /// <summary>
            /// The screen stack tracked by this entry.
            /// </summary>
            private readonly ScreenStack stack;

            /// <summary>
            /// An entry corresponding to the subscreen stack of the current screen, if any.
            /// </summary>
            private ScreenStackTracker? subScreenTracker;

            /// <summary>
            /// The screen which should be bound to the screen footer - the most nested subscreen.
            /// </summary>
            // ReSharper disable once FunctionRecursiveOnAllPaths (TODO: remove after fixed https://youtrack.jetbrains.com/issue/RIDER-135036/Incorrect-recursive-on-all-execution-paths-inspection)
            private IScreen leadingScreen => subScreenTracker?.leadingScreen ?? stack.CurrentScreen;

            public ScreenStackTracker(ScreenStack stack)
            {
                this.stack = stack;

                stack.ScreenPushed += onParentScreenChanged;
                stack.ScreenExited += onParentScreenChanged;
            }

            private void onParentScreenChanged(IScreen lastScreen, IScreen newScreen)
            {
                // The screen which we will be UNBINDING from the screen footer later on.
                IScreen lastLeadingScreen = subScreenTracker?.leadingScreen ?? lastScreen;

                // Subscreens are attached to a parent screen, so when the parent changes the subscreen must also.
                subScreenTracker?.Dispose();
                subScreenTracker = null;

                // Check if we've switched to a screen that has a subscreen.
                if (newScreen is IHasSubScreenStack newStack)
                {
                    subScreenTracker = new ScreenStackTracker(newStack.SubScreenStack);
                    subScreenTracker.ScreenChanged += onSubScreenScreenChanged;
                }

                ScreenChanged?.Invoke(lastLeadingScreen, leadingScreen);
            }

            private void onSubScreenScreenChanged(IScreen lastScreen, IScreen newScreen)
            {
                ScreenChanged?.Invoke(lastScreen, newScreen);
            }

            public void Dispose()
            {
                stack.ScreenPushed -= onParentScreenChanged;
                stack.ScreenExited -= onParentScreenChanged;

                if (subScreenTracker != null)
                {
                    subScreenTracker.ScreenChanged -= onSubScreenScreenChanged;
                    subScreenTracker.Dispose();
                }
            }
        }
    }
}
