// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// Vietnamese on the plain keyboard, with the keys of Telex and VNI together. The marks of a letter may be typed at any time
    /// between the letter and the end of its syllable.
    /// </summary>
    internal sealed class VietnameseKeyMethod : PolyglotKeyMethod
    {
        public override PolyglotKeyPlan PlanFor(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive) => new Plan(line, words, caseSensitive);

        private sealed class Plan : PolyglotKeyPlan
        {
            /// <summary>The syllable each cell belongs to, null for a cell with no marks to come.</summary>
            private readonly VietnameseSyllable?[] syllables;

            public Plan(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive)
            {
                syllables = new VietnameseSyllable?[line.Cells.Count];

                foreach (var word in words)
                {
                    for (int start = word.StartCell; start < word.EndCellExclusive; start++)
                    {
                        int end = start;

                        while (end < word.EndCellExclusive && line.Cells[end] is { IsTypeable: true, IsFreestyle: false } cell && char.IsLetter(cell.Expected))
                            end++;

                        var syllable = new VietnameseSyllable(start, line.Cells.Skip(start).Take(end - start).Select(c => VietnameseLetter.Of(c.Expected)).ToArray(), caseSensitive);

                        for (int i = start; i < end && syllable.Letters.Skip(i - start).Any(l => l.Marks != VietnameseMarks.None); i++)
                            syllables[i] = syllable;

                        // The cell that ended it is no letter.
                        start = end;
                    }
                }
            }

            public override PolyglotKeyGroup? GroupAt(int cell) => syllables[cell] is { } syllable ? new VietnameseKeyGroup(syllable, cell) : null;
        }
    }

    /// <summary>A run of letters with nothing between them, from the cell <paramref name="Start"/>.</summary>
    internal sealed record VietnameseSyllable(int Start, VietnameseLetter[] Letters, bool CaseSensitive);
}
