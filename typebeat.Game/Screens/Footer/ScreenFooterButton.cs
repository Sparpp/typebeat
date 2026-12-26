// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Footer
{
    public partial class ScreenFooterButton : OsuClickableContainer, IKeyBindingHandler<GlobalAction>
    {
        public const int CORNER_RADIUS = 10;

        public const int HEIGHT = 75;
        /// <summary>
        /// The button's width before the footer turns it (see <see cref="ScreenFooterButtonRow"/>), so its length down the column. Three
        /// fit, with the spacing between them, in the space two buttons 116 long took, and a little below it (the owner's marked area).
        /// </summary>
        public const int BUTTON_WIDTH = 86;

        /// <summary>
        /// The same for a button in one of two columns (see <see cref="Column"/>): enough for its icon and text.
        /// </summary>
        public const int BUTTON_WIDTH_IN_TWO_COLUMNS = 48;

        /// <summary>
        /// If this footer button controls the visibility of an overlay, it will be bound to this bindable.
        /// </summary>
        public readonly Bindable<Visibility> OverlayState = new Bindable<Visibility>();

        /// <summary>
        /// Used to tell whether this button is currently on screen.
        /// <see cref="ScreenFooter"/> controls this to convey when buttons are hidden temporarily via <see cref="ScreenFooter.RegisterActiveOverlayContainer"/>.
        /// </summary>
        public readonly Bindable<Visibility> State = new Bindable<Visibility>(Visibility.Visible);

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        private Colour4 buttonAccentColour;

        public Colour4 AccentColour
        {
            set
            {
                buttonAccentColour = value;
                bar.Colour = buttonAccentColour;
                icon.Colour = buttonAccentColour;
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

        private readonly Container shearedContent;
        private readonly Container uprightContent;
        private readonly Container sideways;
        private readonly FillFlowContainer sidewaysContent;
        private readonly Container barContainer;

        /// <summary>
        /// How much of the button is out of the screen edge, from its top: the row it is in sets this as it pops out and back
        /// (see <see cref="ScreenFooterButtonRow"/>). The icon and text sit in the middle of that part, and the text shows only as the
        /// button comes out.
        /// </summary>
        public float ShownDepth { get; set; } = ScreenFooterButtonRow.UP_DEPTH;

        /// <summary>
        /// Whether the button is drawn mirrored, as it is at the right edge of the screen: the row it is in sets this (see
        /// <see cref="ScreenFooterButtonRow.AtRightEdge"/>). What has to be readable is mirrored back by <see cref="ReadableScale"/>.
        /// </summary>
        public bool Mirrored { get; set; }

        /// <summary>
        /// The scale that keeps what is upright on the button the right way round, whichever edge the button is at.
        /// </summary>
        protected Vector2 ReadableScale => new Vector2(Mirrored ? -1 : 1, 1);

        private readonly bool straightEdges;

        /// <summary>
        /// Draws the button as a plain rectangle with straight vertical edges instead of sheared.
        /// </summary>
        public bool StraightEdges
        {
            get => straightEdges;
            init
            {
                straightEdges = value;

                Vector2 shear = value ? Vector2.Zero : OsuGame.SHEAR;
                shearedContent.Shear = shear;
                uprightContent.Shear = -shear;
                barContainer.Shear = -shear;
            }
        }

        private int? column;

        /// <summary>
        /// Which of two columns the button stands in, on a screen that has more of them than fit below each other: the one at the edge
        /// of the screen (0) or the one beside it (1). Null for the one column there is otherwise.
        /// </summary>
        public int? Column
        {
            get => column;
            set
            {
                column = value;
                Width = value == null ? BUTTON_WIDTH : BUTTON_WIDTH_IN_TWO_COLUMNS;
                barContainer.Width = Width - bar_margin * 2;
                // All of a button in the second column is in view, so this makes room for the text.
                barContainer.Y = value == 1 ? -CORNER_RADIUS / 2f : -CORNER_RADIUS;
            }
        }

        /// <summary>
        /// How far in from the ends of the button its bar is: as far as when the button was 116 wide and the bar 100.
        /// </summary>
        private const float bar_margin = 8;

        private readonly SpriteText text;
        private readonly SpriteIcon icon;

        protected Container TextContainer;
        private readonly Box bar;
        private readonly Box backgroundBox;
        private readonly Box glowBox;
        private readonly Box flashLayer;

        public readonly OverlayContainer? Overlay;

        public ScreenFooterButton(OverlayContainer? overlay = null)
        {
            Overlay = overlay;

            Size = new Vector2(BUTTON_WIDTH, HEIGHT);

            Children = new Drawable[]
            {
                shearedContent = new Container
                {
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Radius = 4,
                        // Figma says 50% opacity, but it does not match up visually if taken at face value, and looks bad.
                        Colour = Colour4.Black.Opacity(0.25f),
                        Offset = new Vector2(0, 2),
                    },
                    Shear = OsuGame.SHEAR,
                    Masking = true,
                    CornerRadius = CORNER_RADIUS,
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        backgroundBox = new Box
                        {
                            RelativeSizeAxes = Axes.Both
                        },
                        glowBox = new Box
                        {
                            RelativeSizeAxes = Axes.Both
                        },
                        // For elements that should not be sheared.
                        uprightContent = new Container
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Shear = -OsuGame.SHEAR,
                            RelativeSizeAxes = Axes.Both,
                            // The row turns the buttons a quarter turn clockwise, so their tops face out of the left edge of the screen. This
                            // turns the icon and text back upright, over the button as it is seen there: as tall as the button is wide, its top
                            // at the right.
                            Child = sideways = new Container
                            {
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                Rotation = -90,
                                Child = sidewaysContent = new FillFlowContainer
                                {
                                    Anchor = Anchor.CentreRight,
                                    Origin = Anchor.Centre,
                                    AutoSizeAxes = Axes.Both,
                                    Direction = FillDirection.Vertical,
                                    Spacing = new Vector2(0, 4),
                                    Children = new Drawable[]
                                    {
                                        icon = new SpriteIcon
                                        {
                                            Size = new Vector2(16),
                                            Anchor = Anchor.TopCentre,
                                            Origin = Anchor.TopCentre
                                        },
                                        TextContainer = new Container
                                        {
                                            Anchor = Anchor.TopCentre,
                                            Origin = Anchor.TopCentre,
                                            AutoSizeAxes = Axes.Both,
                                            // Its place is kept while it is hidden, so the icon does not move when it shows.
                                            AlwaysPresent = true,
                                            Child = text = new OsuSpriteText
                                            {
                                                Font = OsuFont.TorusAlternate.With(size: 16),
                                                AlwaysPresent = true
                                            }
                                        },
                                    }
                                },
                            },
                        },
                        barContainer = new Container
                        {
                            Shear = -OsuGame.SHEAR,
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.Centre,
                            Y = -CORNER_RADIUS,
                            Size = new Vector2(BUTTON_WIDTH - bar_margin * 2, 5),
                            Masking = true,
                            CornerRadius = 3,
                            Child = bar = new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                            }
                        },
                        flashLayer = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = Colour4.White.Opacity(0.9f),
                            Blending = BlendingParameters.Additive,
                            Alpha = 0,
                        },
                    },
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (Overlay != null)
                OverlayState.BindTo(Overlay.State);

            OverlayState.BindValueChanged(_ => UpdateDisplay());
            Enabled.BindValueChanged(_ => UpdateDisplay(), true);

            FinishTransforms(true);
        }

        protected override void Update()
        {
            base.Update();

            sideways.Size = new Vector2(uprightContent.DrawHeight, uprightContent.DrawWidth);
            sidewaysContent.X = -ShownDepth / 2;
            sidewaysContent.Scale = ReadableScale;
            // Only the icon fits in what is out while the button sits low; the text comes in as it pops out.
            TextContainer.Alpha = Math.Clamp((ShownDepth - ScreenFooterButtonRow.LOW_DEPTH) / (ScreenFooterButtonRow.UP_DEPTH - ScreenFooterButtonRow.LOW_DEPTH), 0, 1);
        }

        // account for shear and buttons temporarily hidden with DisappearToBottom.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => shearedContent.ReceivePositionalInputAt(screenSpacePos);

        public GlobalAction? Hotkey;

        protected override bool OnClick(ClickEvent e)
        {
            if (Enabled.Value)
                Flash();

            return base.OnClick(e);
        }

        protected virtual void Flash() => flashLayer.FadeOutFromOne(800, Easing.OutQuint);

        protected override bool OnHover(HoverEvent e)
        {
            UpdateDisplay();
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e) => UpdateDisplay();

        public virtual bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Action != Hotkey || e.Repeat) return false;

            TriggerClick();
            return true;
        }

        public virtual void OnReleased(KeyBindingReleaseEvent<GlobalAction> e) { }

        public void UpdateDisplay()
        {
            Color4 backgroundColour = OverlayState.Value == Visibility.Visible ? buttonAccentColour : colourProvider.Background3;
            Color4 textColour = OverlayState.Value == Visibility.Visible ? colourProvider.Background6 : colourProvider.Content1;
            Color4 accentColour = OverlayState.Value == Visibility.Visible ? colourProvider.Background6 : buttonAccentColour;

            if (!Enabled.Value)
                backgroundColour = backgroundColour.Darken(1f);
            else if (IsHovered)
                backgroundColour = backgroundColour.Lighten(0.2f);

            backgroundBox.FadeColour(backgroundColour, 150, Easing.OutQuint);

            if (!Enabled.Value)
                textColour = textColour.Opacity(0.6f);

            text.FadeColour(textColour, 150, Easing.OutQuint);
            icon.FadeColour(accentColour, 150, Easing.OutQuint);
            bar.FadeColour(accentColour, 150, Easing.OutQuint);

            glowBox.FadeColour(ColourInfo.GradientVertical(buttonAccentColour.Opacity(0f), buttonAccentColour.Opacity(0.2f)), 150, Easing.OutQuint);
        }

        public void AppearFromBottom(double delay)
        {
            Content.FinishTransforms();
            Content.MoveToY(100f)
                   .FadeOut()
                   .Delay(delay)
                   .MoveToY(0f, 240, Easing.OutCubic)
                   .FadeIn(240, Easing.OutCubic);
        }

        public void DisappearToBottom(double delay, bool expire)
        {
            Content.FinishTransforms();
            Content.Delay(delay)
                   .FadeOut(240, Easing.InOutCubic)
                   .MoveToY(100f, 240, Easing.InOutCubic);

            if (expire)
                this.Delay(Content.LatestTransformEndTime - Time.Current).Expire();
        }
    }
}
