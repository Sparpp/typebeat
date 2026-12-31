// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Something done to many lines of a map at once. <see cref="ReviewEditLog"/> keeps these with a reviewer's copy of
    /// someone else's map, so converting its changes to flags asks for each in one flag.
    /// </summary>
    public abstract record ReviewEdit;

    /// <summary>The whole map moved by <paramref name="Ms"/>.</summary>
    public sealed record ReviewOffset(double Ms) : ReviewEdit;

    /// <summary>Lines snapped to the grid.</summary>
    /// <param name="Grid">The grid (see <see cref="EditorTimingSettings.GridOption"/>).</param>
    /// <param name="Sheet">Which lines, or null for the whole map.</param>
    /// <param name="LineStarts">Whether the line starts were snapped too, not only the words.</param>
    public sealed record ReviewQuantize(int Grid, ReviewSheet? Sheet, bool LineStarts = false) : ReviewEdit;

    /// <summary>Lines given new timing by the aligner, by tapping along, or by a timed lyrics file.</summary>
    public sealed record ReviewRetime(ReviewSheet Sheet) : ReviewEdit;

    /// <summary>Every match in the map replaced, in the text the line list shows (its original script with <paramref name="Original"/>).</summary>
    public sealed record ReviewReplace(string Find, string Replacement, bool MatchCase, bool WholeWord, bool PreserveCase, bool Original) : ReviewEdit;

    /// <summary>The map right after an edit, for finding its lines again in the uploaded map.</summary>
    /// <param name="Lines">Every line in order. The words of a line the edit was not on are not kept, so their times mean nothing.</param>
    /// <param name="Granularity">How the map was timed.</param>
    /// <param name="On">The indexes of the lines the edit was on, ascending, or null for the whole map.</param>
    public sealed record ReviewSheet(IReadOnlyList<LyricLine> Lines, TimingGranularity Granularity, IReadOnlyList<int>? On = null);
}
