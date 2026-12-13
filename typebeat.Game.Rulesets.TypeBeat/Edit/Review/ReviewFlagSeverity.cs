// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// How strongly a review flag asks for a change. <see cref="Unknown"/> stands for any wire value this build does not know.
    /// </summary>
    public enum ReviewFlagSeverity
    {
        Unknown,
        MustFix,
        Suggestion,
    }
}
