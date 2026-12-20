// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Configuration;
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
        /// The heading of the ranking panel, with the line below it that says which scores are shown, switches between
        /// them and hides them.
        /// </summary>
        public partial class Header : CompositeDrawable
        {
            private const float heading_line_height = 35f;
            private const float controls_height = 22f;

            /// <summary>
            /// How far the controls row ("Showing" and the eye) sits from where the layout puts it, negative is up. Moves the row
            /// only: the backdrop and the scores below keep their places. Only under the top bar; with its own heading line the
            /// row keeps clear of the heading.
            /// </summary>
            private const float controls_offset = -2f;
            private const float spacing = 5f;

            /// <summary>
            /// How far the backdrop reaches above the controls while it cannot reach up to the top bar. Below, it ends with the controls,
            /// which leaves the whole gap above the scores (the leaderboard's own top padding), as wide as the one under the search box.
            /// </summary>
            private const float backdrop_top_extent = 4f;

            private const float backdrop_corner_radius = 10f;

            /// <summary>
            /// Whether the heading has its line above the controls (see <see cref="BeatmapRankingArea.HeadingShown"/>).
            /// </summary>
            public bool HeadingShown { get; set; } = true;

            private float controlsTop => HeadingShown ? heading_line_height : spacing;

            /// <summary>
            /// The height the heading and the controls take.
            /// </summary>
            public float TotalHeight => controlsTop + controls_height;

            private Container headingLine = null!;
            private Container controlsLine = null!;
            private Container backdrop = null!;

            protected override void Update()
            {
                base.Update();

                headingLine.Alpha = HeadingShown ? 1 : 0;
                controlsLine.Y = controlsTop + (HeadingShown ? 0 : controls_offset);

                // Without the heading line, the top of this header is the bottom edge of the top bar, so the backdrop hangs from it.
                float backdropTop = HeadingShown ? controlsTop - backdrop_top_extent : 0;
                backdrop.Y = backdropTop;
                backdrop.Height = TotalHeight - backdropTop;
            }

            private ScopeDropdown scopeDropdown = null!;

            public IBindable<BeatmapLeaderboardScope> Scope => scopeDropdown.Current;

            /// <summary>
            /// Whether the leaderboard is shown. Kept while the selection changes.
            /// </summary>
            public readonly BindableBool LeaderboardShown = new BindableBool(true);

            /// <summary>
            /// The stored detail tab, which also carries the leaderboard scope last chosen.
            /// </summary>
            private readonly Bindable<BeatmapDetailTab> configDetailTab = new Bindable<BeatmapDetailTab>();

            [BackgroundDependencyLoader]
            private void load(OsuConfigManager config, OverlayColourProvider colourProvider)
            {
                InternalChildren = new Drawable[]
                {
                    // Keeps the line readable over a bright background, in the score rows' own grey. Square at the top and rounded
                    // at the bottom: the outer container cuts off the rounded top of the taller one inside it.
                    backdrop = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Masking = true,
                        Padding = new MarginPadding { Top = -backdrop_corner_radius },
                        Child = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            CornerRadius = backdrop_corner_radius,
                            Masking = true,
                            Child = new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = colourProvider.Background3,
                                Alpha = 0.4f,
                            },
                        },
                    },
                    headingLine = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = heading_line_height,
                        Child = new SectionHeading(SongSelectStrings.Leaderboard)
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                        },
                    },
                    controlsLine = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = controls_height,
                        Children = new Drawable[]
                        {
                            new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                                Padding = new MarginPadding { Left = 10 },
                                Spacing = new Vector2(4, 0),
                                Children = new Drawable[]
                                {
                                    new OsuSpriteText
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
                                        Current = { Value = BeatmapLeaderboardScope.Global },
                                    },
                                },
                            },
                            new VisibilityButton
                            {
                                Anchor = Anchor.TopRight,
                                Origin = Anchor.TopRight,
                                Size = new Vector2(30, controls_height),
                                X = -10,
                                Shown = { BindTarget = LeaderboardShown },
                            },
                        },
                    },
                };

                config.BindWith(OsuSetting.BeatmapDetailTab, configDetailTab);
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                scopeDropdown.Current.Value = tryMapDetailTabToLeaderboardScope(configDetailTab.Value) ?? scopeDropdown.Current.Value;

                // Details and Ranking are both shown now, so the stored tab only changes when the scope does.
                scopeDropdown.Current.BindValueChanged(scope => configDetailTab.Value = mapLeaderboardScopeToDetailTab(scope.NewValue));
            }

            #region Reading / writing state from / to configuration

            private static BeatmapLeaderboardScope? tryMapDetailTabToLeaderboardScope(BeatmapDetailTab tab)
            {
                switch (tab)
                {
                    case BeatmapDetailTab.Local:
                        return BeatmapLeaderboardScope.Local;

                    case BeatmapDetailTab.Country:
                        return BeatmapLeaderboardScope.Country;

                    case BeatmapDetailTab.Global:
                        return BeatmapLeaderboardScope.Global;

                    case BeatmapDetailTab.Friends:
                        return BeatmapLeaderboardScope.Friend;

                    case BeatmapDetailTab.Team:
                        return BeatmapLeaderboardScope.Team;

                    default:
                        return null;
                }
            }

            private static BeatmapDetailTab mapLeaderboardScopeToDetailTab(BeatmapLeaderboardScope scope)
            {
                switch (scope)
                {
                    case BeatmapLeaderboardScope.Local:
                        return BeatmapDetailTab.Local;

                    case BeatmapLeaderboardScope.Country:
                        return BeatmapDetailTab.Country;

                    case BeatmapLeaderboardScope.Global:
                        return BeatmapDetailTab.Global;

                    case BeatmapLeaderboardScope.Friend:
                        return BeatmapDetailTab.Friends;

                    case BeatmapLeaderboardScope.Team:
                        return BeatmapDetailTab.Team;

                    default:
                        throw new ArgumentOutOfRangeException(nameof(scope), scope, null);
                }
            }

            #endregion
        }
    }
}
