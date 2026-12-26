// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Beatmaps.Drawables.Cards.Buttons;
using typebeat.Game.Beatmaps.Drawables.Cards.Statistics;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.API;

namespace typebeat.Game.Beatmaps.Drawables.Cards
{
    /// <summary>
    /// Stores the current favourite state of a beatmap set.
    /// Used to coordinate between <see cref="FavouriteButton"/> and <see cref="FavouritesStatistic"/>.
    /// </summary>
    public readonly struct BeatmapSetFavouriteState
    {
        /// <summary>
        /// Whether the currently logged-in user has favourited this beatmap.
        /// </summary>
        public bool Favourited { get; }

        /// <summary>
        /// The number of favourites that the beatmap set has received, including the currently logged-in user.
        /// </summary>
        public int FavouriteCount { get; }

        public BeatmapSetFavouriteState(bool favourited, int favouriteCount)
        {
            Favourited = favourited;
            FavouriteCount = favouriteCount;
        }

        /// <summary>
        /// The state of a set as the server described it, with what the player did since.
        /// </summary>
        public static BeatmapSetFavouriteState Of(APIBeatmapSet beatmapSet, ILocalUserState localUserState)
        {
            if (!localUserState.FavouriteChanges.TryGetValue(beatmapSet.OnlineID, out bool favourited) || favourited == beatmapSet.HasFavourited)
                return new BeatmapSetFavouriteState(beatmapSet.HasFavourited, beatmapSet.FavouriteCount);

            return new BeatmapSetFavouriteState(favourited, Math.Max(0, beatmapSet.FavouriteCount + (favourited ? 1 : -1)));
        }
    }
}
