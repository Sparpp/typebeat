// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osuTK;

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
        /// Whether the heading is shown above the controls. Off while it is on the game's top bar instead.
        /// </summary>
        public bool HeadingShown { get; set; } = true;

        /// <summary>
        /// Whether anything is shown at a position: the line of controls, or a part of the leaderboard.
        /// </summary>
        public bool ShowsSomethingAt(Vector2 screenSpacePosition)
            => headerContainer.ReceivePositionalInputAt(screenSpacePosition)
               || (header.LeaderboardShown.Value && leaderboard.ReceivePositionalInputAt(screenSpacePosition));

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

            header.LeaderboardShown.BindValueChanged(shown => leaderboard.State.Value = shown.NewValue ? Visibility.Visible : Visibility.Hidden, true);
        }

        protected override void Update()
        {
            base.Update();

            header.HeadingShown = HeadingShown;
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
