// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Dialog;

namespace typebeat.Game.Online
{
    public partial class CollaboratorInviteDialog : PopupDialog
    {
        public CollaboratorInviteDialog(string owner, string difficulty, string map, Action accept, Action decline)
        {
            HeaderText = CollaboratorStrings.InviteTitle;
            BodyText = CollaboratorStrings.InviteBody(owner, difficulty, map);
            Icon = FontAwesome.Solid.UserPlus;

            Buttons = new PopupDialogButton[]
            {
                new PopupDialogOkButton { Text = CollaboratorStrings.Accept, Action = accept },
                new PopupDialogOkButton { Text = CollaboratorStrings.Decline, Action = decline },
                new PopupDialogCancelButton { Text = CollaboratorStrings.AnswerLater },
            };
        }
    }
}
