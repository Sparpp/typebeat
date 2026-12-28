// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The card under the word blocks that asks whether to flag the other places a mistake was found in (see
    /// <see cref="EditorReviewSession.Repeats"/>). The arrows go through them and a difficulty's name goes to its first one. A click
    /// on a marked word, in the strip or the line list, leaves it out. Fills its parent, but only the card itself takes input.
    /// </summary>
    public partial class ReviewRepeatCard : CompositeDrawable
    {
        private const float max_width = 560;

        // Clear of the edges of what it is over.
        private const float margin = 6;

        private const float row_height = 28;

        [Resolved]
        private LyricReviewState review { get; set; } = null!;

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private OverlayColourProvider colours { get; set; } = null!;

        /// <summary>The card itself, which is not there while nothing is asked (test support).</summary>
        public Container Card { get; private set; } = null!;

        /// <summary>How much of the bottom of its parent the card takes, which grows as it comes and shrinks as it goes.</summary>
        public float CoveredHeight => Card.Alpha * (Card.DrawHeight + margin * 2);

        public IconButton PreviousButton { get; private set; } = null!;
        public IconButton NextButton { get; private set; } = null!;
        public RoundedButton SkipButton { get; private set; } = null!;
        public RoundedButton FlagButton { get; private set; } = null!;

        /// <summary>What the card says, its counter, and each difficulty's name with how many places it has (test support).</summary>
        public string TitleText => title.Text.ToString();

        public string DescriptionText => description.Text.ToString();
        public string CounterText => counter.Text.ToString();
        public FillFlowContainer<DifficultyPill> Difficulties { get; private set; } = null!;

        private OsuSpriteText title = null!;
        private Container titleRow = null!;
        private SpriteIcon flagIcon = null!;
        private TruncatingSpriteText description = null!;
        private Container counterSpace = null!;
        private OsuSpriteText counter = null!;

        private int shownRevision = -1;

        // The difficulties are only made again when their counts changed, so the one clicked keeps its hover.
        private (ReviewRepeatQuestion Question, int Places, BeatmapInfo? Compared)? counted;

        [BackgroundDependencyLoader]
        private void load()
        {
            RelativeSizeAxes = Axes.Both;
            InternalChild = Card = new InputBlockingContainer
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                Y = -margin,
                Width = max_width,
                AutoSizeAxes = Axes.Y,
                Alpha = 0,
                Masking = true,
                CornerRadius = 10,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Offset = new Vector2(0, 2),
                    Radius = 10,
                    Colour = Color4.Black.Opacity(0.4f),
                },
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colours.Background4,
                    },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(0, 8),
                        Padding = new MarginPadding { Left = 8, Right = 16, Vertical = 12 },
                        Children = new Drawable[]
                        {
                            titleRow = new Container
                            {
                                RelativeSizeAxes = Axes.X,
                                Height = 20,
                                Children = new Drawable[]
                                {
                                    title = new OsuSpriteText
                                    {
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                        X = 8,
                                        Font = OsuFont.GetFont(size: 17, weight: FontWeight.SemiBold),
                                    },
                                    new FillFlowContainer
                                    {
                                        Anchor = Anchor.CentreRight,
                                        Origin = Anchor.CentreRight,
                                        AutoSizeAxes = Axes.Both,
                                        Direction = FillDirection.Horizontal,
                                        Spacing = new Vector2(8, 0),
                                        Children = new Drawable[]
                                        {
                                            flagIcon = new SpriteIcon
                                            {
                                                Anchor = Anchor.CentreLeft,
                                                Origin = Anchor.CentreLeft,
                                                Icon = FontAwesome.Solid.Flag,
                                                Size = new Vector2(13),
                                            },
                                            description = new TruncatingSpriteText
                                            {
                                                Anchor = Anchor.CentreLeft,
                                                Origin = Anchor.CentreLeft,
                                                Font = OsuFont.GetFont(size: 14),
                                                Colour = colours.Content1,
                                            },
                                        },
                                    },
                                },
                            },
                            new GridContainer
                            {
                                RelativeSizeAxes = Axes.X,
                                AutoSizeAxes = Axes.Y,
                                ColumnDimensions = new[]
                                {
                                    new Dimension(GridSizeMode.AutoSize),
                                    new Dimension(),
                                    new Dimension(GridSizeMode.AutoSize),
                                },
                                RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) },
                                Content = new[]
                                {
                                    new Drawable[]
                                    {
                                        new FillFlowContainer
                                        {
                                            AutoSizeAxes = Axes.Both,
                                            Direction = FillDirection.Horizontal,
                                            Spacing = new Vector2(2, 0),
                                            Children = new Drawable[]
                                            {
                                                PreviousButton = arrow(FontAwesome.Solid.ChevronLeft, -1),
                                                counterSpace = new Container
                                                {
                                                    Height = row_height,
                                                    Child = counter = new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.Centre,
                                                        Origin = Anchor.Centre,
                                                        Font = OsuFont.GetFont(size: 16, weight: FontWeight.SemiBold),
                                                    },
                                                },
                                                NextButton = arrow(FontAwesome.Solid.ChevronRight, 1),
                                            },
                                        },
                                        // On to another row when there are more than fit beside the buttons.
                                        Difficulties = new FillFlowContainer<DifficultyPill>
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                            Direction = FillDirection.Full,
                                            Spacing = new Vector2(6),
                                            Padding = new MarginPadding { Horizontal = 8, Top = (row_height - DifficultyPill.HEIGHT) / 2 },
                                        },
                                        new FillFlowContainer
                                        {
                                            AutoSizeAxes = Axes.Both,
                                            Direction = FillDirection.Horizontal,
                                            Spacing = new Vector2(6, 0),
                                            Children = new Drawable[]
                                            {
                                                SkipButton = new RoundedButton
                                                {
                                                    Text = "Skip",
                                                    Width = 72,
                                                    Height = row_height,
                                                    BackgroundColour = colours.Background2,
                                                    Action = () => review.Session?.SkipRepeats(),
                                                },
                                                FlagButton = new RoundedButton
                                                {
                                                    Width = 92,
                                                    Height = row_height,
                                                    Action = () => review.Session?.FlagRepeats(),
                                                },
                                            },
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            };
        }

        private IconButton arrow(IconUsage icon, int by) => new IconButton
        {
            Icon = icon,
            IconScale = new Vector2(0.65f),
            Size = new Vector2(26, row_height),
            Action = () => review.Session?.StepRepeats(by),
        };

        protected override void Update()
        {
            base.Update();

            Card.Width = Math.Clamp(DrawWidth - margin * 2, 0, max_width);
            description.MaxWidth = Math.Max(0, titleRow.DrawWidth - title.X - title.DrawWidth - flagIcon.DrawWidth - 24);

            if (review.Session is not EditorReviewSession session || shownRevision == review.RepeatsRevision)
                return;

            shownRevision = review.RepeatsRevision;

            if (session.Repeats is ReviewRepeatQuestion question)
                show(session, question);
            else
                Card.FadeOut(200, Easing.OutQuint);
        }

        private void show(EditorReviewSession session, ReviewRepeatQuestion question)
        {
            int count = question.Places.Count;
            int kept = question.KeptCount;

            // Of the place gone to, whose times are its own.
            var flag = question.Current?.Flag ?? question.Source;

            title.Text = count == 1 ? "Same mistake in 1 more place" : $"Same mistake in {count} more places";
            flagIcon.Colour = ReviewFlagColours.For(ReviewFlags.KindOf(flag));
            description.Text = ReviewFlagText.Describe(flag);

            counter.Text = $"{question.Position}/{count}";
            // The same for every place, so the arrow under the pointer stays there.
            counterSpace.Width = 24 + 14 * count.ToString().Length;

            FlagButton.Text = kept == count && count > 1 ? $"Flag all {count}" : $"Flag {kept}";
            FlagButton.Enabled.Value = kept > 0;

            if (counted != (question, count, review.ComparedDifficulty))
            {
                counted = (question, count, review.ComparedDifficulty);

                Difficulties.ChildrenEnumerable = question.Places.GroupBy(p => p.Flag.BeatmapId!.Value).Select(places => new DifficultyPill(
                    session.List?.Beatmaps.FirstOrDefault(b => b.Id == places.Key)?.Version ?? string.Empty, places.Count(),
                    places.Key == editorBeatmap.BeatmapInfo.OnlineID || places.Key == review.ComparedDifficulty?.OnlineID)
                {
                    Action = () => session.GoToRepeatsOn(places.Key),
                });
            }

            Card.FadeIn(200, Easing.OutQuint);
        }

        /// <summary>A difficulty with places on it: its name and how many. The open one is lit, and the one it is compared with.</summary>
        public partial class DifficultyPill : OsuClickableContainer
        {
            public const float HEIGHT = 22;

            // Two long ones still fit side by side.
            private const float max_name_width = 80;

            private readonly string name;
            private readonly int count;

            /// <summary>Whether it is on show: the difficulty open in the editor, or the one that is compared with.</summary>
            public readonly bool Open;

            [Resolved]
            private OverlayColourProvider colours { get; set; } = null!;

            private Box background = null!;

            public DifficultyPill(string name, int count, bool open)
            {
                this.name = name;
                this.count = count;
                Open = open;

                AutoSizeAxes = Axes.X;
                Height = HEIGHT;
                Masking = true;
                CornerRadius = HEIGHT / 2;
            }

            /// <summary>The name and the count, as "Hurricane 3" (test support).</summary>
            public string Text => $"{name} {count}";

            [BackgroundDependencyLoader]
            private void load()
            {
                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Open ? colours.Light3 : colours.Background2,
                    },
                    new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.X,
                        RelativeSizeAxes = Axes.Y,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(6, 0),
                        Margin = new MarginPadding { Horizontal = 10 },
                        Children = new Drawable[]
                        {
                            new TruncatingSpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Text = name,
                                MaxWidth = max_name_width,
                                Font = OsuFont.GetFont(size: 13, weight: FontWeight.SemiBold),
                                Colour = Open ? colours.Background6 : colours.Content1,
                            },
                            new OsuSpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Text = count.ToString(),
                                Font = OsuFont.GetFont(size: 13, weight: FontWeight.Bold),
                                Colour = Open ? colours.Background6 : colours.Content2,
                                Alpha = 0.75f,
                            },
                        },
                    },
                };
            }

            protected override bool OnHover(HoverEvent e)
            {
                background.FadeColour(Open ? colours.Light2 : colours.Background1, 200, Easing.OutQuint);
                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeColour(Open ? colours.Light3 : colours.Background2, 200, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }
    }
}
