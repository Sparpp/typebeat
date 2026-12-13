// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Which part of a word a word-scope flag points at. <see cref="Unknown"/> stands for an absent part or any
    /// wire value this build does not know.
    /// </summary>
    public enum ReviewFlagPart
    {
        Unknown,
        Whole,
        Start,
        End,

        /// <summary>One of the subdivision boundaries inside the word.</summary>
        Boundary,
    }
}
