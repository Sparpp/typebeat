// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;

namespace typebeat.Game.Overlays.BeatmapListing
{
    /// <summary>
    /// The website listing's "Search filters" guide, under the search box: collapsed to its heading until clicked.
    /// The server reads the keywords out of the query itself, so this only lists them. The rows and the line under them are
    /// the website's (typebeat-web <c>Pages/Beatmapsets/Index.cshtml</c>), so a keyword added there belongs here too.
    /// </summary>
    public partial class BeatmapListingSearchGuide : CompositeDrawable
    {
        private static readonly (string Keyword, string Description, string[] Examples)[] rows =
        {
            (@"title:", @"title", new[] { @"title:rhapsody" }),
            (@"artist:", @"artist", new[] { @"artist:""daft punk""" }),
            (@"creator:", @"mapper", new[] { @"creator:neon" }),
            (@"source:", @"source", new[] { @"source:anime" }),
            (@"tag:", @"tags", new[] { @"tag:vocaloid" }),
            (@"lyrics:", @"lyrics", new[] { @"lyrics:""neon night""" }),
            (@"language:", @"song language", new[] { @"lang:jp" }),
            (@"star:", @"star rating", new[] { @"star:4-6", @"stars>4", @"stars=4.07" }),
            (@"target:", @"target WPM", new[] { @"target:>120" }),
            (@"wpm:", @"average WPM", new[] { @"wpm:>120" }),
            (@"cpm:", @"average characters per minute", new[] { @"cpm:>600" }),
            (@"freestyle:", @"freestyle percentage", new[] { @"freestyle:>50" }),
            (@"length:", @"length", new[] { @"length:>1:30" }),
            (@"bpm:", @"BPM", new[] { @"bpm:120-140" }),
            (@"date:", @"date submitted", new[] { @"date:>2026-01-01" }),
            (@"explicit:", @"explicit content", new[] { @"explicit:no" }),
            (@"id:", @"beatmap ID", new[] { @"id:200" }),
        };

        /// <summary>Whether the keywords are shown under the heading.</summary>
        public readonly BindableBool Expanded = new BindableBool();

        private SpriteIcon icon = null!;
        private Container body = null!;

        public BeatmapListingSearchGuide()
        {
            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;

            // In line with the filter rows below.
            Padding = new MarginPadding { Horizontal = 10 };
        }

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            InternalChild = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 8),
                Children = new Drawable[]
                {
                    new OsuHoverContainer
                    {
                        AutoSizeAxes = Axes.Both,
                        IdleColour = colourProvider.Light2,
                        HoverColour = colourProvider.Content1,
                        Action = Expanded.Toggle,
                        Child = new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(5, 0),
                            Children = new Drawable[]
                            {
                                // Boxed, so the heading does not shift when the two carets' widths differ.
                                new Container
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Size = new Vector2(10),
                                    Child = icon = new SpriteIcon
                                    {
                                        Anchor = Anchor.Centre,
                                        Origin = Anchor.Centre,
                                        RelativeSizeAxes = Axes.Both,
                                    },
                                },
                                new OsuSpriteText
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Font = OsuFont.GetFont(size: 13),
                                    Text = @"Search filters",
                                },
                            },
                        },
                    },
                    body = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Masking = true,
                        CornerRadius = 4,
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = colourProvider.Background5,
                            },
                            new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.X,
                                AutoSizeAxes = Axes.Y,
                                Direction = FillDirection.Vertical,
                                Padding = new MarginPadding { Horizontal = 15, Vertical = 10 },
                                Spacing = new Vector2(0, 8),
                                Children = new Drawable[]
                                {
                                    new GridContainer
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        AutoSizeAxes = Axes.Y,
                                        ColumnDimensions = new[]
                                        {
                                            new Dimension(GridSizeMode.AutoSize),
                                            new Dimension(GridSizeMode.AutoSize),
                                            new Dimension(),
                                        },
                                        RowDimensions = rows.Select(_ => new Dimension(GridSizeMode.AutoSize)).ToArray(),
                                        Content = rows.Select(row => new Drawable[]
                                        {
                                            cell(code(row.Keyword, colourProvider.Highlight1, colourProvider.Background3)),
                                            cell(text(row.Description, colourProvider.Foreground1)),
                                            cell(row.Examples.Select(e => code(e, colourProvider.Content1, colourProvider.Background3)).ToArray()),
                                        }).ToArray(),
                                    },
                                    cell(
                                        text(@"To use excluding filters, add a", colourProvider.Light2),
                                        code(@"!", colourProvider.Content1, colourProvider.Background3),
                                        text(@"before (e.g.", colourProvider.Light2),
                                        code(@"tag!=rap", colourProvider.Content1, colourProvider.Background3),
                                        text(@")", colourProvider.Light2)
                                    ).With(line => line.Spacing = new Vector2(4, 0)),
                                },
                            },
                        },
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Expanded.BindValueChanged(expanded =>
            {
                icon.Icon = expanded.NewValue ? FontAwesome.Solid.CaretDown : FontAwesome.Solid.CaretRight;
                body.FadeTo(expanded.NewValue ? 1 : 0, expanded.NewValue ? 200 : 0, Easing.OutQuint);
            }, true);
        }

        private static FillFlowContainer cell(params Drawable[] content)
        {
            content.ForEach(d =>
            {
                d.Anchor = Anchor.CentreLeft;
                d.Origin = Anchor.CentreLeft;
            });

            return new FillFlowContainer
            {
                AutoSizeAxes = Axes.X,
                Height = 22,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(8, 0),
                Margin = new MarginPadding { Right = 20 },
                Children = content,
            };
        }

        private static Drawable text(string text, Color4 colour) => new OsuSpriteText
        {
            Font = OsuFont.GetFont(size: 13),
            Colour = colour,
            Text = text,
        };

        /// <summary>Text to type into the search box, on the website's code background.</summary>
        private static Drawable code(LocalisableString text, Color4 colour, Color4 background) => new Container
        {
            AutoSizeAxes = Axes.Both,
            Masking = true,
            CornerRadius = 3,
            Children = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = background,
                },
                new OsuSpriteText
                {
                    Margin = new MarginPadding { Horizontal = 5, Vertical = 1 },
                    Font = OsuFont.GetFont(size: 13),
                    Colour = colour,
                    Text = text,
                },
            },
        };
    }
}
