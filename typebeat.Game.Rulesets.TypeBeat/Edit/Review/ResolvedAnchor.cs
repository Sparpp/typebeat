// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Where a flag points in the lines as they are now. Indexes are into the ordered lines the resolver was given;
    /// the times are read from those lines, never cached.
    /// </summary>
    /// <param name="State">How the snapshot was found.</param>
    /// <param name="LineIndex">The (first) line, or -1 when detached or unanchored.</param>
    /// <param name="LineCount">How many lines from <paramref name="LineIndex"/> the flag covers: 1 for a word, the run
    /// clamped to the lines that exist for a lines flag, 0 when detached or unanchored.</param>
    /// <param name="UnitIndex">Word scope: the index into the line's units, else -1.</param>
    /// <param name="BoundaryIndex">Part boundary: the index into the word's subdivision boundaries, or -1 when the
    /// word has none left (the flag then points at the whole word) and for every other part.</param>
    public readonly record struct ResolvedAnchor(ReviewAnchorState State, int LineIndex, int LineCount, int UnitIndex, int BoundaryIndex)
    {
        public static ResolvedAnchor Detached => new ResolvedAnchor(ReviewAnchorState.Detached, -1, 0, -1, -1);

        public static ResolvedAnchor Unanchored => new ResolvedAnchor(ReviewAnchorState.Unanchored, -1, 0, -1, -1);

        /// <summary>Whether the flag has a place in the lines (it is neither detached nor unanchored).</summary>
        public bool IsPlaced => LineIndex >= 0;
    }
}
