// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Song select's centre column: the beatmap's leaderboard, with its heading and controls above it.
    /// </summary>
    public partial class BeatmapRankingArea : VisibilityContainer
    {
        private Header header = null!;
        private BeatmapLeaderboardWedge leaderboard = null!;
        private Container headerContainer = null!;
        private Container leaderboardContainer = null!;

        /// <summary>
        /// The height of the part of the top bar over this panel, which the heading sits on (see <see cref="Header.BarHeight"/>).
        /// </summary>
        public float TopBarHeight { get; set; }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                headerContainer = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Child = header = new Header { RelativeSizeAxes = Axes.Both },
                },
                leaderboardContainer = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Depth = 1f,
                    Child = leaderboard = new BeatmapLeaderboardWedge(),
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // The header's controls exist once it has loaded, which it has by now.
            leaderboard.Scope.BindTarget = header.Scope;
            leaderboard.Sorting.BindTarget = header.Sorting;

            leaderboard.Show();
        }

        protected override void Update()
        {
            base.Update();

            header.BarHeight = TopBarHeight;
            headerContainer.Height = header.TotalHeight;
            leaderboardContainer.Padding = new MarginPadding { Top = header.TotalHeight };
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
    }
}
