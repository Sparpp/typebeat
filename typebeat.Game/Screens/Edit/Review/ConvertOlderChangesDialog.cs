// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Dialog;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Asks before a reviewer's changes made on an older version of the map are converted into flags: comparing them with the
    /// latest upload also flags, the other way round, whatever the mapper has changed since.
    /// </summary>
    public partial class ConvertOlderChangesDialog : DangerousActionDialog
    {
        public ConvertOlderChangesDialog(Action convert)
        {
            BodyText = EditorReviewStrings.ConvertOlderChangesConfirm;
            DangerousAction = convert;
        }
    }
}
