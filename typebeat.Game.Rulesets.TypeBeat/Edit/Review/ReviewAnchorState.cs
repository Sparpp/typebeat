// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// How a flag's snapshot was found again in the lines as they are now.
    /// </summary>
    public enum ReviewAnchorState
    {
        /// <summary>The flagged thing is where it was, with the same text.</summary>
        Exact,

        /// <summary>The same text was found somewhere else (lines moved, or the timing shifted).</summary>
        Moved,

        /// <summary>Something different now stands where the flagged thing was (it was retyped or split in place).</summary>
        Changed,

        /// <summary>Nothing matching was found.</summary>
        Detached,

        /// <summary>The flag covers the whole difficulty or set, or one setting, so it has no place in the lines.</summary>
        Unanchored,
    }
}
