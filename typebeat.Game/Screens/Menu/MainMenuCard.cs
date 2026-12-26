// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// One button of the main menu, a card of its hand (see <see cref="MainMenuHand"/>): its name along the top, and its icon on a
    /// block of its colour. Clicked, or triggered by one of its keys, while it is in the hand.
    /// </summary>
    public partial class MainMenuCard : Container
    {
        public const float WIDTH = 128;
        public const float HEIGHT = 184;

        /// <summary>
        /// How far the card rises out of the hand when pointed at.
        /// </summary>
        public const float HOVER_LIFT = 14;

        private const float corner_radius = 8;
        private const float block_margin = 9;
        private const float block_top = 36;
        private const float block_height = 88;

        private static readonly Color4 edge_colour = Color4.White.Opacity(0.1f);
        private static readonly Color4 edge_colour_hovered = Color4.White.Opacity(0.55f);

        public readonly Key[] TriggerKeys;

        private readonly string sampleName;
        private readonly Action<UIEvent> clickAction;

        private readonly Container body;
        private readonly Container edge;
        private readonly SpriteIcon icon;
        private readonly Box flash;

        private Sample? sampleClick;
        private Sample? sampleHover;
        private SampleChannel? sampleChannel;

        /// <summary>
        /// Whether the card is in the hand, or on its way there.
        /// </summary>
        public bool InHand { get; private set; }

        /// <summary>
        /// Where the middle of the card is while it is in the hand, from the middle of the bottom of the hand.
        /// </summary>
        public Vector2 HandPosition;

        /// <summary>
        /// How far the card is turned while it is in the hand, in degrees.
        /// </summary>
        public float HandRotation;

        // Below the bottom of the screen, a little closer to the others.
        private Vector2 awayPosition => new Vector2(HandPosition.X * 0.5f, HEIGHT);

        // From the moment it is on its way, for its keys to work without waiting for the animation.
        public override bool IsPresent => base.IsPresent || InHand;

        public override bool HandlePositionalInput => InHand;
        public override bool HandleNonPositionalInput => InHand;

        // Also where the card is without its lift, so that it doesn't rise away from under the cursor.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) =>
            base.ReceivePositionalInputAt(screenSpacePos) || body.ReceivePositionalInputAt(screenSpacePos);

        public MainMenuCard(LocalisableString text, string sampleName, IconUsage symbol, Color4 colour, Action<UIEvent> clickAction, params Key[] triggerKeys)
        {
            this.sampleName = sampleName;
            this.clickAction = clickAction;
            TriggerKeys = triggerKeys;

            Size = new Vector2(WIDTH, HEIGHT);
            Anchor = Anchor.BottomCentre;
            Origin = Anchor.Centre;
            Alpha = 0;

            Child = body = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Children = new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = corner_radius,
                        EdgeEffect = new EdgeEffectParameters
                        {
                            Type = EdgeEffectType.Shadow,
                            Colour = Color4.Black.Opacity(0.5f),
                            Radius = 13,
                            Offset = new Vector2(0, 5),
                        },
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = Color4Extensions.FromHex(@"1a1f2e"),
                            },
                            new TruncatingSpriteText
                            {
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.Centre,
                                Y = block_top / 2 + 1,
                                MaxWidth = WIDTH - block_margin * 2,
                                ShowTooltip = false,
                                Font = OsuFont.GetFont(size: 20, weight: FontWeight.SemiBold),
                                Text = text,
                            },
                            new Container
                            {
                                RelativeSizeAxes = Axes.X,
                                Height = block_height,
                                Y = block_top,
                                Padding = new MarginPadding { Horizontal = block_margin },
                                Child = new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Masking = true,
                                    CornerRadius = 5,
                                    Children = new Drawable[]
                                    {
                                        new Box
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Colour = colour,
                                        },
                                        icon = new SpriteIcon
                                        {
                                            Anchor = Anchor.Centre,
                                            Origin = Anchor.Centre,
                                            Size = new Vector2(36),
                                            Shadow = true,
                                            Icon = symbol,
                                        },
                                    }
                                }
                            },
                            flash = new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Blending = BlendingParameters.Additive,
                                Colour = Color4.White,
                                Alpha = 0,
                            },
                        }
                    },
                    edge = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = corner_radius,
                        BorderThickness = 1.5f,
                        BorderColour = edge_colour,
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = 0,
                            AlwaysPresent = true,
                        },
                    },
                }
            };
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            sampleHover = audio.Samples.Get(@"Menu/button-hover");
            sampleClick = audio.Samples.Get(!string.IsNullOrEmpty(sampleName) ? $@"Menu/{sampleName}" : @"UI/button-select");
        }

        /// <summary>
        /// Brings the card up into the hand.
        /// </summary>
        /// <param name="delay">How long to wait before it starts to move.</param>
        public void Deal(double delay)
        {
            if (InHand)
                return;

            InHand = true;

            ClearTransforms();

            if (Alpha == 0)
            {
                Position = awayPosition;
                Rotation = 0;
                Alpha = 1;
            }

            this.Delay(delay)
                .MoveTo(HandPosition, 600, Easing.OutQuint)
                .RotateTo(HandRotation, 600, Easing.OutQuint);
        }

        /// <summary>
        /// Takes the card out of the hand, down off the screen.
        /// </summary>
        public void PutAway()
        {
            if (!InHand)
                return;

            InHand = false;

            ClearTransforms();

            this.MoveTo(awayPosition, 250, Easing.InQuad)
                .RotateTo(0, 250, Easing.InQuad)
                .Then()
                .FadeOut();
        }

        public void StopSamplePlayback() => sampleChannel?.Stop();

        protected override bool OnHover(HoverEvent e)
        {
            sampleHover?.Play();

            body.MoveToY(-HOVER_LIFT, 200, Easing.OutQuint);
            icon.ScaleTo(1.2f, 200, Easing.Out);
            edge.BorderColour = edge_colour_hovered;

            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            body.MoveToY(0, 300, Easing.OutQuint);
            icon.ScaleTo(1, 200, Easing.Out);
            edge.BorderColour = edge_colour;
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            flash.FadeTo(0.1f, 1000, Easing.OutQuint);
            return base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            flash.FadeTo(0, 1000, Easing.OutQuint);
            base.OnMouseUp(e);
        }

        protected override bool OnClick(ClickEvent e)
        {
            trigger(e);
            return true;
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (e.Repeat || e.ControlPressed || e.ShiftPressed || e.AltPressed || e.SuperPressed)
                return false;

            if (TriggerKeys.Contains(e.Key))
            {
                trigger(e);
                return true;
            }

            return false;
        }

        private void trigger(UIEvent e)
        {
            sampleChannel = sampleClick?.GetChannel();
            sampleChannel?.Play();

            clickAction.Invoke(e);

            flash.ClearTransforms();
            flash.Alpha = 0.9f;
            flash.FadeOut(800, Easing.OutExpo);
        }
    }
}
