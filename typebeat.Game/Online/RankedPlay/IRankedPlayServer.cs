// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Threading.Tasks;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;

namespace typebeat.Game.Online.RankedPlay
{
    public interface IRankedPlayServer
    {
        /// <summary>
        /// Whether the local user can play Versus, and with which song languages. The server refuses Versus rooms to a connection which never called this.
        /// </summary>
        /// <param name="languages">The song languages the user will type, as <see cref="Beatmaps.BeatmapLanguage"/>'s canonical names.</param>
        Task<VersusStatus> GetVersusStatus(string[] languages);

        /// <summary>
        /// Invites a user to the 2v2 room the local user is in, before its match, as <see cref="Multiplayer.IMultiplayerRoomServer.InvitePlayer"/> does.
        /// </summary>
        /// <param name="userId">The user to invite.</param>
        /// <param name="teammate">Whether they will join the local user's team, or the other one.</param>
        Task InviteToTeam(int userId, bool teammate);

        /// <summary>
        /// Sets <see cref="RankedPlayRoomState.OwnMaps"/>. Only for the host of a 1v1 room, before its match.
        /// </summary>
        Task SetOwnMaps(bool ownMaps);

        /// <summary>
        /// Picks a song with <see cref="RankedPlayRoomState.OwnMaps"/>, during the local user's <see cref="RankedPlayStage.CardPlay"/> stage.
        /// </summary>
        /// <param name="beatmapId">The online ID of the beatmap.</param>
        /// <param name="checksum">The hash of the local user's copy, which has to be the online version.</param>
        /// <param name="play">Whether to play it now, rather than only once the time is up.</param>
        Task PickSong(int beatmapId, string checksum, bool play);

        /// <summary>
        /// Discards cards from the local user's hand during the <see cref="RankedPlayStage.CardDiscard"/> stage.
        /// Teammates share a hand: it loses the cards either of them chose, once both have called this or the time is up.
        /// </summary>
        Task DiscardCards(RankedPlayCardItem[] cards);

        /// <summary>
        /// Plays a card from the local user's hand during the <see cref="RankedPlayStage.CardPlay"/> stage.
        /// Only usable while the local user's side is the <see cref="RankedPlayRoomState.ActiveUserId">active one</see>.
        /// With a teammate in the match this is a vote, which can be changed until the teammate votes too.
        /// </summary>
        Task PlayCard(RankedPlayCardItem card);

        /// <summary>
        /// Gives the match up. With a teammate still in the match, both have to call this.
        /// </summary>
        Task Forfeit();
    }
}
