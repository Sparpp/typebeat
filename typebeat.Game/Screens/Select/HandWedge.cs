// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The edge of the screen a <see cref="HandWedge"/> comes in from.
    /// </summary>
    public enum HandWedgeEntry
    {
        Left,
        Right,
    }

    /// <summary>
    /// Experimental, with song select's ring of cards (see <see cref="HandGeometry.Ring"/>): one of song select's buttons drawn as the
    /// footer's buttons used to be, a dark panel with its icon above its name, a bar of its accent colour and a faint glow of that colour,
    /// but smaller and quieter, as a wedge that comes in from a side of the screen (see <see cref="Entry"/>). The bar stands upright along
    /// the side the wedge comes from, and the glow fades in from there. Its drawn size is its face; its body
    /// reaches on past the face to the side it comes from, so only its inner corners are round. Where it stands is up to song select.
    /// </summary>
    public abstract partial class HandWedge : OsuClickableContainer, IKeyBindingHandler<GlobalAction>
    {
        /// <summary>
        /// The size of the face of a wedge (its icon, name and bar): a little smaller than the footer's buttons were.
        /// </summary>
        public const float FACE_HEIGHT = 62;

        public const float FACE_WIDTH = 104;

        public const float WIDTH = FACE_WIDTH + 16;

        public const float HEIGHT = FACE_HEIGHT;

        /// <summary>
        /// The space between wedges one above another.
        /// </summary>
        public const float SPACING = 6;

        public const float CORNER_RADIUS = 8;

        /// <summary>
        /// The upright bar along the side the wedge comes from: how thick it is, how far in from that side of the face, and how far short
        /// of the face's top and bottom it ends.
        /// </summary>
        private const float bar_width = 3;

        private const float bar_inset = 10;

        private const float bar_end_inset = 14;

        /// <summary>
        /// How much further in a wedge reaches while it is hovered.
        /// </summary>
        private const float hover_reach = 10;

        private const double slide_half_time = 55;

        /// <summary>
        /// The side of the screen the wedge comes in from.
        /// </summary>
        public readonly HandWedgeEntry Entry;

        /// <summary>
        /// How far the face is from the side of the screen the wedge comes in from. The body reaches over that space.
        /// </summary>
        public float FromEdge { get; set; }

        /// <summary>
        /// Whether the wedge, come in from a side, also stands on the bottom of the screen, its body reaching on past it.
        /// </summary>
        public bool OnBottom { get; set; }

        /// <summary>
        /// For what else the wedge shows: beside it, on its inner side, unless it is to be above it (see <see cref="ExtraAbove"/>).
        /// </summary>
        protected readonly Container Extra;

        /// <summary>
        /// How far above the top of the wedge <see cref="Extra"/> stands, at the side of the screen, rather than beside the wedge.
        /// </summary>
        protected float? ExtraAbove { get; init; }

        /// <summary>
        /// How far up from the bottom of the wedge it and what it shows above it reach.
        /// </summary>
        public virtual float ReachUp => HEIGHT;

        protected readonly Container TextContainer;

        private readonly Container body;
        private readonly Container face;
        private readonly Box background;
        private readonly Box glow;
        private readonly Box bar;
        private readonly Box flash;
        private readonly SpriteIcon icon;
        private readonly OsuSpriteText text;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        private Color4 accentColour = Color4.White;

        /// <summary>
        /// Whether the wedge is in, rather than out beyond the side of the screen it comes in from.
        /// </summary>
        public bool Shown { get; set; }

        /// <summary>
        /// How far in the wedge is, from 0 (out of sight) to 1. Eased.
        /// </summary>
        private float shownAmount;

        private float reach;

        /// <summary>
        /// What a click opens or closes, if that is what the wedge is for. The wedge stays where it is, in front of it, while it is open.
        /// </summary>
        public VisibilityContainer? Overlay
        {
            get => overlay;
            init
            {
                overlay = value;
                Action = () => overlay?.ToggleVisibility();
            }
        }

        private readonly VisibilityContainer? overlay;

        private bool lit;

        /// <summary>
        /// Whether the wedge is lit in its accent colour, as what it turns on and off is on.
        /// </summary>
        protected bool Lit
        {
            get => lit;
            set
            {
                lit = value;
                updateDisplay();
            }
        }

        /// <summary>
        /// The action whose key binding works the wedge as a click does.
        /// </summary>
        public GlobalAction? Hotkey { get; init; }

        protected Color4 AccentColour
        {
            set
            {
                accentColour = value;
                icon.Colour = value;
                bar.Colour = value;
                updateGlow();
            }
        }

        protected IconUsage Icon
        {
            set => icon.Icon = value;
        }

        protected LocalisableString Text
        {
            set => text.Text = value;
        }

        protected HandWedge(HandWedgeEntry entry)
        {
            Entry = entry;
            Size = new Vector2(WIDTH, HEIGHT);

            // It goes on easing in and out while it is out of sight. Input is up to Shown.
            AlwaysPresent = true;

            AddInternal(Extra = new Container
            {
                AutoSizeAxes = Axes.Both,
            });

            AddInternal(body = new Container
            {
                Masking = true,
                CornerRadius = CORNER_RADIUS,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Radius = 4,
                    Colour = Color4.Black.Opacity(0.18f),
                    Offset = new Vector2(0, 2),
                },
                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                    glow = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                    face = new Container
                    {
                        Name = "Face",
                        Size = new Vector2(WIDTH, HEIGHT),
                        Children = new Drawable[]
                        {
                            // Upright, along the side the wedge comes from.
                            new Container
                            {
                                Anchor = entry == HandWedgeEntry.Left ? Anchor.CentreLeft : Anchor.CentreRight,
                                Origin = Anchor.Centre,
                                X = entry == HandWedgeEntry.Left ? bar_inset : -bar_inset,
                                Size = new Vector2(bar_width, FACE_HEIGHT - bar_end_inset * 2),
                                Masking = true,
                                CornerRadius = bar_width / 2,
                                Child = bar = new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Alpha = 0.85f,
                                },
                            },
                            // The icon above the name, in the middle of the rest of the face.
                            new FillFlowContainer
                            {
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                X = (entry == HandWedgeEntry.Left ? 1 : -1) * (bar_inset + bar_width) / 2,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 7),
                                Children = new Drawable[]
                                {
                                    icon = new SpriteIcon
                                    {
                                        Anchor = Anchor.TopCentre,
                                        Origin = Anchor.TopCentre,
                                        Size = new Vector2(14),
                                    },
                                    TextContainer = new Container
                                    {
                                        Anchor = Anchor.TopCentre,
                                        Origin = Anchor.TopCentre,
                                        AutoSizeAxes = Axes.Both,
                                        Child = text = new OsuSpriteText
                                        {
                                            Font = OsuFont.TorusAlternate.With(size: 14),
                                            AlwaysPresent = true,
                                        },
                                    },
                                },
                            },
                        },
                    },
                    flash = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.White.Opacity(0.9f),
                        Blending = BlendingParameters.Additive,
                        Alpha = 0,
                    },
                },
            });
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            Enabled.BindValueChanged(_ => updateDisplay(), true);
            FinishTransforms(true);
        }

        protected override void Update()
        {
            base.Update();

            shownAmount = (float)Interpolation.DampContinuously(shownAmount, Shown ? 1 : 0, slide_half_time, Time.Elapsed);
            reach = (float)Interpolation.DampContinuously(reach, Shown && IsHovered ? hover_reach : 0, 40, Time.Elapsed);

            float w = DrawWidth;
            float h = DrawHeight;
            float hidden = 1 - shownAmount;

            // The body, in the wedge's own space, and how far the whole wedge is moved out towards its side. The face moves in with
            // the inner edge of the body as it is hovered.
            RectangleF rect;
            Vector2 slide;
            Vector2 facePosition;

            switch (Entry)
            {
                default:
                    rect = new RectangleF(-FromEdge - CORNER_RADIUS, 0, w + FromEdge + CORNER_RADIUS + reach, h + (OnBottom ? CORNER_RADIUS : 0));
                    slide = new Vector2(-hidden * (w + FromEdge + CORNER_RADIUS + 30), 0);
                    facePosition = new Vector2(reach, 0);
                    Extra.Anchor = Anchor.CentreRight;
                    Extra.Origin = Anchor.CentreLeft;
                    Extra.Position = slide + new Vector2(reach + 8, 0);
                    break;

                case HandWedgeEntry.Right:
                    rect = new RectangleF(-reach, 0, w + FromEdge + CORNER_RADIUS + reach, h + (OnBottom ? CORNER_RADIUS : 0));
                    slide = new Vector2(hidden * (w + FromEdge + CORNER_RADIUS + 30), 0);
                    facePosition = new Vector2(-reach, 0);
                    Extra.Anchor = Anchor.CentreLeft;
                    Extra.Origin = Anchor.CentreRight;
                    Extra.Position = slide + new Vector2(-reach - 8, 0);
                    break;
            }

            if (ExtraAbove is float above)
            {
                bool left = Entry == HandWedgeEntry.Left;

                Extra.Anchor = left ? Anchor.TopLeft : Anchor.TopRight;
                Extra.Origin = left ? Anchor.BottomLeft : Anchor.BottomRight;
                Extra.Position = slide + new Vector2(left ? -FromEdge : FromEdge, -above);
            }

            // It may be wider than the wedge is moved.
            Extra.Alpha = shownAmount;

            body.Position = rect.TopLeft + slide;
            body.Size = rect.Size;
            face.Position = facePosition - rect.TopLeft;
        }

        public override bool PropagatePositionalInputSubTree => Shown && base.PropagatePositionalInputSubTree;

        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => Shown && body.ReceivePositionalInputAt(screenSpacePos);

        // Taken so a press on the wedge does not start turning the hand behind it.
        protected override bool OnMouseDown(MouseDownEvent e) => e.Button == MouseButton.Left || base.OnMouseDown(e);

        protected override bool OnClick(ClickEvent e)
        {
            if (Enabled.Value)
                flash.FadeOutFromOne(800, Easing.OutQuint);

            return base.OnClick(e);
        }

        protected override bool OnHover(HoverEvent e)
        {
            updateDisplay();
            base.OnHover(e);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            updateDisplay();
            base.OnHoverLost(e);
        }

        public virtual bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (!Shown || e.Action != Hotkey || e.Repeat)
                return false;

            TriggerClick();
            return true;
        }

        public virtual void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        private void updateDisplay()
        {
            if (!IsLoaded)
                return;

            Color4 backgroundColour = colourProvider.Background4;

            if (Lit)
                backgroundColour = Interpolation.ValueAt(0.3, backgroundColour, accentColour, 0, 1);

            if (IsHovered && Enabled.Value)
                backgroundColour = backgroundColour.Lighten(0.2f);

            face.FadeTo(Enabled.Value ? 1 : 0.35f, 150, Easing.OutQuint);

            background.FadeColour(backgroundColour, 150, Easing.OutQuint);
            background.Alpha = 0.92f;
            TextContainer.Colour = Lit ? colourProvider.Content1 : colourProvider.Content2;
            updateGlow();
        }

        /// <summary>
        /// A faint glow of the accent colour, from the side the wedge comes from.
        /// </summary>
        private void updateGlow()
        {
            if (!IsLoaded)
                return;

            var from = accentColour.Opacity(!Enabled.Value ? 0.04f : (IsHovered ? 0.18f : 0.1f) + (Lit ? 0.25f : 0));
            var to = accentColour.Opacity(0);
            glow.Colour = Entry == HandWedgeEntry.Left ? ColourInfo.GradientHorizontal(from, to) : ColourInfo.GradientHorizontal(to, from);
        }
    }
}
