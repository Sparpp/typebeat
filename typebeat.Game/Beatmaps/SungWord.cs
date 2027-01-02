// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// One word of a map's lyrics and when it is sung, as the mapper timed it (see <see cref="Rulesets.Ruleset.GetSungWords"/>),
    /// or one part of it: a syllable of a word the mapper split into syllables, a held letter, or what is before or after one or a pause.
    /// </summary>
    /// <param name="Text">The word, or the part, as the lyrics write it, with <see cref="FREESTYLE"/> for each freestyle character.</param>
    /// <param name="StartTime">When it starts being sung (ms).</param>
    /// <param name="EndTime">When it stops being sung (ms).</param>
    /// <param name="ContinuesWord">Whether there is no space before it, as it is a later part of its word or in a script without spaces.</param>
    /// <param name="Line">Which line of the lyrics it is in.</param>
    /// <param name="Held">Whether it is a letter that is held for as long as it is sung.</param>
    public readonly record struct SungWord(string Text, double StartTime, double EndTime, bool ContinuesWord = false, int Line = 0, bool Held = false)
    {
        /// <summary>
        /// Stands for a freestyle character, for which a play takes any key.
        /// </summary>
        public const char FREESTYLE = '\uFFFC';
    }
}
