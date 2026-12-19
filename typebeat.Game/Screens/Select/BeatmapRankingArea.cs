// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Song select's right wing: the beatmap's leaderboard, with its heading and controls above it.
    /// </summary>
    public partial class BeatmapRankingArea : VisibilityContainer
    {
        private Header header = null!;
        private BeatmapLeaderboardWedge leaderboard = null!;

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = Header.HEIGHT,
                    Padding = new MarginPadding { Right = OsuGame.SCREEN_EDGE_MARGIN },
                    Child = header = new Header { RelativeSizeAxes = Axes.Both },
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Top = Header.HEIGHT, Right = OsuGame.SCREEN_EDGE_MARGIN },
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
            leaderboard.FilterBySelectedMods.BindTarget = header.FilterBySelectedMods;

            leaderboard.Show();
        }

        protected override void PopIn()
        {
            this.MoveToX(0, SongSelect.ENTER_DURATION, Easing.OutQuint)
                .FadeIn(SongSelect.ENTER_DURATION / 3, Easing.In);
        }

        protected override void PopOut()
        {
            this.MoveToX(150, SongSelect.ENTER_DURATION, Easing.OutQuint)
                .FadeOut(SongSelect.ENTER_DURATION / 3, Easing.In);
        }

        public void Refresh() => leaderboard.RefetchScores();
    }
}
