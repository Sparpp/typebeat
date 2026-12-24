// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Screens;
using osu.Framework.Threading;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Screens.Footer;

namespace typebeat.Game.Overlays
{
    public partial class WizardOverlay : ShearedOverlayContainer
    {
        private ScreenStack? stack;

        public ShearedButton? NextButton => DisplayedFooterContent?.NextButton;

        protected int? CurrentStepIndex { get; private set; }

        /// <summary>
        /// The currently displayed screen, if any.
        /// </summary>
        public WizardScreen? CurrentScreen => (WizardScreen?)stack?.CurrentScreen;

        private readonly List<WizardStep> steps = new List<WizardStep>();

        /// <summary>
        /// The index of every step on the screen stack, so going back lands on the step that was actually shown
        /// before, whatever was skipped in between.
        /// </summary>
        private readonly Stack<int> shownSteps = new Stack<int>();

        private Container screenContent = null!;

        private Container content = null!;

        private LoadingSpinner loading = null!;
        private ScheduledDelegate? loadingShowDelegate;

        public bool Completed { get; private set; }

        protected WizardOverlay(OverlayColourScheme scheme)
            : base(scheme)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            MainAreaContent.AddRange(new Drawable[]
            {
                content = new PopoverContainer
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Bottom = 20 },
                    Child = new GridContainer
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        RelativeSizeAxes = Axes.Both,
                        ColumnDimensions = new[]
                        {
                            new Dimension(),
                            new Dimension(minSize: 640, maxSize: 800),
                            new Dimension(),
                        },
                        Content = new[]
                        {
                            new[]
                            {
                                Empty(),
                                new InputBlockingContainer
                                {
                                    Masking = true,
                                    CornerRadius = 14,
                                    RelativeSizeAxes = Axes.Both,
                                    Children = new Drawable[]
                                    {
                                        new Box
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Colour = ColourProvider.Background6,
                                        },
                                        loading = new LoadingSpinner(),
                                        new Container
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Padding = new MarginPadding { Vertical = 20 },
                                            Child = screenContent = new Container { RelativeSizeAxes = Axes.Both, },
                                        },
                                    },
                                },
                                Empty(),
                            },
                        }
                    }
                },
            });
        }

        [Resolved]
        private ScreenFooter footer { get; set; } = null!;

        public new WizardFooterContent? DisplayedFooterContent => base.DisplayedFooterContent as WizardFooterContent;

        public override VisibilityContainer CreateFooterContent()
        {
            var footerContent = new WizardFooterContent
            {
                ShowNextStep = ShowNextStep,
            };

            footerContent.OnLoadComplete += _ => updateButtons();
            return footerContent;
        }

        public override bool OnBackButton()
        {
            if (shownSteps.Count <= 1)
                return false;

            Debug.Assert(stack != null);

            stack.CurrentScreen.Exit();
            shownSteps.Pop();

            // A step that stopped being available after it was shown is passed over on the way back too, as it
            // would be on the way forward now.
            while (shownSteps.Count > 1 && !isAvailable(shownSteps.Peek()))
            {
                stack.CurrentScreen.Exit();
                shownSteps.Pop();
            }

            CurrentStepIndex = shownSteps.Peek();

            updateButtons();
            return true;
        }

        public override bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (!e.Repeat)
            {
                switch (e.Action)
                {
                    case GlobalAction.Select:
                        DisplayedFooterContent?.NextButton.TriggerClick();
                        return true;

                    case GlobalAction.Back:
                        footer.TriggerBack();
                        return false;
                }
            }

            return base.OnPressed(e);
        }

        protected override void Update()
        {
            base.Update();

            if (DisplayedFooterContent is { IsLoaded: true } footerContent && CurrentStepIndex != null)
                footerContent.NextButton.Enabled.Value = CurrentScreen?.CanContinue != false;
        }

        protected override void PopIn()
        {
            base.PopIn();

            content.ScaleTo(0.99f)
                   .ScaleTo(1, 400, Easing.OutQuint);

            if (CurrentStepIndex == null)
                showFirstStep();
        }

        protected override void PopOut()
        {
            base.PopOut();

            content.ScaleTo(0.99f, 400, Easing.OutQuint);

            if (CurrentStepIndex == null)
            {
                stack?.FadeOut(100)
                     .Expire();
            }
        }

        /// <summary>
        /// Adds a step to the end of the wizard.
        /// </summary>
        /// <param name="isAvailable">
        /// Whether the step is to be shown, asked each time the wizard moves past the step before it. An unavailable
        /// step is skipped without a trace: it is never shown, and the next button names the step after it instead.
        /// A step that stops being available while it is shown moves on to the next by itself, and going back passes
        /// over it. Call <see cref="InvalidateSteps"/> when the answer may have changed.
        /// </param>
        protected void AddStep<T>(Func<bool>? isAvailable = null)
            where T : WizardScreen
        {
            steps.Add(new WizardStep(typeof(T), isAvailable));
        }

        /// <summary>
        /// Acts on a change to a step's availability: the step shown moves on if it is no longer available, as if it
        /// had been skipped, and otherwise the next button is refreshed to name the step it now leads to.
        /// </summary>
        protected void InvalidateSteps()
        {
            if (CurrentStepIndex is int current && !isAvailable(current))
            {
                ShowNextStep();
                return;
            }

            updateButtons();
        }

        private bool isAvailable(int index) => steps[index].IsAvailable?.Invoke() != false;

        /// <summary>
        /// The first available step after <paramref name="index"/>, or null when none is left.
        /// </summary>
        private int? nextAvailableStep(int index)
        {
            for (int i = index + 1; i < steps.Count; i++)
            {
                if (isAvailable(i))
                    return i;
            }

            return null;
        }

        private void showFirstStep()
        {
            Debug.Assert(CurrentStepIndex == null);

            screenContent.Child = stack = new ScreenStack
            {
                RelativeSizeAxes = Axes.Both,
            };

            shownSteps.Clear();
            CurrentStepIndex = -1;
            ShowNextStep();
        }

        protected virtual void ShowNextStep()
        {
            Debug.Assert(CurrentStepIndex != null);
            Debug.Assert(stack != null);

            CurrentStepIndex = nextAvailableStep(CurrentStepIndex.Value);

            if (CurrentStepIndex != null)
            {
                shownSteps.Push(CurrentStepIndex.Value);

                var nextScreen = (Screen)Activator.CreateInstance(steps[CurrentStepIndex.Value].Type)!;

                loadingShowDelegate = Scheduler.AddDelayed(() => loading.Show(), 200);
                nextScreen.OnLoadComplete += _ =>
                {
                    loadingShowDelegate?.Cancel();
                    loading.Hide();
                };

                stack.Push(nextScreen);
            }
            else
            {
                shownSteps.Clear();
                Completed = true;
                Hide();
            }

            updateButtons();
        }

        private void updateButtons()
        {
            int? nextStep = CurrentStepIndex == null ? null : nextAvailableStep(CurrentStepIndex.Value);
            DisplayedFooterContent?.UpdateButtons(CurrentStepIndex, CurrentScreen, nextStep == null ? null : steps[nextStep.Value].Type);
        }

        private record WizardStep(Type Type, Func<bool>? IsAvailable);

        public partial class WizardFooterContent : VisibilityContainer
        {
            public ShearedButton NextButton { get; private set; } = null!;

            public Action? ShowNextStep;

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                RelativeSizeAxes = Axes.Both;

                Padding = new MarginPadding { Right = OsuGame.SCREEN_EDGE_MARGIN };

                InternalChild = NextButton = new ShearedButton
                {
                    RelativeSizeAxes = Axes.X,
                    Text = FirstRunSetupOverlayStrings.GetStarted,
                    DarkerColour = colourProvider.Colour3,
                    LighterColour = colourProvider.Colour2,
                    Action = () => ShowNextStep?.Invoke(),
                };
            }

            /// <param name="currentStep">The step shown, or null when none is.</param>
            /// <param name="currentScreen">The screen of that step.</param>
            /// <param name="nextStep">The step the next button leads to, or null when it finishes the wizard.</param>
            public void UpdateButtons(int? currentStep, WizardScreen? currentScreen, Type? nextStep)
            {
                NextButton.Enabled.Value = currentStep != null && currentScreen?.CanContinue != false;

                if (currentStep == null)
                    return;

                if (currentScreen?.NextStepText != null)
                    NextButton.Text = currentScreen.NextStepText.Value;
                else
                {
                    NextButton.Text = nextStep == null
                        ? CommonStrings.Finish
                        : LocalisableString.Interpolate($@"{CommonStrings.Next} ({nextStep.GetLocalisableDescription()})");
                }
            }

            protected override void PopIn()
            {
                this.FadeIn();
            }

            protected override void PopOut()
            {
                this.Delay(400).FadeOut();
            }
        }
    }
}
