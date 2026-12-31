// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Bindables;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay;
using typebeat.Game.Screens.Play.Leaderboards;
using osuTK.Graphics;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.Match.Gameplay
{
    /// <summary>
    /// The live scores of a match between two sides. The local user's side is team 0 and in <see cref="Scores"/>, the other is team 1 and in <see cref="Opponents"/>.
    /// </summary>
    public partial class SidesLeaderboardProvider : MultiplayerLeaderboardProvider
    {
        public override IBindableList<GameplayLeaderboardScore> Scores => ownScores;

        public readonly IGameplayLeaderboardProvider Opponents;

        private readonly BindableList<GameplayLeaderboardScore> ownScores = new BindableList<GameplayLeaderboardScore>();
        private readonly int[] opponentIds;

        public SidesLeaderboardProvider(MultiplayerRoomUser[] users, int[] opponentIds)
            : base(users)
        {
            this.opponentIds = opponentIds;

            var opponentScores = new BindableList<GameplayLeaderboardScore>();
            Opponents = new OpponentProvider(opponentScores);

            base.Scores.BindCollectionChanged((_, e) =>
            {
                foreach (var score in e.NewItems?.Cast<GameplayLeaderboardScore>() ?? [])
                    (opponentIds.Contains(score.User.OnlineID) ? opponentScores : ownScores).Add(score);
            });
        }

        protected override int? GetTeam(MultiplayerRoomUser user) => opponentIds.Contains(user.UserID) ? 1 : 0;

        protected override Color4 GetTeamColour(int team) => (team == 0 ? RankedPlayColourScheme.BLUE : RankedPlayColourScheme.RED).Primary;

        private class OpponentProvider(IBindableList<GameplayLeaderboardScore> scores) : IGameplayLeaderboardProvider
        {
            public IBindableList<GameplayLeaderboardScore> Scores => scores;
        }
    }
}
