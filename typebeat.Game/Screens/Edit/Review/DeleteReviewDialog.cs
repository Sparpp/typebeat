// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Localisation;
using typebeat.Game.Overlays.Dialog;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Asks before a review is deleted, by its author or by a moderator.
    /// </summary>
    public partial class DeleteReviewDialog : DangerousActionDialog
    {
        public DeleteReviewDialog(LocalisableString question, Action delete)
        {
            BodyText = question;
            DangerousAction = delete;
        }
    }
}
