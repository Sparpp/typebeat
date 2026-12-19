// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Screens.Play.Leaderboards;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapRankingArea
    {
        /// <summary>
        /// The heading of the ranking panel, with the leaderboard's controls: the sort and scope dropdowns on a line of their own below it.
        /// </summary>
        public partial class Header : CompositeDrawable
        {
            private const float heading_line_height = 35f;
            private const float controls_height = 30f;
            private const float spacing = 5f;

            /// <summary>
            /// The height of the bar the heading sits on: the part of the top bar over this panel. Without one (0) the heading
            /// has a line of its own height and nothing behind it.
            /// </summary>
            public float BarHeight
            {
                get => barHeight;
                set
                {
                    if (barHeight == value)
                        return;

                    barHeight = value;

                    if (IsLoaded)
                        updateBar();
                }
            }

            private float barHeight;

            private float headingHeight => barHeight > 0 ? barHeight : heading_line_height;

            /// <summary>
            /// The height the heading and the controls take.
            /// </summary>
            public float TotalHeight => headingHeight + (barHeight > 0 ? spacing : 0) + controls_height + spacing;

            private Container headingLine = null!;
            private Box bar = null!;
            private GridContainer controls = null!;

            private void updateBar()
            {
                headingLine.Height = headingHeight;
                bar.Alpha = barHeight > 0 ? 1 : 0;
                controls.Y = headingHeight + (barHeight > 0 ? spacing : 0);
            }

            private ShearedDropdown<BeatmapLeaderboardScope> scopeDropdown = null!;
            private ShearedDropdown<LeaderboardSortMode> sortDropdown = null!;

            public IBindable<BeatmapLeaderboardScope> Scope => scopeDropdown.Current;

            /// <summary>
            /// The stored detail tab, which also carries the leaderboard scope last chosen.
            /// </summary>
            private readonly Bindable<BeatmapDetailTab> configDetailTab = new Bindable<BeatmapDetailTab>();

            public IBindable<LeaderboardSortMode> Sorting => sortDropdown.Current;

            private readonly Bindable<LeaderboardSortMode> configLeaderboardSortMode = new Bindable<LeaderboardSortMode>();

            [BackgroundDependencyLoader]
            private void load(OsuConfigManager config)
            {
                InternalChildren = new Drawable[]
                {
                    headingLine = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Children = new Drawable[]
                        {
                            // The top bar's own colour.
                            bar = new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = OsuColour.Gray(0.1f),
                            },
                            new SectionHeading(SongSelectStrings.Ranking)
                            {
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                            },
                        },
                    },
                    controls = new GridContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = controls_height,
                        RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) },
                        ColumnDimensions = new[]
                        {
                            new Dimension(),
                            new Dimension(GridSizeMode.Absolute, spacing),
                            new Dimension(),
                        },
                        Content = new[]
                        {
                            new Drawable[]
                            {
                                sortDropdown = new ShearedDropdown<LeaderboardSortMode>(BeatmapLeaderboardWedgeStrings.Sort)
                                {
                                    RelativeSizeAxes = Axes.X,
                                    Items = Enum.GetValues<LeaderboardSortMode>(),
                                },
                                Empty(),
                                scopeDropdown = new ScopeDropdown
                                {
                                    RelativeSizeAxes = Axes.X,
                                    Current = { Value = BeatmapLeaderboardScope.Global },
                                },
                            },
                        },
                    },
                };

                updateBar();

                config.BindWith(OsuSetting.BeatmapDetailTab, configDetailTab);
                config.BindWith(OsuSetting.BeatmapLeaderboardSortMode, configLeaderboardSortMode);
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                scopeDropdown.Current.Value = tryMapDetailTabToLeaderboardScope(configDetailTab.Value) ?? scopeDropdown.Current.Value;

                // Details and Ranking are both shown now, so the stored tab only changes when the scope does.
                scopeDropdown.Current.BindValueChanged(scope => configDetailTab.Value = mapLeaderboardScopeToDetailTab(scope.NewValue));

                scopeDropdown.Current.BindValueChanged(scope =>
                {
                    sortDropdown.Current.Disabled = false;

                    if (scope.NewValue == BeatmapLeaderboardScope.Local)
                    {
                        sortDropdown.Current.BindTo(configLeaderboardSortMode);
                    }
                    else
                    {
                        // future implementation when we have web-side support.
                        sortDropdown.Current.UnbindFrom(configLeaderboardSortMode);
                        sortDropdown.Current.Value = LeaderboardSortMode.Score;
                        sortDropdown.Current.Disabled = true;
                    }
                }, true);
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

            private partial class ScopeDropdown : ShearedDropdown<BeatmapLeaderboardScope>
            {
                public ScopeDropdown()
                    : base(BeatmapLeaderboardWedgeStrings.Scope)
                {
                    Items = Enum.GetValues<BeatmapLeaderboardScope>();
                }

                protected override LocalisableString GenerateItemText(BeatmapLeaderboardScope item) => item.GetLocalisableDescription();
            }
        }
    }
}
