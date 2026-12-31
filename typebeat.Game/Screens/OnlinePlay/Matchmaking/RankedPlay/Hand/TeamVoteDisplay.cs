// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Online.RankedPlay;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Hand
{
    /// <summary>
    /// Shows in 2v2 what the teammate does with the hand both share, on the cards themselves and in a short text beside them.
    /// </summary>
    public partial class TeamVoteDisplay : CompositeDrawable
    {
        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        [Resolved]
        private RankedPlayMatchInfo matchInfo { get; set; } = null!;

        private readonly PlayerHandOfCards playerHand;
        private readonly RankedPlayStage stage;

        private readonly HashSet<Guid> teammateSelection = new HashSet<Guid>();

        private OsuTextFlowContainer hint = null!;
        private OsuSpriteText status = null!;

        /// <param name="playerHand">The hand of the local user's side.</param>
        /// <param name="stage">The stage in which the two vote, either <see cref="RankedPlayStage.CardDiscard"/> or <see cref="RankedPlayStage.CardPlay"/>.</param>
        public TeamVoteDisplay(PlayerHandOfCards playerHand, RankedPlayStage stage)
        {
            this.playerHand = playerHand;
            this.stage = stage;

            // Below the stage's caption, as wide as the space beside the cards.
            Position = new Vector2(20, 178);
            Width = 300;
            AutoSizeAxes = Axes.Y;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChild = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(12),
                Children =
                [
                    hint = new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 17))
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                    },
                    status = new OsuSpriteText
                    {
                        Font = OsuFont.TorusAlternate.With(size: 20, weight: FontWeight.SemiBold),
                    },
                ]
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            client.MatchEvent += onMatchEvent;
            client.MatchRoomStateChanged += updateText;

            updateText();
        }

        private void onMatchEvent(MatchServerEvent e)
        {
            if (e is not RankedPlayCardHandReplayEvent replayEvent || replayEvent.UserId != matchInfo.Teammate?.Id)
                return;

            foreach (var (id, state) in replayEvent.Frames.SelectMany(f => f.Cards))
            {
                if (state.Selected)
                    teammateSelection.Add(id);
                else
                    teammateSelection.Remove(id);
            }
        }

        private void updateText(MatchRoomState? _ = null)
        {
            if (matchInfo.Teammate == null || matchInfo.RoomState.Stage != stage)
            {
                this.FadeOut(200);
                return;
            }

            string teammate = matchInfo.Teammate.Username;

            if (!matchInfo.IsTeammatePresent)
                hint.Text = RankedPlayStrings.TeammateAway(teammate);
            else
                hint.Text = stage == RankedPlayStage.CardDiscard ? RankedPlayStrings.DiscardHint(teammate) : RankedPlayStrings.VoteHint(teammate);

            status.Text = getStatus(teammate);
        }

        private LocalisableString getStatus(string teammate)
        {
            var roomState = matchInfo.RoomState;
            bool hasVoted = roomState.Votes.ContainsKey(matchInfo.LocalUserId);

            if (hasVoted && !matchInfo.PlayerIds.Any(isVoteMissing))
                return matchInfo.OpponentIds.Any(isVoteMissing) && stage == RankedPlayStage.CardDiscard ? RankedPlayStrings.WaitingForOtherTeam : string.Empty;

            if (hasVoted)
                return RankedPlayStrings.WaitingForTeammate(teammate);

            if (roomState.Votes.ContainsKey(matchInfo.Teammate!.Id))
                return stage == RankedPlayStage.CardDiscard ? RankedPlayStrings.TeammateConfirmed(teammate) : RankedPlayStrings.TeammateVoted(teammate);

            return string.Empty;

            bool isVoteMissing(int id) => !roomState.Votes.ContainsKey(id) && !roomState.DisconnectedUsers.Contains(id);
        }

        protected override void Update()
        {
            base.Update();

            // Every frame, as cards join the hand one by one.
            foreach (var user in matchInfo.PlayerUsers)
            {
                bool settled = matchInfo.RoomState.Votes.TryGetValue(user.Id, out var vote);
                bool isTeammate = user.Id != matchInfo.LocalUserId && matchInfo.IsTeammatePresent;

                foreach (var card in playerHand.Cards.OfType<PlayerHandOfCards.PlayerHandCard>())
                {
                    var item = card.Item.Card;
                    card.SetMark(user, settled ? vote!.Contains(item) : isTeammate && teammateSelection.Contains(item.ID), settled);
                }
            }
        }

        protected override void Dispose(bool isDisposing)
        {
            if (client.IsNotNull())
            {
                client.MatchEvent -= onMatchEvent;
                client.MatchRoomStateChanged -= updateText;
            }

            base.Dispose(isDisposing);
        }
    }
}
