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
    /// One button of the main menu (see <see cref="MainMenuTileRow"/>): its icon in its colour in an outlined box the sky shows through,
    /// with its name below it when pointed at.
    /// Clicked, or triggered by one of its keys, while it is in the row.
    /// </summary>
    public partial class MainMenuTile : Container
    {
        public const float WIDTH = 110;
        public const float HEIGHT = 88;

        /// <summary>
        /// How far the tile rises when pointed at.
        /// </summary>
        public const float HOVER_LIFT = 14;

        /// <summary>
        /// How far the tile comes up as it appears.
        /// </summary>
        public const float RISE = 40;

        /// <summary>
        /// How long the tile takes to come up into the row.
        /// </summary>
        public const double RISE_DURATION = 600;

        /// <summary>
        /// How long the tile takes to go back down, fading out.
        /// </summary>
        public const double SINK_DURATION = 200;

        private const float corner_radius = 5;

        /// <summary>
        /// The thickness of the outline.
        /// </summary>
        private const float edge_thickness = 1.5f;

        private static readonly Color4 outline = Color4Extensions.FromHex(@"ced5d6").Opacity(0.75f);

        public readonly Key[] TriggerKeys;

        private readonly string sampleName;
        private readonly Action<UIEvent> clickAction;

        private readonly Container body;
        private readonly Container shape;
        private readonly Container face;
        private readonly Box leftEdge;
        private readonly Box rightEdge;
        private readonly Box divider;
        private readonly SpriteIcon icon;
        private readonly OsuSpriteText name;
        private readonly Box flash;

        private Sample? sampleClick;
        private Sample? sampleHover;
        private SampleChannel? sampleChannel;

        /// <summary>
        /// Whether the tile is in the row, or on its way there.
        /// </summary>
        public bool InRow { get; private set; }

        /// <summary>
        /// Where the middle of the tile is, from the middle of the row.
        /// </summary>
        public float RowX;

        /// <summary>
        /// The sides of the tile that are an end of the bar and rounded for it. There is another tile at the others.
        /// </summary>
        public Edges BarEnds
        {
            set
            {
                float left = value.HasFlag(Edges.Left) ? 0 : corner_radius;
                float right = value.HasFlag(Edges.Right) ? 0 : corner_radius;

                // All corners are rounded, but those at another tile are outside of the body, which cuts them off.
                body.Padding = new MarginPadding { Left = -left, Right = -right };
                face.Padding = new MarginPadding { Left = left, Right = right };

                leftEdge.Width = left > 0 ? edge_thickness : 0;
                rightEdge.Width = right > 0 ? edge_thickness : 0;

                divider.Alpha = left > 0 ? 1 : 0;
            }
        }

        // From the moment it is on its way, for its keys to work without waiting for the animation.
        public override bool IsPresent => base.IsPresent || InRow;

        public override bool HandlePositionalInput => InRow;
        public override bool HandleNonPositionalInput => InRow;

        // Also where the tile is without its lift, so that it doesn't rise away from under the cursor.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) =>
            base.ReceivePositionalInputAt(screenSpacePos) || body.ReceivePositionalInputAt(screenSpacePos);

        public MainMenuTile(LocalisableString text, string sampleName, IconUsage symbol, Color4 colour, Action<UIEvent> clickAction, params Key[] triggerKeys)
        {
            this.sampleName = sampleName;
            this.clickAction = clickAction;
            TriggerKeys = triggerKeys;

            Size = new Vector2(WIDTH, HEIGHT);
            Anchor = Anchor.Centre;
            Origin = Anchor.Centre;
            Alpha = 0;

            Children = new Drawable[]
            {
                body = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    Child = shape = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = corner_radius,
                        BorderThickness = edge_thickness,
                        BorderColour = outline,
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = Color4.Black.Opacity(0.55f),
                            },
                            face = new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Children = new Drawable[]
                                {
                                    leftEdge = createEdge(Anchor.TopLeft),
                                    rightEdge = createEdge(Anchor.TopRight),
                                    icon = new SpriteIcon
                                    {
                                        Anchor = Anchor.Centre,
                                        Origin = Anchor.Centre,
                                        Size = new Vector2(36),
                                        Icon = symbol,
                                        Colour = colour,
                                    },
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
                    }
                },
                // Not part of the body, for the tile next to this one to keep its side when this one rises.
                divider = new Box
                {
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.TopCentre,
                    RelativeSizeAxes = Axes.Y,
                    Width = 1,
                    Colour = Color4.White.Opacity(0.38f),
                    EdgeSmoothness = new Vector2(1, 0),
                    Alpha = 0,
                },
                name = new OsuSpriteText
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.TopCentre,
                    Y = 6,
                    Alpha = 0,
                    Font = OsuFont.GetFont(size: 20, weight: FontWeight.SemiBold),
                    Text = text,
                },
            };
        }

        /// <summary>
        /// The light edge of a side at another tile, where the border is cut off, for when the tile rises.
        /// </summary>
        private static Box createEdge(Anchor side) => new Box
        {
            Anchor = side,
            Origin = side,
            RelativeSizeAxes = Axes.Y,
            Width = 0,
            Colour = Color4.White.Opacity(0.8f),
            Alpha = 0,
        };

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            sampleHover = audio.Samples.Get(@"Menu/button-hover");
            sampleClick = audio.Samples.Get(!string.IsNullOrEmpty(sampleName) ? $@"Menu/{sampleName}" : @"UI/button-select");
        }

        /// <summary>
        /// Brings the tile up into the row.
        /// </summary>
        /// <param name="delay">How long to wait before it starts to move.</param>
        public void BringOut(double delay)
        {
            if (InRow)
                return;

            InRow = true;

            ClearTransforms();

            if (Alpha == 0)
                Position = new Vector2(RowX, RISE);

            this.Delay(delay)
                .MoveTo(new Vector2(RowX, 0), RISE_DURATION, Easing.OutQuint)
                .FadeIn(250, Easing.OutQuint);
        }

        /// <summary>
        /// Takes the tile out of the row.
        /// </summary>
        public void PutAway()
        {
            if (!InRow)
                return;

            InRow = false;

            ClearTransforms();

            this.MoveTo(new Vector2(RowX, RISE), SINK_DURATION, Easing.InQuad)
                .FadeOut(SINK_DURATION, Easing.InQuad);
        }

        public void StopSamplePlayback() => sampleChannel?.Stop();

        protected override bool OnHover(HoverEvent e)
        {
            sampleHover?.Play();

            body.MoveToY(-HOVER_LIFT, 200, Easing.OutQuint);
            icon.ScaleTo(1.2f, 200, Easing.Out);
            shape.BorderColour = Color4.White;
            leftEdge.Alpha = rightEdge.Alpha = 1;
            name.FadeIn(200, Easing.OutQuint);

            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            body.MoveToY(0, 300, Easing.OutQuint);
            icon.ScaleTo(1, 200, Easing.Out);
            shape.BorderColour = outline;
            leftEdge.Alpha = rightEdge.Alpha = 0;
            name.FadeOut(200, Easing.OutQuint);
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
