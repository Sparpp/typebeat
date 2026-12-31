// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Online.RankedPlay;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public partial class RankedPlayMatchInfo : Component
    {
        /// <summary>
        /// Cards belonging to the player.
        /// </summary>
        public IReadOnlyList<RankedPlayCardWithPlaylistItem> PlayerCards => playerCards;

        /// <summary>
        /// Cards belonging to the opponent.
        /// </summary>
        public IReadOnlyList<RankedPlayCardWithPlaylistItem> OpponentCards => opponentCards;

        /// <summary>
        /// The last card that was played.
        /// </summary>
        public RankedPlayCardWithPlaylistItem? LastPlayedCard { get; private set; }

        /// <summary>
        /// The current room stage.
        /// </summary>
        public IBindable<RankedPlayStage> Stage => stage;

        /// <summary>
        /// Fired when a card gets added to the player's hand.
        /// </summary>
        public event Action<RankedPlayCardWithPlaylistItem>? PlayerCardAdded;

        /// <summary>
        /// Fired when a card gets removed from the player's hand, i.e. by being discarded.
        /// </summary>
        public event Action<RankedPlayCardWithPlaylistItem>? PlayerCardRemoved;

        /// <summary>
        /// Fired when a card gets added to the opponent's hand.
        /// </summary>
        public event Action<RankedPlayCardWithPlaylistItem>? OpponentCardAdded;

        /// <summary>
        /// Fired when a card gets removed from the player's hand, i.e. by being discarded.
        /// </summary>
        public event Action<RankedPlayCardWithPlaylistItem>? OpponentCardRemoved;

        /// <summary>
        /// Fired when the active player plays a card.
        /// </summary>
        public event Action<RankedPlayCardWithPlaylistItem>? CardPlayed;

        /// <summary>
        /// The player's health
        /// </summary>
        public readonly BindableInt PlayerHealth = new BindableInt { MinValue = 0, MaxValue = 1_000_000, Value = 1_000_000 };

        /// <summary>
        /// The opponent's health
        /// </summary>
        public readonly BindableInt OpponentHealth = new BindableInt { MinValue = 0, MaxValue = 1_000_000, Value = 1_000_000 };

        public RankedPlayRoomState RoomState { get; private set; }

        /// <summary>
        /// The key of the local user's side in <see cref="RankedPlayRoomState.Users"/>, also used by the card events and the active and winning user.
        /// </summary>
        public int PlayerId => RoomState.GetSide(LocalUserId);

        /// <summary>
        /// The key of the other side, 0 while nobody has taken it.
        /// </summary>
        public int OpponentId => RoomState.Users.Keys.FirstOrDefault(id => id != PlayerId);

        public int LocalUserId => api.LocalUser.Value.OnlineID;

        /// <summary>
        /// Everybody on the local user's side, the local user first.
        /// </summary>
        public int[] PlayerIds => RoomState.GetPlayers(PlayerId).OrderBy(id => id != LocalUserId).ToArray();

        /// <summary>
        /// Everybody on the other side.
        /// </summary>
        public int[] OpponentIds => RoomState.GetPlayers(OpponentId);

        /// <summary>
        /// The users of <see cref="PlayerIds"/>.
        /// </summary>
        public APIUser[] PlayerUsers { get; private set; } = [];

        /// <summary>
        /// The users of <see cref="OpponentIds"/>.
        /// </summary>
        public APIUser[] OpponentUsers { get; private set; } = [];

        /// <summary>
        /// The other player on the local user's side, null in 1v1.
        /// </summary>
        public APIUser? Teammate => PlayerUsers.ElementAtOrDefault(1);

        /// <summary>
        /// Whether there is a teammate who has not dropped out or left.
        /// </summary>
        public bool IsTeammatePresent => Teammate != null && !RoomState.DisconnectedUsers.Contains(Teammate.Id);

        /// <summary>
        /// The players of the local user's side who want to forfeit.
        /// </summary>
        public int[] ForfeitVotes => RoomState.ForfeitVotes.Intersect(PlayerIds).ToArray();

        public RankedPlayUserInfo Player => RoomState.Users[PlayerId];

        public RankedPlayUserInfo Opponent => RoomState.Users[OpponentId];

        public bool IsOwnTurn => RoomState.ActiveUserId == PlayerId;

        public bool PlayerWon => RoomState.WinningUserId == PlayerId;

        public int CurrentRound => RoomState.CurrentRound;

        private readonly List<RankedPlayCardWithPlaylistItem> playerCards = new List<RankedPlayCardWithPlaylistItem>();
        private readonly List<RankedPlayCardWithPlaylistItem> opponentCards = new List<RankedPlayCardWithPlaylistItem>();
        private readonly Bindable<RankedPlayStage> stage = new Bindable<RankedPlayStage>();

        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private UserLookupCache users { get; set; } = null!;

        public RankedPlayMatchInfo(MultiplayerRoom room)
        {
            RoomState = (RankedPlayRoomState)room.MatchState!;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            client.MatchRoomStateChanged += onMatchRoomStateChanged;
            client.RankedPlayCardAdded += onCardAdded;
            client.RankedPlayCardRemoved += onCardRemoved;
            client.RankedPlayCardPlayed += onCardPlayed;

            syncHands();
            onMatchRoomStateChanged(client.Room?.MatchState ?? RoomState);
        }

        /// <summary>
        /// Sets the users of both sides from those found for <see cref="PlayerIds"/> and <see cref="OpponentIds"/>.
        /// </summary>
        public void SetUsers(APIUser?[] found)
        {
            PlayerUsers = PlayerIds.Select(getUser).ToArray();
            OpponentUsers = OpponentIds.Select(getUser).ToArray();

            APIUser getUser(int id) => found.FirstOrDefault(u => u?.Id == id) ?? APIUser.UnknownUser(id);
        }

        /// <summary>
        /// Looks up the users of <see cref="PlayerIds"/> and then <see cref="OpponentIds"/> with their current wins and losses, which the lookup cache doesn't have.
        /// </summary>
        public Task<APIUser[]> GetUsersWithRecords()
        {
            return Task.WhenAll(PlayerIds.Concat(OpponentIds).Select(getUser));

            async Task<APIUser> getUser(int id)
            {
                var request = new GetUserRequest(id);
                await api.PerformAsync(request).ConfigureAwait(false);
                return request.Response ?? await users.GetUserAsync(id).ConfigureAwait(false) ?? APIUser.UnknownUser(id);
            }
        }

        private void syncHands()
        {
            foreach (var card in playerCards.Where(c => RoomState.Users.GetValueOrDefault(PlayerId)?.Hand.Contains(c.Card) != true).ToArray())
                onCardRemoved(PlayerId, card);

            foreach (var card in opponentCards.Where(c => RoomState.Users.GetValueOrDefault(OpponentId)?.Hand.Contains(c.Card) != true).ToArray())
                onCardRemoved(OpponentId, card);

            foreach (var (userId, user) in RoomState.Users)
            {
                foreach (var card in user.Hand)
                    onCardAdded(userId, client.GetCardWithPlaylistItem(card));
            }
        }

        private void onMatchRoomStateChanged(MatchRoomState state)
        {
            if (state is not RankedPlayRoomState roomState)
                return;

            RoomState = roomState;

            // A rematch deals new hands in the same room.
            if (roomState.Stage == RankedPlayStage.RoundWarmup && roomState.CurrentRound == 1)
            {
                LastPlayedCard = null;
                syncHands();
            }

            stage.Value = roomState.Stage;

            foreach (var (userId, userInfo) in roomState.Users)
            {
                BindableInt health = userId == PlayerId ? PlayerHealth : OpponentHealth;

                health.MaxValue = 1_000_000 * roomState.GetPlayers(userId).Length;
                health.Value = userInfo.Life;
            }
        }

        private void onCardAdded(int userId, RankedPlayCardWithPlaylistItem item)
        {
            // The room state already holds cards whose events are still on their way.
            if (playerCards.Contains(item) || opponentCards.Contains(item))
                return;

            if (userId == PlayerId)
            {
                playerCards.Add(item);
                PlayerCardAdded?.Invoke(item);
            }
            else
            {
                opponentCards.Add(item);
                OpponentCardAdded?.Invoke(item);
            }
        }

        private void onCardRemoved(int userId, RankedPlayCardWithPlaylistItem item)
        {
            if (userId == PlayerId)
            {
                playerCards.Remove(item);
                PlayerCardRemoved?.Invoke(item);
            }
            else
            {
                opponentCards.Remove(item);
                OpponentCardRemoved?.Invoke(item);
            }
        }

        private void onCardPlayed(RankedPlayCardWithPlaylistItem item)
        {
            LastPlayedCard = item;
            CardPlayed?.Invoke(item);
        }

        protected override void Dispose(bool isDisposing)
        {
            if (client.IsNotNull())
            {
                client.MatchRoomStateChanged -= onMatchRoomStateChanged;
                client.RankedPlayCardAdded -= onCardAdded;
                client.RankedPlayCardRemoved -= onCardRemoved;
                client.RankedPlayCardPlayed -= onCardPlayed;
            }

            base.Dispose(isDisposing);
        }
    }
}
