// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Counts for one review, as a tray row shows them.
    /// </summary>
    /// <param name="Flags">Every flag in the review.</param>
    /// <param name="OnThisDifficulty">The flags on the difficulty open in the editor, set-wide ones included.</param>
    /// <param name="Resolved">The flags the owner has marked fixed or won't fix.</param>
    /// <param name="AddedLater">The flags added after the review was first submitted.</param>
    public readonly record struct ReviewSummary(int Flags, int OnThisDifficulty, int Resolved, int AddedLater);
}
