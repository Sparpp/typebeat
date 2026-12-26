// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Dialog;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Asks before "Update my copy" replaces a reviewer's copy that has unsaved edits, or edits held for it while they reviewed,
    /// which the update would lose: its difficulties get new ids, and held edits could never come back on them.
    /// </summary>
    public partial class UpdateMyCopyDialog : DangerousActionDialog
    {
        /// <param name="difficulties">The names of the difficulties with unsaved or held edits.</param>
        /// <param name="update">Updates the copy.</param>
        public UpdateMyCopyDialog(IReadOnlyList<string> difficulties, Action update)
        {
            BodyText = EditorReviewStrings.UpdateLosesHeldEdits(Names(difficulties));
            DangerousAction = update;
        }

        /// <summary>
        /// The names as a sentence reads them: "Normal", "Normal and Hard", "Easy, Normal and Hard".
        /// </summary>
        public static string Names(IReadOnlyList<string> difficulties)
        {
            var named = difficulties.Select(d => string.IsNullOrWhiteSpace(d) ? @"(unnamed)" : d).ToList();

            if (named.Count <= 1)
                return named.SingleOrDefault() ?? string.Empty;

            return $@"{string.Join(@", ", named.Take(named.Count - 1))} and {named[^1]}";
        }
    }
}
