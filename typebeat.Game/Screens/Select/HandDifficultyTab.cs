// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Carousel;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// One difficulty of the selected mapset as a card in the second ring, behind the mapset's own card, of which only the top shows: its star rating and name, as a
    /// difficulty's card has them. A right click on it has what can be done with that difficulty.
    /// </summary>
    public partial class HandDifficultyTab : OsuClickableContainer, ICarouselPanel, IHasContextMenu
    {
        /// <summary>
        /// How much higher the selected difficulty's card stands than the others.
        /// </summary>
        public const float SELECTED_LIFT = 14;

        private const float hover_lift = 8;

        /// <summary>
        /// The difficulty's item. The card stands amongst the panels of the carousel, to be drawn amongst the cards of the first ring,
        /// but is not one of its panels: as a panel it has no item (<see cref="ICarouselPanel.Item"/>), and the carousel leaves it be.
        /// </summary>
        public readonly CarouselItem DifficultyItem;

        public BeatmapInfo Beatmap => ((GroupedBeatmap)DifficultyItem.Model).Beatmap;

        /// <summary>
        /// Whether this is the selected difficulty.
        /// </summary>
        public bool Selected { get; set; }

        /// <summary>
        /// How far up the card is lifted, by being selected or hovered. Eased.
        /// </summary>
        public float Lift { get; private set; }

        private readonly PanelSetBackground background;
        private readonly Box band;
        private readonly Container edge;
        private readonly HandCardStarRating starRating;
        private readonly TruncatingSpriteText name;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private ISongSelect? songSelect { get; set; }

        public MenuItem[] ContextMenuItems => HandCard.CreateDifficultyMenu(Beatmap, songSelect, beatmaps);

        public HandDifficultyTab(CarouselItem item)
        {
            DifficultyItem = item;

            Size = new Vector2(HandGeometry.CARD_WIDTH, HandGeometry.CARD_HEIGHT);
            Origin = Anchor.TopCentre;

            // As a song card is made (see HandCard): its face, then its edge over that, which brightens while it is hovered.
            Children = new Drawable[]
            {
                new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = HandGeometry.CORNER_RADIUS,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Colour = Color4.Black.Opacity(0.5f),
                    Radius = 22,
                    Offset = new Vector2(0, 8),
                },
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4Extensions.FromHex(@"1a1f2e"),
                    },
                    background = new PanelSetBackground(),
                    HandCard.CreateScrim(),
                    band = new Box
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = HandCard.STAR_BAND_HEIGHT,
                    },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Padding = new MarginPadding { Top = HandCard.STAR_RATING_TOP, Horizontal = 14 },
                        Children = new Drawable[]
                        {
                            starRating = new HandCardStarRating(),
                            name = new TruncatingSpriteText
                            {
                                RelativeSizeAxes = Axes.X,
                                Font = OsuFont.Style.Heading1,
                                Margin = new MarginPadding { Top = HandCard.STAR_RATING_SPACING },
                            },
                        }
                    },
                }
            },
                edge = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = HandGeometry.CORNER_RADIUS,
                    BorderThickness = 2,
                    BorderColour = edge_colour,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Alpha = 0,
                        AlwaysPresent = true,
                    },
                },
            };
        }

        private static readonly Color4 edge_colour = Color4.White.Opacity(0.1f);

        private static readonly Color4 hovered_edge_colour = Color4.White.Opacity(0.55f);

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (songSelect?.CanChoose(Beatmap) == false)
            {
                foreach (var child in Children)
                    child.Colour = Color4.Gray.Darken(1);
            }

            name.Text = Beatmap.DifficultyName;
            starRating.ShowRatingOf(Beatmap);
            Scheduler.AddDelayed(() => background.Beatmap = beatmaps.GetWorkingBeatmap(Beatmap), 50);
        }

        protected override void Update()
        {
            base.Update();

            band.Colour = starRating.DifficultyColour;
            edge.BorderColour = IsHovered ? hovered_edge_colour : edge_colour;

            Lift = (float)Interpolation.DampContinuously(Lift, (Selected ? SELECTED_LIFT : 0) + (IsHovered ? hover_lift : 0),
                HandGeometry.LIFT_HALF_TIME, Time.Elapsed);
        }

        #region ICarouselPanel

        BindableBool ICarouselPanel.Selected { get; } = new BindableBool();

        BindableBool ICarouselPanel.Expanded { get; } = new BindableBool();

        BindableBool ICarouselPanel.KeyboardSelected { get; } = new BindableBool();

        void ICarouselPanel.Activated()
        {
        }

        double ICarouselPanel.DrawYPosition { get; set; }

        CarouselItem? ICarouselPanel.Item
        {
            get => null;
            set { }
        }

        #endregion

        protected override void Dispose(bool isDisposing)
        {
            if (IsLoaded)
                starRating.ShowRatingOf(null);

            base.Dispose(isDisposing);
        }
    }
}
