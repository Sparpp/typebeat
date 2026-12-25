// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// One lyric line of a version of a chart, as far as a before and after preview shows it. Its backing vocals come after the
    /// words that are typed. It is sung until <paramref name="SungEndTime"/>, and up until <paramref name="EndTime"/>.
    /// </summary>
    public sealed record VersionPreviewLine(double StartTime, double SungEndTime, double EndTime, IReadOnlyList<VersionPreviewWord> Words);

    /// <summary>
    /// A word, with the times inside it that the editor ticks at more quietly (<paramref name="Marks"/>), such as its syllables.
    /// Its holds and pauses are the <paramref name="Spans"/>. A <paramref name="Backing"/> vocal neither ticks nor is typed.
    /// </summary>
    public sealed record VersionPreviewWord(string Text, double StartTime, double EndTime, IReadOnlyList<double> Marks, IReadOnlyList<VersionPreviewSpan> Spans, bool Backing);

    /// <summary>
    /// A part of a word where the letter at <paramref name="Char"/> is held, or, when <paramref name="Hold"/> is false, where the word
    /// pauses before that letter.
    /// </summary>
    public readonly record struct VersionPreviewSpan(double StartTime, double EndTime, int Char, bool Hold);
}
