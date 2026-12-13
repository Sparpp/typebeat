// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// What a review flag says is wrong. <see cref="Unknown"/> stands for any wire value this build does not know.
    /// </summary>
    public enum ReviewFlagKind
    {
        Unknown,

        /// <summary>The flagged thing comes too early.</summary>
        Early,

        /// <summary>The flagged thing comes too late.</summary>
        Late,

        /// <summary>The word is cut into the wrong pieces: too many or too few, or cut at the wrong letters or time.</summary>
        Subdivisions,

        /// <summary>Anything else, written out, the lyric text included.</summary>
        Other,
    }
}
