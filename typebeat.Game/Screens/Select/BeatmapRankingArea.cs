// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Configuration;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Play.Leaderboards;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Song select's centre column: the beatmap's leaderboard, with its heading and controls above it where those are not on the
    /// game's top bar.
    /// </summary>
    public partial class BeatmapRankingArea : VisibilityContainer
    {
        private const float header_height = 35f;

        private Header header = null!;
        private BeatmapLeaderboardWedge leaderboard = null!;
        private Container leaderboardContainer = null!;

        /// <summary>
        /// Which scores are shown.
        /// </summary>
        private readonly Bindable<BeatmapLeaderboardScope> scope = new Bindable<BeatmapLeaderboardScope>(BeatmapLeaderboardScope.Global);

        /// <summary>
        /// Whether the leaderboard is shown. Kept while the selection changes.
        /// </summary>
        private readonly BindableBool leaderboardShown = new BindableBool(true);

        /// <summary>
        /// The stored detail tab, which also carries the leaderboard scope last chosen.
        /// </summary>
        private readonly Bindable<BeatmapDetailTab> configDetailTab = new Bindable<BeatmapDetailTab>();

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        /// <summary>
        /// Whether the heading and the controls are shown above the leaderboard. Off while they are on the game's top bar instead
        /// (see <see cref="CreateHeader"/>), which leaves the leaderboard their space.
        /// </summary>
        public bool HeadingShown { get; set; } = true;

        /// <summary>
        /// Whether anything is shown at a position: the line of controls, or a part of the leaderboard.
        /// </summary>
        public bool ShowsSomethingAt(Vector2 screenSpacePosition)
            => (HeadingShown && header.ReceivePositionalInputAt(screenSpacePosition))
               || (leaderboardShown.Value && leaderboard.ReceivePositionalInputAt(screenSpacePosition));

        /// <summary>
        /// Creates a heading with controls for this leaderboard, to be shown elsewhere.
        /// </summary>
        public Header CreateHeader() => new Header(colourProvider)
        {
            Scope = { BindTarget = scope },
            LeaderboardShown = { BindTarget = leaderboardShown },
        };

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            config.BindWith(OsuSetting.BeatmapDetailTab, configDetailTab);

            scope.Value = tryMapDetailTabToLeaderboardScope(configDetailTab.Value) ?? scope.Value;

            // Details and Ranking are both shown now, so the stored tab only changes when the scope does.
            scope.BindValueChanged(s => configDetailTab.Value = mapLeaderboardScopeToDetailTab(s.NewValue));

            header = CreateHeader();
            header.RelativeSizeAxes = Axes.X;
            header.Height = header_height;

            InternalChildren = new Drawable[]
            {
                header,
                leaderboardContainer = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Depth = 1f,
                    Child = leaderboard = new BeatmapLeaderboardWedge { Scope = { BindTarget = scope } },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            leaderboardShown.BindValueChanged(shown => leaderboard.State.Value = shown.NewValue ? Visibility.Visible : Visibility.Hidden, true);
        }

        protected override void Update()
        {
            base.Update();

            header.Alpha = HeadingShown ? 1 : 0;
            leaderboardContainer.Padding = new MarginPadding { Top = HeadingShown ? header_height : 0 };
        }

        protected override void PopIn()
        {
            this.FadeIn(SongSelect.ENTER_DURATION / 3, Easing.In);
        }

        protected override void PopOut()
        {
            this.FadeOut(SongSelect.ENTER_DURATION / 3, Easing.In);
        }

        public void Refresh() => leaderboard.RefetchScores();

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
