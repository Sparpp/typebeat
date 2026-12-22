// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using System.Linq;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Backgrounds;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Overlays.Mods
{
    public abstract partial class ModSelectColumn : CompositeDrawable, IHasAccentColour
    {
        public readonly Container TopLevelContent;

        public LocalisableString HeaderText
        {
            set => createHeaderText(value);
        }

        public Color4 AccentColour
        {
            get => headerBackground.Colour;
            set
            {
                headerBackground.Colour = value;

                var hsv = new Colour4(value.R, value.G, value.B, 1f).ToHSV();
                var trianglesColour = Colour4.FromHSV(hsv.X, hsv.Y + 0.2f, hsv.Z - 0.1f);
                triangles.Colour = ColourInfo.GradientVertical(trianglesColour, value);
            }
        }

        /// <summary>
        /// Determines whether this column should accept user input.
        /// </summary>
        public readonly Bindable<bool> Active = new BindableBool(true);

        public string SearchTerm
        {
            set => ItemsFlow.SearchTerm = value;
        }

        protected override bool ReceivePositionalInputAtSubTree(Vector2 screenSpacePos) => base.ReceivePositionalInputAtSubTree(screenSpacePos) && Active.Value;

        protected readonly Container ControlContainer;
        protected readonly ModSearchContainer ItemsFlow;

        private readonly TextFlowContainer headerText;
        private readonly Box headerBackground;
        private readonly Container contentContainer;
        private readonly Box contentBackground;
        private readonly TrianglesV2 triangles;

        private const float header_height = 42;

        protected const float WIDTH = 320;

        protected ModSelectColumn()
        {
            Width = WIDTH;
            RelativeSizeAxes = Axes.Y;
            Shear = OsuGame.SHEAR;

            InternalChildren = new Drawable[]
            {
                TopLevelContent = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    CornerRadius = ModSelectPanel.CORNER_RADIUS,
                    Masking = true,
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = header_height + ModSelectPanel.CORNER_RADIUS,
                            Children = new Drawable[]
                            {
                                headerBackground = new Box
                                {
                                    RelativeSizeAxes = Axes.X,
                                    Height = header_height + ModSelectPanel.CORNER_RADIUS
                                },
                                triangles = new TrianglesV2
                                {
                                    RelativeSizeAxes = Axes.X,
                                    Height = header_height,
                                    Shear = -OsuGame.SHEAR,
                                    Velocity = 0.7f,
                                    ClampAxes = Axes.Y
                                },
                                headerText = new OsuTextFlowContainer(t =>
                                {
                                    t.Font = OsuFont.TorusAlternate.With(size: 17);
                                    t.Shadow = false;
                                    t.Colour = Colour4.Black;
                                })
                                {
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Shear = -OsuGame.SHEAR,
                                    Padding = new MarginPadding
                                    {
                                        Horizontal = 17,
                                        Bottom = ModSelectPanel.CORNER_RADIUS
                                    }
                                }
                            }
                        },
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Padding = new MarginPadding { Top = header_height },
                            Child = contentContainer = new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Masking = true,
                                CornerRadius = ModSelectPanel.CORNER_RADIUS,
                                BorderThickness = 3,
                                Children = new Drawable[]
                                {
                                    contentBackground = new Box
                                    {
                                        RelativeSizeAxes = Axes.Both
                                    },
                                    new GridContainer
                                    {
                                        Padding = new MarginPadding { Top = 1, Bottom = 3 },
                                        RelativeSizeAxes = Axes.Both,
                                        RowDimensions = new[]
                                        {
                                            new Dimension(GridSizeMode.AutoSize),
                                            new Dimension()
                                        },
                                        Content = new[]
                                        {
                                            new Drawable[]
                                            {
                                                ControlContainer = new Container
                                                {
                                                    RelativeSizeAxes = Axes.X,
                                                    Padding = new MarginPadding { Horizontal = 14 }
                                                }
                                            },
                                            new Drawable[]
                                            {
                                                new StillScrollContainer
                                                {
                                                    RelativeSizeAxes = Axes.Both,
                                                    ClampExtension = 100,
                                                    ScrollbarOverlapsContent = false,
                                                    Child = ItemsFlow = new ModSearchContainer
                                                    {
                                                        RelativeSizeAxes = Axes.X,
                                                        AutoSizeAxes = Axes.Y,
                                                        Spacing = new Vector2(0, 7),
                                                        Padding = new MarginPadding(7)
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            };
        }

        private void createHeaderText(LocalisableString text)
        {
            headerText.Clear();

            ITextPart part = headerText.AddText(text);
            part.DrawablePartsRecreated += applySemiBoldToFirstWord;
            applySemiBoldToFirstWord(part.Drawables);

            void applySemiBoldToFirstWord(IEnumerable<Drawable> d)
            {
                if (d.FirstOrDefault() is OsuSpriteText firstWord)
                    firstWord.Font = firstWord.Font.With(weight: FontWeight.SemiBold);
            }
        }

        [Resolved]
        private StraightEdgesContainer? straightEdges { get; set; }

        /// <summary>
        /// Whether this column is drawn with straight edges, as it sits in a <see cref="StraightEdgesContainer"/>.
        /// </summary>
        protected bool StraightEdges => straightEdges != null;

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            if (StraightEdges)
            {
                Shear = Vector2.Zero;
                triangles.Shear = Vector2.Zero;
                headerText.Shear = Vector2.Zero;
            }

            contentContainer.BorderColour = ColourInfo.GradientVertical(colourProvider.Background4, colourProvider.Background3);
            contentBackground.Colour = colourProvider.Background4;
        }

        /// <summary>
        /// Holds a column's items without scrolling them while they fit, so that the mouse wheel and drags over a column
        /// are left to the row of columns, which they move sideways. On a phone they don't fit, and are dragged up and down.
        /// </summary>
        private partial class StillScrollContainer : OsuScrollContainer
        {
            public StillScrollContainer()
                : base(Direction.Vertical)
            {
                ScrollbarVisible = false;
            }

            protected override bool OnScroll(ScrollEvent e) => false;

            protected override bool OnDragStart(DragStartEvent e) => ScrollableExtent > 0 && base.OnDragStart(e);
        }
    }
}
