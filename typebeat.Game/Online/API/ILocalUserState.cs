// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Bindables;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API
{
    public interface ILocalUserState
    {
        IBindable<APIUser> User { get; }

        /// <summary>
        /// The address of the player's picture. <see cref="User"/> stays the same player when it changes, so nothing hears of it there.
        /// </summary>
        IBindable<string?> AvatarUrl { get; }

        IBindableList<APIRelation> Friends { get; }
        IBindableList<APIRelation> Blocks { get; }
        IBindableList<int> FavouriteBeatmapSets { get; }

        /// <summary>
        /// The sets the player favourited (true) or stopped favouriting since signing in, here or on the website. A set the server
        /// described before that says otherwise, see <see cref="BeatmapSetFavouriteState.Of"/>.
        /// </summary>
        IBindableDictionary<int, bool> FavouriteChanges { get; }

        void UpdateFriends();
        void UpdateBlocks();
        void UpdateFavouriteBeatmapSets();

        /// <summary>
        /// To be called when the server has taken a favourite, or taken one back.
        /// </summary>
        void SetFavourite(int beatmapSetId, bool favourited);
    }
}
