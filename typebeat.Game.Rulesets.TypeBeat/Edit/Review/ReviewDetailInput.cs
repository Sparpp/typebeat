// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The one optional "what it should be" detail a flag can carry, as the input the placing UI offers for it.
    /// </summary>
    public enum ReviewDetailInput
    {
        /// <summary>The flag can carry no detail.</summary>
        None,

        /// <summary>A time the flagged thing should be at.</summary>
        Time,

        /// <summary>The word with a cut mark at each split, or how many pieces it should have.</summary>
        Split,

        /// <summary>Free text: a written-out note.</summary>
        Text,
    }
}
