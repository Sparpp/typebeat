// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Dialog;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Asks before a reviewer's saved changes are thrown away by replacing their copy with the uploaded map.
    /// </summary>
    public partial class DiscardLocalChangesDialog : DangerousActionDialog
    {
        public DiscardLocalChangesDialog(Action discard)
        {
            BodyText = EditorReviewStrings.DiscardSavedChangesConfirm;
            DangerousAction = discard;
        }
    }
}
