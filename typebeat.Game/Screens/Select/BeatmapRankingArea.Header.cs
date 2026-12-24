// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Play.Leaderboards;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapRankingArea
    {
        /// <summary>
        /// The line over the leaderboard: its heading in the middle, at the left which scores are shown, switching between them when
        /// clicked, and at the right the eye that hides them. On the game's top bar, or above the leaderboard without one.
        /// </summary>
        public partial class Header : CompositeDrawable
        {
            private const float controls_height = 22f;
            private const double controls_fade_duration = 200;

            private const float side_padding = 10;
            private const float scope_spacing = 4;

            public readonly Bindable<BeatmapLeaderboardScope> Scope = new Bindable<BeatmapLeaderboardScope>();

            public readonly BindableBool LeaderboardShown = new BindableBool(true);

            // The top bar has none of its own.
            [Cached]
            private readonly OverlayColourProvider colourProvider;

            private SectionHeading heading = null!;
            private Container controls = null!;
            private FillFlowContainer scope = null!;
            private OsuSpriteText showing = null!;
            private ScopeDropdown scopeDropdown = null!;
            private VisibilityButton visibilityButton = null!;

            private bool controlsShown = true;

            /// <summary>
            /// Whether the controls are there next to the heading.
            /// </summary>
            public bool ControlsShown
            {
                get => controlsShown;
                set
                {
                    if (controlsShown == value)
                        return;

                    controlsShown = value;

                    if (IsLoaded)
                        controls.FadeTo(value ? 1 : 0, controls_fade_duration, Easing.OutQuint);
                }
            }

            /// <summary>
            /// How much of the header's right end, while it is in its place, something else covers. The controls stay clear of that,
            /// and the heading leaves the middle only if they need the room.
            /// </summary>
            public float CoveredAtTheRight { get; set; }

            /// <summary>
            /// The same at its left end. Below zero while there is room to spare, which the header may move into.
            /// </summary>
            public float CoveredAtTheLeft { get; set; } = float.MinValue;

            public Header(OverlayColourProvider colourProvider)
            {
                this.colourProvider = colourProvider;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                InternalChildren = new Drawable[]
                {
                    heading = new SectionHeading(SongSelectStrings.Leaderboard, colourProvider)
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                    },
                    controls = new Container
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        RelativeSizeAxes = Axes.X,
                        Height = controls_height,
                        Children = new Drawable[]
                        {
                            scope = new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                                Padding = new MarginPadding { Left = side_padding },
                                Spacing = new Vector2(scope_spacing, 0),
                                Children = new Drawable[]
                                {
                                    showing = new OsuSpriteText
                                    {
                                        Margin = new MarginPadding { Vertical = ScopeDropdown.TEXT_MARGIN },
                                        Text = BeatmapLeaderboardWedgeStrings.Showing,
                                        Font = OsuFont.Style.Body,
                                        Colour = colourProvider.Content2,
                                    },
                                    scopeDropdown = new ScopeDropdown
                                    {
                                        Width = 120,
                                        Items = Enum.GetValues<BeatmapLeaderboardScope>(),
                                        Current = { BindTarget = Scope },
                                    },
                                },
                            },
                            visibilityButton = new VisibilityButton
                            {
                                Anchor = Anchor.TopRight,
                                Origin = Anchor.TopRight,
                                Size = new Vector2(30, controls_height),
                                X = -side_padding,
                                Shown = { BindTarget = LeaderboardShown },
                            },
                        },
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                controls.Alpha = controlsShown ? 1 : 0;
            }

            protected override void Update()
            {
                base.Update();

                float roomForTheButton = DrawWidth / 2 - CoveredAtTheRight - heading.DrawWidth / 2;

                X = Math.Min(0, roomForTheButton - (visibilityButton.DrawWidth - visibilityButton.X));
                controls.Padding = new MarginPadding { Right = Math.Max(0, CoveredAtTheRight + X) };

                // Nor may the left end lie over the bar's buttons there. The word before the scope is the first to go for want of room.
                float scopeStart = Math.Max(side_padding, CoveredAtTheLeft - X + scope_spacing);
                float scopeWidth = ToLocalSpace(scopeDropdown.WordQuad.TopRight).X - ToLocalSpace(scopeDropdown.WordQuad.TopLeft).X;
                float buttonStart = DrawWidth - controls.Padding.Right + visibilityButton.X - visibilityButton.DrawWidth;
                scope.Padding = new MarginPadding { Left = scopeStart };
                showing.Alpha = scopeStart + showing.DrawWidth + scope_spacing + scopeWidth > buttonStart ? 0 : 1;

                // On a narrow screen the heading would lie over which scores are shown, and neither could be read.
                float scopeEnd = ToLocalSpace(scopeDropdown.WordQuad.TopRight).X;
                heading.Alpha = controlsShown && scopeEnd > (DrawWidth - heading.DrawWidth) / 2 ? 0 : 1;
            }
        }
    }
}
