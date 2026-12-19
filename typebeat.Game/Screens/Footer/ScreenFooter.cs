// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Mods;
using osuTK;

namespace typebeat.Game.Screens.Footer
{
    public partial class ScreenFooter : OverlayContainer
    {
        /// <summary>
        /// The back button was pressed.
        /// </summary>
        public Action? BackButtonPressed { private get; init; }

        public const int HEIGHT = 50;

        private const float delay_per_button = 30;
        private const double transition_duration = 500;

        // Disable masking because it breaks due to the height of this container being less than the displayed content.
        // The height being set as it is is required for transition purposes.
        public override bool UpdateSubTreeMasking() => false;

        // The footer draws nothing of its own unless an overlay's content is shown on it, so what is behind it stays clickable.
        protected override bool BlockPositionalInput => activeOverlayContent != null;

        private readonly List<OverlayContainer> overlays = new List<OverlayContainer>();

        private Box background = null!;
        private Container buttonsLayer = null!;
        private Container buttonsSpace = null!;
        private FillFlowContainer<ScreenFooterButton> buttonsFlow = null!;
        private Container overlayContentContainer = null!;
        private Container<ScreenFooterButton> hiddenButtonsContainer = null!;

        // TODO: This has some weird update logic local in this class, but it only works for overlay containers.
        // This is not what we want. The footer is to be displayed on *screens* with different colour schemes.
        // It needs to update on screen switch.
        //
        // For now it's locked to Blue to match song select (the most prominent usage).
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        /// <summary>
        /// Where the buttons are shown, at its top centre, when the game provides a place in front of the toolbar.
        /// Without one they are shown at the top centre of the footer's parent.
        /// </summary>
        private readonly Container? buttonsHost;

        /// <summary>
        /// Where the overlay-provided content starts. It keeps the place it had beside the back button that used to sit at the left edge.
        /// </summary>
        private const float buttons_left_offset = OsuGame.SCREEN_EDGE_MARGIN + 300;

        private const float button_spacing = 7;

        public ScreenFooter(BackReceptor? receptor = null, Container? buttonsHost = null)
        {
            this.buttonsHost = buttonsHost;

            RelativeSizeAxes = Axes.X;
            Height = HEIGHT;
            Anchor = Anchor.BottomLeft;
            Origin = Anchor.BottomLeft;

            if (receptor == null)
                Add(receptor = new BackReceptor());

            receptor.OnBackPressed = TriggerBack;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            buttonsLayer = new Container
            {
                Name = "Footer buttons",
                // A column at the right edge of the screen, the first button at the top.
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                X = -OsuGame.SCREEN_EDGE_MARGIN,
                AutoSizeAxes = Axes.X,
                Children = new Drawable[]
                {
                    buttonsFlow = new FillFlowContainer<ScreenFooterButton>
                    {
                        Name = "Visible footer buttons",
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(0, button_spacing),
                        AutoSizeAxes = Axes.Both,
                    },
                    hiddenButtonsContainer = new Container<ScreenFooterButton>
                    {
                        Name = "Hidden footer buttons",
                        AutoSizeAxes = Axes.Both,
                    },
                }
            };

            InternalChildren = new Drawable[]
            {
                // Only shown behind content an overlay puts here (see RegisterActiveOverlayContainer), as the footer holds nothing else.
                background = new Box
                {
                    Name = "Footer background",
                    RelativeSizeAxes = Axes.Both,
                    Colour = colourProvider.Background5,
                    Alpha = 0,
                },
                new GridContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Left = buttons_left_offset },
                    ColumnDimensions = new[]
                    {
                        new Dimension(GridSizeMode.AutoSize),
                        new Dimension(),
                    },
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            // As wide as the visible buttons, which used to sit here, so the overlay-provided content keeps its place.
                            buttonsSpace = new Container
                            {
                                RelativeSizeAxes = Axes.Y,
                            },
                            overlayContentContainer = new Container
                            {
                                Name = "Overlay-provided extra content",
                                RelativeSizeAxes = Axes.Both,
                                Y = -OsuGame.SCREEN_EDGE_MARGIN,
                            },
                        },
                    }
                },
            };

            if (buttonsHost != null)
                buttonsHost.Add(buttonsLayer);
            else
                AddInternal(buttonsLayer);
        }

        protected override void Update()
        {
            base.Update();

            buttonsSpace.Width = buttonsFlow.LayoutSize.X;

            // Without a host the buttons sit half way up the footer's parent, wherever the footer itself is.
            if (buttonsHost == null && Parent != null)
                buttonsLayer.Y = -(Parent.ChildSize.Y / 2 - DrawHeight / 2 + Y);
        }

        protected override void PopIn()
        {
            buttonsLayer.FadeIn(transition_duration / 4, Easing.OutQuint);

            this.MoveToY(0, transition_duration, Easing.OutQuint)
                .FadeIn();
        }

        protected override void PopOut()
        {
            // Really we shouldn't need to do this, but some buttons protrude vertically more than expected
            // (see FooterButtonMods).
            buttonsLayer.FadeOut(transition_duration, Easing.OutQuint);

            this.MoveToY(ScreenFooterButton.HEIGHT, transition_duration, Easing.OutQuint)
                .Then()
                .FadeOut();
        }

        public void SetButtons(IReadOnlyList<ScreenFooterButton> buttons)
        {
            overlays.Clear();

            this.HidePopover();
            hideButtonsPopover();
            clearActiveOverlayContainer();

            var oldButtons = buttonsFlow.ToArray();

            // The column is centred as a whole, so the buttons that stay in place while others hide for an overlay keep their place.
            buttonsLayer.Height = buttons.Sum(b => b.Height) + button_spacing * Math.Max(0, buttons.Count - 1);

            for (int i = 0; i < oldButtons.Length; i++)
            {
                var oldButton = oldButtons[i];
                oldButton.State.Value = Visibility.Hidden;

                buttonsFlow.Remove(oldButton, false);
                hiddenButtonsContainer.Add(oldButton);

                if (buttons.Count > 0)
                    makeButtonDisappearToRight(oldButton, i, oldButtons.Length, true);
                else
                    makeButtonDisappearToBottom(oldButton, i, oldButtons.Length, true);
            }

            for (int i = 0; i < buttons.Count; i++)
            {
                var newButton = buttons[i];

                if (newButton.Overlay != null)
                {
                    newButton.Action = () => showOverlay(newButton.Overlay);
                    overlays.Add(newButton.Overlay);
                }

                Debug.Assert(!newButton.IsLoaded);
                buttonsFlow.Add(newButton);

                int index = i;

                // ensure transforms are added after LoadComplete to not be aborted by the FinishTransforms call.
                newButton.OnLoadComplete += _ =>
                {
                    if (oldButtons.Length > 0)
                        makeButtonAppearFromLeft(newButton, index, buttons.Count, 240);
                    else
                        makeButtonAppearFromBottom(newButton, index);
                };
            }
        }

        public ShearedOverlayContainer? ActiveOverlay { get; private set; }

        private VisibilityContainer? activeOverlayContent;

        private readonly List<ScreenFooterButton> temporarilyHiddenButtons = new List<ScreenFooterButton>();

        public IDisposable RegisterActiveOverlayContainer(ShearedOverlayContainer overlay, out VisibilityContainer? overlayContent)
        {
            if (ActiveOverlay != null)
            {
                throw new InvalidOperationException(@"Cannot set overlay content while one is already present. " +
                                                    $@"The previous overlay ({ActiveOverlay.GetType().Name}) should be hidden first");
            }

            ActiveOverlay = overlay;

            Debug.Assert(temporarilyHiddenButtons.Count == 0);

            var targetButton = buttonsFlow.SingleOrDefault(b => b.Overlay == overlay);

            temporarilyHiddenButtons.AddRange(targetButton != null
                ? buttonsFlow.SkipWhile(b => b != targetButton).Skip(1)
                : buttonsFlow);

            for (int i = temporarilyHiddenButtons.Count - 1; i >= 0; i--)
            {
                var button = temporarilyHiddenButtons[i];
                button.State.Value = Visibility.Hidden;
                buttonsFlow.Remove(button, false);
                hiddenButtonsContainer.Add(button);

                makeButtonDisappearToBottom(button, 0, 0, false);
            }

            updateColourScheme(overlay.ColourProvider.Hue);

            overlayContent = overlay.CreateFooterContent();
            activeOverlayContent = overlayContent;
            var content = overlayContent;

            if (content != null)
            {
                overlayContentContainer.Child = overlay.StraightEdges
                    ? new StraightEdgesContainer { RelativeSizeAxes = Axes.Both, Child = content }
                    : content;
            }

            if (temporarilyHiddenButtons.Count > 0)
                this.Delay(60).Schedule(() => showOverlayContent(content));
            else
                showOverlayContent(content);

            return new InvokeOnDisposal(clearActiveOverlayContainer);
        }

        private void clearActiveOverlayContainer()
        {
            if (ActiveOverlay == null)
                return;

            Debug.Assert(activeOverlayContent != null);

            activeOverlayContent.Hide();
            activeOverlayContent.Expire();
            background.FadeOut(content_transition_out_duration, Easing.OutQuint);

            double timeUntilRun = activeOverlayContent.LatestTransformEndTime - Time.Current;

            for (int i = 0; i < temporarilyHiddenButtons.Count; i++)
            {
                var button = temporarilyHiddenButtons[i];
                button.State.Value = Visibility.Visible;
                hiddenButtonsContainer.Remove(button, false);

                // temporarily bypass autosize on the X axis to prevent the buttons taking space
                // immediately upon being moved back to the flow.
                // this prevents the overlay content jumping to the right during its fade-out.
                button.BypassAutoSizeAxes = Axes.X;
                buttonsFlow.Add(button);

                makeButtonAppearFromBottom(button, 0);
            }

            temporarilyHiddenButtons.Clear();

            updateColourScheme(OverlayColourScheme.Aquamarine.GetHue());

            Scheduler.AddDelayed(() =>
            {
                // overlay content is done displaying, re-enable autosize on all active buttons
                foreach (var button in buttonsFlow)
                    button.BypassAutoSizeAxes = Axes.None;
            }, timeUntilRun);

            activeOverlayContent = null;
            ActiveOverlay = null;
        }

        /// <summary>
        /// How long the background takes to come in with an overlay's content, and to leave with it.
        /// These match the mod select overlay's footer content.
        /// </summary>
        private const double content_transition_in_duration = 400;

        private const double content_transition_out_duration = 200;

        private void showOverlayContent(VisibilityContainer? content)
        {
            if (content == null)
                return;

            content.Show();

            // The overlay may have been closed again before its content was due to come in.
            if (content == activeOverlayContent)
                background.FadeIn(content_transition_in_duration, Easing.OutQuint);
        }

        private void updateColourScheme(int hue)
        {
            colourProvider.ChangeColourScheme(hue);

            background.FadeColour(colourProvider.Background5, 150, Easing.OutQuint);

            foreach (var button in buttonsFlow)
                button.UpdateDisplay();
        }

        private void makeButtonAppearFromLeft(ScreenFooterButton button, int index, int count, float startDelay)
            => button.AppearFromLeft(startDelay + (count - index) * delay_per_button);

        private void makeButtonAppearFromBottom(ScreenFooterButton button, int index)
            => button.AppearFromBottom(index * delay_per_button);

        private void makeButtonDisappearToRight(ScreenFooterButton button, int index, int count, bool expire)
            => button.DisappearToRight((count - index) * delay_per_button, expire);

        private void makeButtonDisappearToBottom(ScreenFooterButton button, int index, int count, bool expire)
            => button.DisappearToBottom((count - index) * delay_per_button, expire);

        /// <summary>
        /// Hides a popover shown by a button, which may be in another popover container than the footer's own (see <see cref="buttonsHost"/>).
        /// </summary>
        private void hideButtonsPopover()
        {
            if (buttonsFlow.FindClosestParent<PopoverContainer>() != null)
                buttonsFlow.HidePopover();
        }

        private void showOverlay(OverlayContainer overlay)
        {
            this.HidePopover();
            hideButtonsPopover();

            foreach (var o in overlays.Where(o => o != overlay))
                o.Hide();

            overlay.ToggleVisibility();
        }

        /// <summary>
        /// Performs a back action, as if the back key binding was pressed: closes the active overlay
        /// if there is one (unless it handles the press itself), otherwise invokes <see cref="BackButtonPressed"/>.
        /// </summary>
        public void TriggerBack()
        {
            if (ActiveOverlay != null)
            {
                if (ActiveOverlay.OnBackButton())
                    return;

                ActiveOverlay.Hide();
                return;
            }

            BackButtonPressed?.Invoke();
        }

        public partial class BackReceptor : Drawable, IKeyBindingHandler<GlobalAction>
        {
            public Action? OnBackPressed;

            public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
            {
                if (e.Repeat)
                    return false;

                switch (e.Action)
                {
                    case GlobalAction.Back:
                        OnBackPressed?.Invoke();
                        return true;
                }

                return false;
            }

            public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
            {
            }
        }
    }
}
