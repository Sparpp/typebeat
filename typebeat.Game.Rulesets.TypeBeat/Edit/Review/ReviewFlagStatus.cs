// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// How the map owner answered a flag. <see cref="Unknown"/> stands for any wire value this build does not know.
    /// </summary>
    public enum ReviewFlagStatus
    {
        Unknown,
        Open,
        Fixed,
        WontFix,
    }
}
