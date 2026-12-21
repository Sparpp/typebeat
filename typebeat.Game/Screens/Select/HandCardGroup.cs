// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Threading;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Experimental, with song select's ring of cards: a group of the list as a deck of cards in the ring, a little taller than a card,
    /// standing before the group's songs as a divider. While it is closed, the edges of its first few songs' cards poke out from under it
    /// to its right. A click on it opens it: those tuck away, and its songs come out of it to its right. A click on it while open closes
    /// it again, its songs going back into it.
    /// </summary>
    public partial class HandCardGroup : HandCard
    {
        /// <summary>
        /// How much taller a pack is than a card. It stands on the same line as the cards, so it reaches this much higher.
        /// </summary>
        public const float EXTRA_HEIGHT = 34;

        /// <summary>
        /// How many of the group's cards poke out from under a closed pack, and how far each pokes out past the one above it.
        /// </summary>
        public const int PEEKING_CARDS = 3;

        public const float PEEK_STEP = 11;

        /// <summary>
        /// How far below the top of the pack the cards under it stand: as high as a card in the ring would.
        /// </summary>
        private const float peek_top = EXTRA_HEIGHT * 0.45f;

        private readonly PeekingCard[] peeking = new PeekingCard[PEEKING_CARDS];

        /// <summary>
        /// How far out from under the pack its cards are, from 0 (tucked away) to 1. Eased.
        /// </summary>
        private float peekAmount = 1;

        private readonly Box tint;
        private readonly Box band;
        private readonly Container frame;
        private readonly SpriteIcon icon;
        private readonly TruncatingSpriteText title;
        private readonly OsuSpriteText count;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        public GroupDefinition Group => (GroupDefinition)Item!.Model;

        /// <summary>
        /// The mapsets whose cards poke out from under the pack: the group's first few, in the list's order.
        /// </summary>
        public IReadOnlyList<BeatmapSetInfo> PeekingSets
        {
            set
            {
                for (int i = 0; i < PEEKING_CARDS; i++)
                    peeking[i].BeatmapSet = i < value.Count ? value[i] : null;
            }
        }

        public HandCardGroup()
        {
            Height = HandGeometry.CARD_HEIGHT + EXTRA_HEIGHT;
            OriginPosition = new Vector2(HandGeometry.CARD_WIDTH / 2, EXTRA_HEIGHT);

            // The deepest first, so that each is drawn under the one before it.
            for (int i = PEEKING_CARDS - 1; i >= 0; i--)
                Underlay.Add(peeking[i] = new PeekingCard { Y = peek_top + i * 3 });

            Content.AddRange(new Drawable[]
            {
                tint = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                },
                band = new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = STAR_BAND_HEIGHT,
                },
                // An inner frame, as on the back of a card.
                frame = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Top = STAR_BAND_HEIGHT + 8, Horizontal = 8, Bottom = 8 },
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = HandGeometry.CORNER_RADIUS - 4,
                        BorderThickness = 1.5f,
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = 0,
                            AlwaysPresent = true,
                        },
                    },
                },
                // Near the top, as a card's text is: the bottom of the hand is below the edge of the screen.
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding { Top = 30, Horizontal = 18 },
                    Spacing = new Vector2(0, 6),
                    Children = new Drawable[]
                    {
                        icon = new SpriteIcon
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Size = new Vector2(20),
                            Margin = new MarginPadding { Bottom = 6 },
                        },
                        title = new TruncatingSpriteText
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            MaxWidth = HandGeometry.CARD_WIDTH - 36,
                            Font = OsuFont.TorusAlternate.With(size: 38, weight: FontWeight.Bold),
                        },
                        count = new OsuSpriteText
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Font = OsuFont.GetFont(size: 15, weight: FontWeight.SemiBold),
                            Alpha = 0.75f,
                        },
                    },
                },
            });
        }

        protected override void PrepareForUse()
        {
            base.PrepareForUse();

            var group = Group;
            int songs = Item!.NestedItemCount;
            var accent = ColourFor(group, colours);

            title.Text = group.Title;
            count.Text = songs == 1 ? "1 song" : $"{songs:N0} songs";

            band.Colour = accent;
            icon.Colour = accent;
            frame.Colour = accent.Opacity(0.3f);
            tint.Colour = ColourInfo.GradientVertical(accent.Opacity(0.32f), accent.Opacity(0.05f));

            // A pack that comes into view open has nothing out from under it.
            peekAmount = Expanded.Value ? 0 : 1;
        }

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();
            PeekingSets = Array.Empty<BeatmapSetInfo>();
        }

        protected override void Update()
        {
            base.Update();

            bool open = Expanded.Value;

            icon.Icon = open ? FontAwesome.Regular.FolderOpen : FontAwesome.Regular.Folder;
            band.Alpha = open ? 1 : 0.65f;

            // Opened, its cards go in under it (and come out of it into the ring instead); closed, they come back out.
            peekAmount = (float)Interpolation.DampContinuously(peekAmount, open ? 0 : 1, 50, Time.Elapsed);

            for (int i = 0; i < PEEKING_CARDS; i++)
            {
                peeking[i].X = PEEK_STEP * (i + 1) * peekAmount;
                peeking[i].Alpha = peeking[i].BeatmapSet == null ? 0 : Math.Clamp(peekAmount * 1.5f, 0, 1);
            }
        }

        /// <summary>
        /// A colour of the group's own: a star rating's colour for a group of star ratings, else one picked from its title, the same each
        /// time.
        /// </summary>
        public static Color4 ColourFor(GroupDefinition group, OsuColour colours)
        {
            if (group is StarDifficultyGroupDefinition stars)
                return colours.ForStarDifficulty(stars.Difficulty.Stars);

            // FNV-1a, spread round the colour wheel by the golden ratio, so that groups named alike (one letter apart) still differ.
            uint hash = 2166136261;

            foreach (char c in group.Title.ToString())
                hash = unchecked((hash ^ char.ToLowerInvariant(c)) * 16777619);

            double hue = (hash * 0.6180339887) % 1;
            return Color4.FromHsv(new Vector4((float)hue, 0.5f, 0.95f, 1));
        }

        public override MenuItem[]? ContextMenuItems => null;

        // The pack's cards poke out from under it in the ring too.
        protected override bool UnderlayInRing => true;

        /// <summary>
        /// One of the group's songs, as its card, under the pack: only its right edge shows, its picture and its rim.
        /// </summary>
        private partial class PeekingCard : CompositeDrawable
        {
            private readonly PanelSetBackground picture;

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
                    picture.Beatmap = null;

                    // As a mapset's card picks its picture.
                    if (value != null)
                        pictureLoad = Scheduler.AddDelayed(s => picture.Beatmap = beatmaps.GetWorkingBeatmap(s.Beatmaps.MinBy(b => b.OnlineID)), value, 50);
                }
            }

            public PeekingCard()
            {
                Size = new Vector2(HandGeometry.CARD_WIDTH, HandGeometry.CARD_HEIGHT);
                Alpha = 0;

                InternalChild = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = HandGeometry.CORNER_RADIUS,
                    BorderThickness = 2,
                    BorderColour = Color4.White.Opacity(0.14f),
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Colour = Color4.Black.Opacity(0.4f),
                        Radius = 8,
                        Offset = new Vector2(2, 3),
                    },
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = Color4Extensions.FromHex(@"1a1f2e"),
                        },
                        picture = new PanelSetBackground(),
                        CreateScrim(),
                    },
                };
            }
        }
    }
}
