// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// One word of a map's lyrics and when it is sung, as the mapper timed it (see <see cref="Rulesets.Ruleset.GetSungWords"/>).
    /// </summary>
    /// <param name="Text">The word as the lyrics write it.</param>
    /// <param name="StartTime">When the word starts being sung (ms).</param>
    /// <param name="EndTime">When it stops being sung (ms).</param>
    public readonly record struct SungWord(string Text, double StartTime, double EndTime);
}
