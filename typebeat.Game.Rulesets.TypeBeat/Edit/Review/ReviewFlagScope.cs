// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// What a review flag is attached to. <see cref="Unknown"/> stands for any wire value this build does not know.
    /// </summary>
    public enum ReviewFlagScope
    {
        Unknown,

        /// <summary>One word, or one edge or subdivision boundary of it.</summary>
        Word,

        /// <summary>A line, or a contiguous run of lines.</summary>
        Lines,

        /// <summary>The whole difficulty.</summary>
        Difficulty,

        /// <summary>The whole set, every difficulty of it.</summary>
        Set,

        /// <summary>One field on the editor's setup or timing screen. Like <see cref="Set"/>, it names no difficulty.</summary>
        Setting,
    }
}
