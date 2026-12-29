// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Dialog;

namespace typebeat.Game.Users
{
    /// <summary>
    /// Asks before a player is blocked. Unblocking acts at once and has no dialog.
    /// </summary>
    public partial class ConfirmBlockActionDialog : DangerousActionDialog
    {
        /// <param name="user">The player to block.</param>
        /// <param name="block">Sends the block.</param>
        public ConfirmBlockActionDialog(APIUser user, Action block)
        {
            BodyText = ContextMenuStrings.ConfirmBlockPlayer(user.Username);
            DangerousAction = block;

            Buttons.OfType<PopupDialogDangerousButton>().Single().Text = ContextMenuStrings.BlockPlayer;
        }
    }
}
