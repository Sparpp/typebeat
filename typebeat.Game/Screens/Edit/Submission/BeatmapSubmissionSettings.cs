// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Bindables;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Submission
{
    public class BeatmapSubmissionSettings
    {
        public GetBeatmapSetRequest? LatestOnlineStateRequest { get; set; }

        /// <summary>
        /// The map's owner as the editor knows them, for as long as <see cref="LatestOnlineStateRequest"/> does not tell. 0 if it does not either.
        /// </summary>
        public int OwnerId { get; init; }

        public Bindable<BeatmapSubmissionTarget> Target { get; } = new Bindable<BeatmapSubmissionTarget>();

        /// <summary>
        /// Whether the mapset is flagged as containing explicit content (adult language, themes, ...).
        /// </summary>
        /// <remarks>
        /// This is a property of the mapset, not a user preference, so it is never persisted to local
        /// config; it defaults to unchecked and is prefilled from the set's online state when one exists.
        /// </remarks>
        public Bindable<bool> ExplicitContent { get; } = new Bindable<bool>();

        /// <summary>
        /// The song the map is of. Null while the mapper still has to choose one, and whenever there is nothing to choose
        /// from (<see cref="SongOffer"/>). Disabled when it is not the mapper's to change.
        /// </summary>
        public Bindable<APISong?> Song { get; } = new Bindable<APISong?>();

        /// <summary>
        /// Whether there are songs to choose from. Submitting needs a <see cref="Song"/> only while there are.
        /// </summary>
        public IBindable<SongOfferState> SongOffer => songOffer;

        private readonly Bindable<SongOfferState> songOffer = new Bindable<SongOfferState>();

        /// <summary>
        /// The songs the server offers for the map, the likeliest first, with the entry for a new song at the end.
        /// </summary>
        public IReadOnlyList<APISong> OfferedSongs { get; private set; } = Array.Empty<APISong>();

        /// <summary>
        /// The request <see cref="RequestSongOffer"/> last sent.
        /// </summary>
        public FindSongsRequest? SongOfferRequest { get; private set; }

        /// <summary>
        /// Asks the server which songs the map may be of.
        /// </summary>
        public void RequestSongOffer(IAPIProvider api, FindSongsRequest request)
        {
            SongOfferRequest = request;
            setSongOffer(SongOfferState.Waiting, Array.Empty<APISong>(), null);

            request.Success += response =>
            {
                if (SongOfferRequest == request && songOffer.Value == SongOfferState.Waiting)
                    applySongOffer(response);
            };
            request.Failure += _ =>
            {
                if (SongOfferRequest == request)
                    AbandonSongOffer();
            };

            api.Queue(request);
        }

        /// <summary>
        /// Stops waiting for the songs, so that the map is submitted without one. Does nothing once they are there.
        /// </summary>
        public void AbandonSongOffer()
        {
            if (songOffer.Value != SongOfferState.Waiting)
                return;

            setSongOffer(SongOfferState.None, Array.Empty<APISong>(), null);
            SongOfferRequest?.Cancel();
        }

        /// <summary>
        /// Takes the choice of a song away, also one already offered: it turned out to be the owner's to make (<see cref="IsOfAnother"/>).
        /// </summary>
        public void WithdrawSongOffer()
        {
            if (songOffer.Value == SongOfferState.None)
                return;

            setSongOffer(SongOfferState.None, Array.Empty<APISong>(), null);
            SongOfferRequest?.Cancel();
        }

        private void applySongOffer(FindSongsResponse response)
        {
            var songs = InOrder(response.Songs);
            var selected = songs.FirstOrDefault(s => s.Key == response.Selected);

            setSongOffer(songs.Count > 0 ? SongOfferState.Available : SongOfferState.None, songs, selected);

            // Without the entry for a new song there is nothing to change to: the song of a ranked map stays as it is.
            if (songs.Count == 1 && selected?.IsNew == false)
                Song.Disabled = true;
        }

        private void setSongOffer(SongOfferState state, IReadOnlyList<APISong> songs, APISong? selected)
        {
            OfferedSongs = songs;

            Song.Disabled = false;
            Song.Value = selected;
            Song.Disabled = state == SongOfferState.Waiting;

            songOffer.Value = state;
        }

        /// <summary>
        /// The songs of an answer as they are listed: each once, and the entry for a new song last.
        /// </summary>
        internal static IReadOnlyList<APISong> InOrder(IEnumerable<APISong>? songs)
            => (songs ?? Array.Empty<APISong>()).Where(s => !string.IsNullOrEmpty(s.Key)).Distinct().OrderBy(s => s.IsNew).ToList();

        /// <summary>
        /// Whether the map is known to be somebody else's than <paramref name="userId"/>'s, so that its status and flag are not theirs to set.
        /// </summary>
        public bool IsOfAnother(int userId)
        {
            // an author that was not sent has an ID too.
            int owner = LatestOnlineStateRequest?.Response?.Author is { Username.Length: > 0 } author ? author.Id : OwnerId;

            return owner > 0 && owner != userId;
        }
    }

    public enum SongOfferState
    {
        /// <summary>There are none, for example because the server knows no songs or did not answer.</summary>
        None,

        /// <summary>The server has not answered yet.</summary>
        Waiting,

        /// <summary>There are songs to choose from.</summary>
        Available,
    }
}
