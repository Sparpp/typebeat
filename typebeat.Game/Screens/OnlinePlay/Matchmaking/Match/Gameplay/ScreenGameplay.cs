// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.OnlinePlay.Multiplayer;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Play.Leaderboards;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.Match.Gameplay
{
    public partial class ScreenGameplay : MultiplayerPlayer
    {
        private readonly int teamSize;
        private readonly SidesLeaderboardProvider scores;

        public ScreenGameplay(Room room, PlaylistItem playlistItem, MultiplayerRoomUser[] users, int[] opponentIds)
            : this(room, playlistItem, users, new SidesLeaderboardProvider(users, opponentIds), opponentIds.Length)
        {
        }

        private ScreenGameplay(Room room, PlaylistItem playlistItem, MultiplayerRoomUser[] users, SidesLeaderboardProvider scores, int teamSize)
            : base(room, playlistItem, users, showFailingOverlay: false, scores)
        {
            this.scores = scores;
            this.teamSize = teamSize;
        }

        // The scores of both sides and the crown show who leads, and this one knows a single list of players.
        protected override bool ShowPosition => false;

        protected override void ShowTeamScores(BindableLong team1Score, BindableLong team2Score)
        {
            LoadComponentAsync(new SidesScoreDisplay
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
                Y = 84,
                Scale = new Vector2(0.5f),
                FullBarLead = 400_000 * teamSize,
                Team1Score = { BindTarget = team1Score },
                Team2Score = { BindTarget = team2Score },
            }, display =>
            {
                HUDOverlay.Add(display);
                HUDOverlay.ShowHud.BindValueChanged(shown => display.FadeTo(shown.NewValue ? 1 : 0, HUDOverlay.FADE_DURATION, HUDOverlay.FADE_EASING), true);
            });

            LoadComponentAsync(new OpponentScores(scores.Opponents)
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
            }, HUDOverlay.TopRightElements.Add);
        }

        private partial class OpponentScores : Container
        {
            [Cached(typeof(IGameplayLeaderboardProvider))]
            private readonly IGameplayLeaderboardProvider provider;

            public OpponentScores(IGameplayLeaderboardProvider provider)
            {
                this.provider = provider;
                AutoSizeAxes = Axes.Both;
                Child = new DrawableGameplayLeaderboard
                {
                    AlignRight = true,
                    CollapseDuringGameplay = { Value = false },
                };
            }
        }

        protected override async Task PrepareScoreForResultsAsync(Score score)
        {
            await base.PrepareScoreForResultsAsync(score).ConfigureAwait(false);

            Scheduler.Add(() =>
            {
                if (this.IsCurrentScreen())
                    this.Exit();
            });
        }
    }
}
