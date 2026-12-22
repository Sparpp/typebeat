// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// A group of the list in song select's ring of cards: a card sleeve, a little larger than a card, standing before the group's
    /// songs, with a folder, how many songs it holds and its name on it. It is open at its right side. While the group is closed, the
    /// edges of its first few songs' cards show there. A click on it opens it: its songs slide out of the opening into the ring. Another
    /// click closes it again, its songs sliding back in. Any number can be open at once.
    ///
    /// It is dark as the cards are, with an upright bar and a faint glow of the group's colour along its opening, as song select's wedges
    /// have along the side they come from (see <see cref="HandWedge"/>).
    ///
    /// This is the pocket at the front of the sleeve. Its back is a <see cref="HandSleeveBack"/>, and the cards slide between the two.
    /// </summary>
    public partial class HandCardGroup : HandCard
    {
        /// <summary>
        /// How far a sleeve reaches above the cards in it.
        /// </summary>
        public const float EXTRA_HEIGHT = 16;

        /// <summary>
        /// How many of the group's cards show in the opening of a closed sleeve.
        /// </summary>
        public const int PEEKING_CARDS = 3;

        /// <summary>
        /// How far the <paramref name="index"/>th of the group's cards is out of the pocket while the group is closed.
        /// </summary>
        public static float PeekOf(int index) => 9 * (Math.Min(index, PEEKING_CARDS - 1) + 1);

        private const double open_half_time = 60;

        /// <summary>
        /// How long the edges of the first few cards take to come out of a sleeve that closed with none of its cards in view.
        /// </summary>
        private const double peek_duration = 260;

        /// <summary>
        /// How long the sleeve gives as its cards come out of its opening.
        /// </summary>
        private const double give_duration = 420;

        private const float padding = 22;
        private const float title_width = HandGeometry.SLEEVE_POCKET_WIDTH - padding - 24;

        /// <summary>
        /// The longest name written large ("A", "SS").
        /// </summary>
        private const int longest_large_title = 3;

        /// <summary>
        /// About how many characters go on a line of the name. A longer one takes two.
        /// </summary>
        private const int title_line_length = 14;

        /// <summary>
        /// How far open the sleeve looks, from 0 (closed) to 1. Eased.
        /// </summary>
        public float OpenAmount { get; private set; }

        /// <summary>
        /// How far out of the pocket the edges of the first few cards are, from 0 (in it) to 1.
        /// </summary>
        public float PeekAmount { get; private set; }

        /// <summary>
        /// The group's colour.
        /// </summary>
        public Color4 Accent { get; private set; } = Color4.White;

        /// <summary>
        /// The colour of the sleeve's rim: brighter while hovered or marked by the keyboard.
        /// </summary>
        public Color4 EdgeColour { get; private set; }

        /// <summary>
        /// The back of the sleeve, while it has one in the ring.
        /// </summary>
        public HandSleeveBack? Back { get; internal set; }

        /// <summary>
        /// Whether the mouse is over the sleeve, its opening included.
        /// </summary>
        public bool SleeveHovered => IsHovered || Back?.IsHovered == true;

        /// <summary>
        /// The mapsets whose cards show in the opening: the group's first few, in the list's order.
        /// </summary>
        public IReadOnlyList<BeatmapSetInfo> PeekingSets { get; set; } = Array.Empty<BeatmapSetInfo>();

        /// <summary>
        /// When the cards on their way back into the sleeve are in it, and whether the first few of them come to rest with their edges
        /// out, where <see cref="HandSleeveBack"/> then shows them.
        /// </summary>
        private double cardsInAt = double.NegativeInfinity;

        private bool edgesStayOut;

        /// <summary>
        /// Tells the sleeve, as it closes, of cards on their way back into it.
        /// </summary>
        public void ExpectCards(double inAt, bool withEdgesOut)
        {
            cardsInAt = inAt;
            edgesStayOut = withEdgesOut;
        }

        private bool wasOpen;
        private double toggledAt = double.NegativeInfinity;

        private readonly Box body;
        private readonly Box glow;
        private readonly Box bar;
        private readonly SpriteIcon icon;
        private readonly OsuSpriteText count;
        private readonly TruncatingSpriteText largeTitle;
        private readonly TruncatingSpriteText titleTop;
        private readonly TruncatingSpriteText titleBottom;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        [Resolved]
        private LocalisationManager localisation { get; set; } = null!;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        private IBindable<string>? title;

        public GroupDefinition Group => (GroupDefinition)Item!.Model;

        public HandCardGroup()
        {
            Size = new Vector2(HandGeometry.SLEEVE_POCKET_WIDTH, HandGeometry.CARD_HEIGHT + EXTRA_HEIGHT);

            // The middle of the whole sleeve is in its place in the ring, and the cards in it are level with those in the ring.
            Origin = Anchor.Custom;
            OriginPosition = new Vector2(HandGeometry.SLEEVE_WIDTH / 2, EXTRA_HEIGHT);

            Content.AddRange(new Drawable[]
            {
                body = new Box { RelativeSizeAxes = Axes.Both },
                glow = new Box
                {
                    Anchor = Anchor.TopRight,
                    Origin = Anchor.TopRight,
                    RelativeSizeAxes = Axes.Both,
                    Width = 0.6f,
                },
                // Along the opening. It goes on past the bottom of the screen.
                new Container
                {
                    Anchor = Anchor.TopRight,
                    Origin = Anchor.TopRight,
                    RelativeSizeAxes = Axes.Y,
                    Padding = new MarginPadding { Vertical = 20 },
                    X = -9,
                    Width = 3,
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 1.5f,
                        Child = bar = new Box { RelativeSizeAxes = Axes.Both },
                    },
                },
                icon = new SpriteIcon
                {
                    Position = new Vector2(padding, 22),
                    Size = new Vector2(20),
                },
                count = new OsuSpriteText
                {
                    Position = new Vector2(padding + 29, 22 + 10),
                    Origin = Anchor.CentreLeft,
                    Font = OsuFont.GetFont(size: 15, weight: FontWeight.SemiBold),
                },
                largeTitle = new TruncatingSpriteText
                {
                    Position = new Vector2(padding - 2, 44),
                    MaxWidth = title_width,
                    Font = OsuFont.TorusAlternate.With(size: 58, weight: FontWeight.Bold),
                },
                titleTop = new TruncatingSpriteText
                {
                    Position = new Vector2(padding, 52),
                    MaxWidth = title_width,
                    Font = OsuFont.TorusAlternate.With(size: 27, weight: FontWeight.Bold),
                },
                titleBottom = new TruncatingSpriteText
                {
                    Position = new Vector2(padding, 80),
                    MaxWidth = title_width,
                    Font = OsuFont.TorusAlternate.With(size: 27, weight: FontWeight.Bold),
                },
            });
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            // As the wedges are.
            body.Colour = ColourInfo.GradientVertical(colourProvider.Background4, colourProvider.Background5);
            count.Colour = colourProvider.Content2;
            largeTitle.Colour = titleTop.Colour = titleBottom.Colour = colourProvider.Content1;
        }

        protected override void PrepareForUse()
        {
            base.PrepareForUse();

            var group = Group;

            Accent = ColourFor(group, colours);
            icon.Colour = bar.Colour = Accent;
            glow.Colour = ColourInfo.GradientHorizontal(Accent.Opacity(0), Accent.Opacity(0.17f));

            count.Text = HandGroupLabel.CountText(Item!.NestedItemCount);

            title?.UnbindAll();
            title = localisation.GetLocalisedBindableString(group.Title);
            title.BindValueChanged(t => showTitle(t.NewValue), true);

            // One that comes into view is as it is, rather than on its way there.
            wasOpen = Item!.IsExpanded;
            toggledAt = cardsInAt = double.NegativeInfinity;
            edgesStayOut = true;
            OpenAmount = wasOpen ? 1 : 0;
            updateLook(wasOpen);
        }

        private void showTitle(string text)
        {
            bool large = text.Length <= longest_large_title;
            int split = -1;

            if (text.Length > title_line_length)
            {
                // After the last word that still fits on the first line, else after the first word.
                split = text.LastIndexOf(' ', title_line_length);

                if (split < 0)
                    split = text.IndexOf(' ');
            }

            largeTitle.Text = large ? text : string.Empty;
            titleTop.Text = large ? string.Empty : split < 0 ? text : text[..split];
            titleBottom.Text = split < 0 ? string.Empty : text[(split + 1)..];
        }

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();

            title?.UnbindAll();
            title = null;
            PeekingSets = Array.Empty<BeatmapSetInfo>();
        }

        protected override void Update()
        {
            base.Update();

            // On its way out it has no item, and stays as it was.
            bool open = Item == null ? wasOpen : Item.IsExpanded;

            if (open != wasOpen)
            {
                wasOpen = open;
                toggledAt = Time.Current;

                if (!open && cardsInAt < Time.Current)
                    ExpectCards(Time.Current, false);
            }

            OpenAmount = (float)Interpolation.DampContinuously(OpenAmount, open ? 1 : 0, open_half_time, Time.Elapsed);
            updateLook(open);
        }

        private void updateLook(bool open)
        {
            icon.Icon = open ? FontAwesome.Regular.FolderOpen : FontAwesome.Regular.Folder;

            // Lit while it is open.
            glow.Alpha = 0.45f + 0.55f * OpenAmount;
            bar.Alpha = 0.7f + 0.3f * OpenAmount;

            // The cards themselves are what slides out of it and back in. Once they are in, their edges are left out, or come out again.
            if (open || Time.Current < cardsInAt)
                PeekAmount = 0;
            else
                PeekAmount = edgesStayOut ? 1 : Interpolation.ValueAt(Math.Clamp(Time.Current - cardsInAt, 0, peek_duration), 0f, 1f, 0, peek_duration, Easing.OutCubic);

            // The opening gives as the cards go through it, and stays a little wider while it is open. The sleeve is pushed back by them
            // going out, and along by them coming in.
            double since = Time.Current - toggledAt;
            double duration = open ? give_duration : Math.Max(1, cardsInAt - toggledAt);
            float give = since < duration ? MathF.Sin(MathF.PI * MathF.Pow((float)(since / duration), open ? 0.6f : 1.3f)) : 0;

            Width = HandGeometry.SLEEVE_POCKET_WIDTH - 5 * OpenAmount - 6 * give;
            OriginPosition = new Vector2(HandGeometry.SLEEVE_WIDTH / 2 + (open ? 6 : -5) * give, EXTRA_HEIGHT);
        }

        protected override void UpdateUnderlay(bool faceUp, Color4 edgeColour) => EdgeColour = edgeColour;

        /// <summary>
        /// The colour of a group: a star rating's for a group of star ratings, else one of the interface's accent colours, picked from its
        /// title, the same each time.
        /// </summary>
        public static Color4 ColourFor(GroupDefinition group, OsuColour colours)
        {
            if (group is StarDifficultyGroupDefinition stars)
                return colours.ForStarDifficulty(stars.Difficulty.Stars);

            // FNV-1a. Groups named one letter apart get different colours.
            uint hash = 2166136261;

            foreach (char c in group.Title.ToString())
                hash = unchecked((hash ^ char.ToLowerInvariant(c)) * 16777619);

            return (hash % 7) switch
            {
                0 => colours.Blue1,
                1 => colours.Orange1,
                2 => colours.Purple1,
                3 => colours.Lime1,
                4 => colours.DarkOrange1,
                5 => colours.Green1,
                _ => colours.Red1,
            };
        }

        protected override float FlashStrength => 0.14f;

        public override MenuItem[]? ContextMenuItems => null;
    }
}
