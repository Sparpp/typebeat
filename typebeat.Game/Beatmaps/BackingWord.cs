// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// One word sung in the background of a line of a map's lyrics (see <see cref="Rulesets.Ruleset.GetBackingWords"/>), or one piece of
    /// a word the mapper split.
    /// </summary>
    /// <param name="Text">The word, or the piece, as it is shown.</param>
    /// <param name="StartTime">When it starts being sung (ms).</param>
    /// <param name="EndTime">When it stops being sung (ms).</param>
    /// <param name="Anchor">Where the mapper placed it, from 0 at the left edge to 1 at the right edge, or null for its place over the line.</param>
    /// <param name="Tilt">How far it leans, in degrees.</param>
    /// <param name="Line">Which line of the lyrics it is in.</param>
    public readonly record struct BackingWord(string Text, double StartTime, double EndTime, double? Anchor = null, float Tilt = 0, int Line = 0);
}
