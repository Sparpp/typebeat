// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Mods;
using osuTK;

namespace typebeat.Game.Screens.Footer
{
    public partial class ScreenFooter : OverlayContainer, IScreenFooter
    {
        /// <summary>
        /// The back button was pressed.
        /// </summary>
        public Action? BackButtonPressed { private get; init; }

        public const int HEIGHT = 50;

        /// <summary>
        /// Where the buttons start, or the overlay-provided content when there are none. The place they had beside the back button that
        /// used to sit at the left edge.
        /// </summary>
        private const float content_left = OsuGame.SCREEN_EDGE_MARGIN + 300;

        private const float delay_per_button = 30;

        /// <summary>
        /// How far above the middle of the screen's height the column of buttons starts.
        /// </summary>
        private const float column_top_above_middle = (2 * 116 + ScreenFooterButtonRow.SPACING) / 2;
        private const double transition_duration = 500;

        // Disable masking because it breaks due to the height of this container being less than the displayed content.
        // The height being set as it is is required for transition purposes.
        public override bool UpdateSubTreeMasking() => false;

        // The footer draws nothing of its own unless an overlay's content is shown on it, so what is behind it stays clickable.
        protected override bool BlockPositionalInput => activeOverlayContent != null;

        protected override bool BlockScrollInput => activeOverlayContent != null;

        Bindable<Visibility> IScreenFooter.State => State;

        private readonly List<OverlayContainer> overlays = new List<OverlayContainer>();

        private Box background = null!;
        private Container overlayContentContainer = null!;
        private ScreenFooterButtonRow buttonRow = null!;

        private IReadOnlyList<ScreenFooterButton> visibleButtons => buttonRow.VisibleButtons;

        /// <summary>
        /// Where in the current screen's content the buttons are drawn while they sit in (<see cref="OsuScreen.FooterButtonsBehindContent"/>),
        /// or null to draw them in front of the screen. They come in front while out or while an overlay is open.
        /// </summary>
        public Container? BehindContentSlot
        {
            get => behindContentSlot;
            set
            {
                behindContentSlot = value;

                // Straight away rather than next frame: the screen holding the previous one may be on its way out.
                updateButtonsPlacement();
            }
        }

        private Container? behindContentSlot;

        /// <summary>
        /// Draws the buttons, which do not draw themselves (<see cref="Drawable.CreateProxy"/>): from <see cref="frontSlot"/>, where
        /// they would be anyway, or from <see cref="BehindContentSlot"/>. Either way they take input here, in front of the screen,
        /// which makes no difference while they are behind it: the mouse that could reach them is near enough to bring them out.
        /// </summary>
        private Drawable? buttonRowProxy;

        private Container frontSlot = null!;

        /// <summary>
        /// In front of everything on the footer, and so of the overlay whose content it shows: for what a screen keeps where it is while
        /// such an overlay is open, such as the button that closes it. As big as the footer and at the bottom of the screen, though what
        /// is put here may stand anywhere.
        /// </summary>
        public Container InFront { get; private set; } = null!;

        /// <summary>
        /// Where the column of buttons starts on a touch screen, or two columns of them on any, from the top of the screen
        /// (<see cref="OsuScreen.FooterButtonsTop"/>).
        /// </summary>
        public float? ButtonsTop { private get; set; }

        /// <summary>
        /// How far down the screen what may cover the column of buttons reaches (<see cref="OsuScreen.FooterButtonsCoveredTo"/>).
        /// </summary>
        public float? ButtonsCoveredTo { private get; set; }

        /// <summary>
        /// Whether the buttons are out whatever the mouse does.
        /// </summary>
        public bool ButtonsStayOut { private get; set; }

        private Bindable<bool> touchActive = null!;

        // TODO: This has some weird update logic local in this class, but it only works for overlay containers.
        // This is not what we want. The footer is to be displayed on *screens* with different colour schemes.
        // It needs to update on screen switch.
        //
        // For now it's locked to Blue to match song select (the most prominent usage).
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        public ScreenFooter(BackReceptor? receptor = null)
        {
            RelativeSizeAxes = Axes.X;
            Height = HEIGHT;
            Anchor = Anchor.BottomLeft;
            Origin = Anchor.BottomLeft;

            if (receptor == null)
                Add(receptor = new BackReceptor());

            receptor.OnBackPressed = TriggerBack;
        }

        [BackgroundDependencyLoader]
        private void load(SessionStatics statics)
        {
            touchActive = statics.GetBindable<bool>(Static.TouchInputActive);

            InternalChildren = new Drawable[]
            {
                // Only shown behind content an overlay puts here (see RegisterActiveOverlayContainer).
                background = new Box
                {
                    Name = "Footer background",
                    RelativeSizeAxes = Axes.Both,
                    Colour = colourProvider.Background5,
                    Alpha = 0,
                },
                overlayContentContainer = new Container
                {
                    Name = "Overlay-provided extra content",
                    RelativeSizeAxes = Axes.Both,
                    Y = -OsuGame.SCREEN_EDGE_MARGIN,
                },
                buttonRow = new ScreenFooterButtonRow(),
                frontSlot = new Container { RelativeSizeAxes = Axes.Both },
                InFront = new Container { RelativeSizeAxes = Axes.Both },
            };

            frontSlot.Add(buttonRowProxy = buttonRow.CreateProxy());
        }

        protected override void Update()
        {
            base.Update();

            overlayContentContainer.Padding = new MarginPadding { Left = content_left + buttonRow.ButtonsWidth };

            float height = Parent?.DrawHeight ?? DrawHeight;

            // A finger cannot come near the buttons to bring them out. In two columns they have a place of their own.
            buttonRow.StayOut = ButtonsStayOut || touchActive.Value || buttonRow.TwoColumns;

            // The column of buttons down the left edge, from a fixed point above the middle of the screen's height: the top of the
            // column when it held two buttons 116 long, centred. More buttons reach further down, and the column never moves while an
            // overlay hides some of them.
            float top = height / 2 - column_top_above_middle;

            if ((touchActive.Value || buttonRow.TwoColumns) && ButtonsTop is float panelBottom)
                top = panelBottom + ScreenFooterButtonRow.SPACING;

            // Where a panel covers the column, it comes in at the other edge of the screen instead. While something opened from a button
            // is open, the buttons stay at the edge they are at.
            if (ActiveOverlay == null && !buttonRow.AnythingOpen)
                buttonRow.WantsRightEdge = ButtonsCoveredTo > top;

            buttonRow.X = buttonRow.AtRightEdge ? DrawWidth : 0;
            buttonRow.Y = top - height;
            // Smaller where the rest of the height is too short for all of them, as with a room's five buttons and a large interface.
            float scale = Math.Clamp((height - OsuGame.SCREEN_EDGE_MARGIN - top) / Math.Max(1, buttonRow.FullLength), 0.5f, 1);
            // Up is out from the edge, as the row is turned.
            buttonRow.Scale = new Vector2(scale, buttonRow.AtRightEdge ? -scale : scale);

            updateButtonsPlacement();
        }

        private void updateButtonsPlacement()
        {
            if (buttonRowProxy == null)
                return;

            // Until the screen has loaded, its slot is not drawn.
            bool behind = behindContentSlot is { IsLoaded: true } && !buttonRow.Out && ActiveOverlay == null && State.Value == Visibility.Visible;
            var slot = behind ? behindContentSlot! : frontSlot;

            if (buttonRowProxy.Parent == slot)
                return;

            (buttonRowProxy.Parent as Container)?.Remove(buttonRowProxy, false);
            slot.Add(buttonRowProxy);
        }

        /// <summary>
        /// Whether the buttons are being drawn behind the screen's content.
        /// </summary>
        public bool ButtonsBehindScreen => buttonRowProxy != null && buttonRowProxy.Parent != frontSlot;

        protected override void PopIn()
        {
            buttonRow.FadeIn(transition_duration / 4, Easing.OutQuint);

            this.MoveToY(0, transition_duration, Easing.OutQuint)
                .FadeIn();
        }

        protected override void PopOut()
        {
            // Really we shouldn't need to do this, but some buttons protrude vertically more than expected
            // (see FooterButtonMods).
            buttonRow.FadeOut(transition_duration, Easing.OutQuint);

            this.MoveToY(ScreenFooterButton.HEIGHT, transition_duration, Easing.OutQuint)
                .Then()
                .FadeOut();
        }

        public void SetButtons(IReadOnlyList<ScreenFooterButton> buttons)
        {
            overlays.Clear();

            this.HidePopover();
            clearActiveOverlayContainer();

            var oldButtons = visibleButtons.ToArray();

            for (int i = 0; i < oldButtons.Length; i++)
            {
                var oldButton = oldButtons[i];

                buttonRow.HideButton(oldButton);
                oldButton.DisappearToBottom((oldButtons.Length - i) * delay_per_button, true);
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
                buttonRow.AddButton(newButton);

                int index = i;

                // ensure transforms are added after LoadComplete to not be aborted by the FinishTransforms call.
                newButton.OnLoadComplete += _ => newButton.AppearFromBottom((oldButtons.Length > 0 ? 240 : 0) + index * delay_per_button);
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

            var targetButton = visibleButtons.SingleOrDefault(b => b.Overlay == overlay);

            temporarilyHiddenButtons.AddRange(targetButton != null
                ? visibleButtons.SkipWhile(b => b != targetButton).Skip(1)
                : visibleButtons);

            foreach (var button in temporarilyHiddenButtons)
            {
                buttonRow.HideButton(button);
                button.DisappearToBottom(0, false);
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

            foreach (var button in temporarilyHiddenButtons)
            {
                buttonRow.ShowButton(button);

                // temporarily bypass autosize on the X axis to prevent the buttons taking space
                // immediately upon being moved back to the flow.
                // this prevents the overlay content jumping to the right during its fade-out.
                button.BypassAutoSizeAxes = Axes.X;
                button.AppearFromBottom(0);
            }

            temporarilyHiddenButtons.Clear();

            updateColourScheme(OverlayColourScheme.Aquamarine.GetHue());

            Scheduler.AddDelayed(() =>
            {
                // overlay content is done displaying, re-enable autosize on all active buttons
                foreach (var button in visibleButtons)
                    button.BypassAutoSizeAxes = Axes.None;
            }, timeUntilRun);

            activeOverlayContent = null;
            ActiveOverlay = null;
        }

        private void updateColourScheme(int hue)
        {
            colourProvider.ChangeColourScheme(hue);

            background.FadeColour(colourProvider.Background5, 150, Easing.OutQuint);

            foreach (var button in visibleButtons)
                button.UpdateDisplay();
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

        private void showOverlay(OverlayContainer overlay)
        {
            this.HidePopover();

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
