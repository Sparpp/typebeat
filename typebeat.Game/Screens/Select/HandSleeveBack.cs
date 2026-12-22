// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Pooling;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Carousel;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The back of a group's sleeve (see <see cref="HandCardGroup"/>, the pocket at its front), which shows past the opening of the
    /// pocket, with the edges of the group's first few cards on it while the group is closed.
    ///
    /// It stands amongst the panels of the carousel on its own, so that the cards that slide in and out of the sleeve are drawn between
    /// the two. It is not one of the carousel's panels: as a panel it has no item, and the carousel leaves it be.
    /// </summary>
    public partial class HandSleeveBack : PoolableDrawable, ICarouselPanel
    {
        private readonly PeekingCard[] peeking = new PeekingCard[HandCardGroup.PEEKING_CARDS];

        private readonly Container face;
        private readonly Box body;
        private readonly Box mouthShade;

        /// <summary>
        /// The pocket this is the back of.
        /// </summary>
        public HandCardGroup? Front { get; private set; }

        [Resolved]
        private BeatmapCarousel? carousel { get; set; }

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        public HandSleeveBack()
        {
            Size = new Vector2(HandGeometry.SLEEVE_WIDTH, HandGeometry.CARD_HEIGHT + HandCardGroup.EXTRA_HEIGHT);
            Origin = Anchor.Custom;

            InternalChild = face = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = HandGeometry.CORNER_RADIUS,
                BorderThickness = 2,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Colour = Color4.Black.Opacity(0.45f),
                    Radius = 18,
                    Offset = new Vector2(3, 8),
                },
                Children = new Drawable[]
                {
                    body = new Box { RelativeSizeAxes = Axes.Both },
                    // Inside the sleeve it is dark, more so the deeper in.
                    mouthShade = new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        X = HandGeometry.SLEEVE_POCKET_WIDTH - 16,
                        Width = HandGeometry.SLEEVE_LIP + 10,
                        Colour = ColourInfo.GradientHorizontal(Color4.Black.Opacity(0.6f), Color4.Black.Opacity(0)),
                    },
                }
            };

            // The deepest first, so that each is drawn under the one before it.
            for (int i = HandCardGroup.PEEKING_CARDS - 1; i >= 0; i--)
                face.Add(peeking[i] = new PeekingCard { Y = HandCardGroup.EXTRA_HEIGHT });
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            body.Colour = ColourInfo.GradientVertical(colourProvider.Background5, colourProvider.Background6);
        }

        /// <summary>
        /// Makes this the back of <paramref name="front"/>.
        /// </summary>
        public void Attach(HandCardGroup front)
        {
            Front = front;
            front.Back = this;
        }

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();

            if (Front?.Back == this)
                Front.Back = null;

            Front = null;
            showSets(Array.Empty<BeatmapSetInfo>());
        }

        /// <summary>
        /// Moves along with the pocket, and looks as it does.
        /// </summary>
        public void Follow()
        {
            if (Front == null)
                return;

            Position = Front.Position;
            OriginPosition = Front.OriginPosition;
            Scale = Front.Scale;
            Colour = Front.Colour;
            Alpha = Front.Alpha;

            // The inside of the sleeve, its rim in the group's colour unless it is marked.
            face.BorderColour = Front.EdgeColour.A > 0.2f ? Front.EdgeColour : Front.Accent.Opacity(0.5f);
            mouthShade.Alpha = 0.6f + 0.4f * Front.OpenAmount;

            showSets(Front.PeekingSets);

            for (int i = 0; i < HandCardGroup.PEEKING_CARDS; i++)
            {
                // How far its right edge is out of the pocket. Drawn in, it is out of sight.
                peeking[i].X = HandGeometry.SLEEVE_POCKET_WIDTH - HandGeometry.CARD_WIDTH + HandCardGroup.PeekOf(i) * Front.PeekAmount;
                peeking[i].Y = HandCardGroup.EXTRA_HEIGHT - heightOf(peeking[i].BeatmapSet);
                peeking[i].Alpha = peeking[i].BeatmapSet != null && Front.PeekAmount > 0 ? 1 : 0;
            }
        }

        /// <summary>
        /// How far above the height of the row the card itself sits, which this one is to be seen turning into.
        /// </summary>
        private float heightOf(BeatmapSetInfo? set) => set == null || carousel?.Ring != false ? 0 : HandGeometry.HeightOffset(set.ID);

        private void showSets(IReadOnlyList<BeatmapSetInfo> sets)
        {
            for (int i = 0; i < HandCardGroup.PEEKING_CARDS; i++)
                peeking[i].BeatmapSet = i < sets.Count ? sets[i] : null;
        }

        /// <summary>
        /// The picture on the <paramref name="index"/>th of the cards whose edges show, if there is one.
        /// </summary>
        public PanelSetBackground? PictureOf(int index) => index < peeking.Length && peeking[index].BeatmapSet != null ? peeking[index].Picture : null;

        protected override bool OnHover(HoverEvent e) => true;

        protected override bool OnClick(ClickEvent e)
        {
            if (Front?.Item is CarouselItem item)
                carousel?.Activate(item);

            return true;
        }

        public override bool PropagatePositionalInputSubTree => base.PropagatePositionalInputSubTree && Front?.Item != null;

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

        /// <summary>
        /// One of the group's songs, as a card in the sleeve: as the card itself looks (see <see cref="HandCardMapset"/>), which takes
        /// its place as the group opens, but for the text, which the pocket covers.
        /// </summary>
        private partial class PeekingCard : CompositeDrawable
        {
            public readonly PanelSetBackground Picture;

            private BeatmapSetInfo? beatmapSet;
            private ScheduledDelegate? pictureLoad;

            [Resolved]
            private BeatmapManager beatmaps { get; set; } = null!;

            public BeatmapSetInfo? BeatmapSet
            {
                get => beatmapSet;
                set
                {
                    if (ReferenceEquals(beatmapSet, value))
                        return;

                    beatmapSet = value;

                    pictureLoad?.Cancel();
                    Picture.Beatmap = null;

                    // As a mapset's card picks its picture.
                    if (value != null)
                        pictureLoad = Scheduler.AddDelayed(s => Picture.Beatmap = beatmaps.GetWorkingBeatmap(s.Beatmaps.MinBy(b => b.OnlineID)), value, 50);
                }
            }

            public PeekingCard()
            {
                Size = new Vector2(HandGeometry.CARD_WIDTH, HandGeometry.CARD_HEIGHT);
                Alpha = 0;

                InternalChildren = new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = HandGeometry.CORNER_RADIUS,
                        EdgeEffect = new EdgeEffectParameters
                        {
                            Type = EdgeEffectType.Shadow,
                            Colour = Color4.Black.Opacity(0.45f),
                            Radius = 5,
                            Offset = new Vector2(2, 1),
                        },
                        Children = new[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = Color4Extensions.FromHex(@"1a1f2e"),
                            },
                            Picture = new PanelSetBackground(),
                            HandCard.CreateScrim(),
                        },
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = HandGeometry.CORNER_RADIUS,
                        BorderThickness = 2,
                        BorderColour = Color4.White.Opacity(0.38f),
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = 0,
                            AlwaysPresent = true,
                        },
                    },
                };
            }
        }
    }
}
