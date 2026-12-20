// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Screens.Select;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Footer
{
    /// <summary>
    /// A pill with the button's name and its icon (see <see cref="HandPill"/>).
    /// </summary>
    public partial class ScreenFooterButton : OsuClickableContainer, IKeyBindingHandler<GlobalAction>
    {
        /// <summary>
        /// If this footer button controls the visibility of an overlay, it will be bound to this bindable.
        /// </summary>
        public readonly Bindable<Visibility> OverlayState = new Bindable<Visibility>();

        /// <summary>
        /// Used to tell whether this button is currently on screen.
        /// <see cref="ScreenFooter"/> controls this to convey when buttons are hidden temporarily via <see cref="ScreenFooter.RegisterActiveOverlayContainer"/>.
        /// </summary>
        public readonly Bindable<Visibility> State = new Bindable<Visibility>(Visibility.Visible);

        public Color4 AccentColour
        {
            set
            {
                icon.Colour = value;
                pill.HighlightColour = value;
            }
        }

        public IconUsage Icon
        {
            set => icon.Icon = value;
        }

        public LocalisableString Text
        {
            get => text.Text;
            set => text.Text = value;
        }

        public new Action? Action
        {
            set
            {
                if (value == null)
                    base.Action = null;
                else
                {
                    base.Action = () =>
                    {
                        if (State.Value != Visibility.Hidden)
                            value.Invoke();
                    };
                }
            }
        }

        private readonly HandPill pill;
        private readonly SpriteText text;
        private readonly SpriteIcon icon;

        protected readonly Container TextContainer;

        public readonly OverlayContainer? Overlay;

        public ScreenFooterButton(OverlayContainer? overlay = null)
        {
            Overlay = overlay;

            AutoSizeAxes = Axes.X;
            Height = HandGeometry.TAB_HEIGHT;

            Child = pill = new HandPill(
                TextContainer = new Container
                {
                    AutoSizeAxes = Axes.Both,
                    Child = text = new OsuSpriteText
                    {
                        Font = HandPill.Font,
                        AlwaysPresent = true
                    }
                },
                icon = new SpriteIcon
                {
                    Size = new Vector2(12),
                });
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (Overlay != null)
                OverlayState.BindTo(Overlay.State);

            OverlayState.BindValueChanged(state => pill.Highlighted = state.NewValue == Visibility.Visible, true);
            Enabled.BindValueChanged(enabled => pill.Alpha = enabled.NewValue ? 1 : 0.5f, true);
        }

        // Only the pill, wherever it moves to. What a button shows around it takes the mouse itself.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => pill.ReceivePositionalInputAt(screenSpacePos);

        public GlobalAction? Hotkey;

        // Taken so a press on the button does not start turning the hand behind it.
        protected override bool OnMouseDown(MouseDownEvent e) => e.Button == MouseButton.Left || base.OnMouseDown(e);

        protected override bool OnClick(ClickEvent e)
        {
            if (Enabled.Value)
                pill.Flash();

            return base.OnClick(e);
        }

        protected override bool OnHover(HoverEvent e)
        {
            pill.Hovered = true;
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e) => pill.Hovered = false;

        public virtual bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Action != Hotkey || e.Repeat) return false;

            TriggerClick();
            return true;
        }

        public virtual void OnReleased(KeyBindingReleaseEvent<GlobalAction> e) { }

        /// <summary>
        /// How far below its place the button comes from and goes to.
        /// </summary>
        private const float transition_distance = 20;

        public void Appear(double delay)
        {
            Content.FinishTransforms();
            Content.MoveToY(transition_distance)
                   .FadeOut()
                   .Delay(delay)
                   .MoveToY(0f, 240, Easing.OutCubic)
                   .FadeIn(240, Easing.OutCubic);
        }

        public void Disappear(double delay, bool expire)
        {
            Content.FinishTransforms();
            Content.Delay(delay)
                   .FadeOut(240, Easing.InOutCubic)
                   .MoveToY(transition_distance, 240, Easing.InOutCubic);

            if (expire)
                this.Delay(Content.LatestTransformEndTime - Time.Current).Expire();
        }
    }
}
