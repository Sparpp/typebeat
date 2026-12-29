// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;

namespace typebeat.Game.Users
{
    /// <summary>
    /// Blocking and unblocking a player, as the chat username menu and the player panel menu offer it. A blocked player's
    /// chat messages are hidden (<see cref="Online.Chat.ChannelManager"/>), and the server refuses direct messages either way.
    /// </summary>
    /// <remarks>
    /// Block asks first (<see cref="ConfirmBlockActionDialog"/>); Unblock acts at once.
    /// </remarks>
    public static class UserBlocks
    {
        /// <summary>
        /// Whether the local player has blocked <paramref name="user"/>.
        /// </summary>
        public static bool IsBlocked(IAPIProvider api, APIUser user) => api.LocalUserState.Blocks.Any(b => b.TargetID == user.OnlineID);

        /// <summary>
        /// Asks whether to block <paramref name="user"/>, and blocks them on confirmation.
        /// </summary>
        public static void ConfirmBlock(IDialogOverlay? dialogs, IAPIProvider api, INotificationOverlay? notifications, APIUser user)
            => dialogs?.Push(new ConfirmBlockActionDialog(user, () => SetBlocked(api, notifications, user, true)));

        /// <summary>
        /// Blocks or unblocks <paramref name="user"/>, then asks the server for the block list again. A refusal is shown with the
        /// server's own words.
        /// </summary>
        public static void SetBlocked(IAPIProvider api, INotificationOverlay? notifications, APIUser user, bool block)
        {
            APIRequest request = block ? new BlockUserRequest(user.OnlineID) : new UnblockUserRequest(user.OnlineID);

            request.Success += () => api.LocalUserState.UpdateBlocks();
            request.Failure += e => notifications?.Post(new SimpleNotification
            {
                Text = e.Message,
                Icon = FontAwesome.Solid.Times,
            });

            api.Queue(request);
        }
    }
}
