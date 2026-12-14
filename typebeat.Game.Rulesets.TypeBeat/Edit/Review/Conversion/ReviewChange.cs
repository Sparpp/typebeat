// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// One flag a conversion writes, with what <see cref="ReviewChangeBudget"/> needs to fold it into a coarser note.
    /// </summary>
    public sealed class ReviewChange
    {
        /// <summary>The flag: kind, severity, anchor and detail, passing <see cref="ReviewFlagDetail.Refusal"/>. No difficulty stamp.</summary>
        public required APIMapReviewFlag Flag { get; init; }

        public required ReviewChangeLevel Level { get; init; }

        /// <summary>The index of the difficulty it is on, in the conversion's input; -1 for a note on the whole set.</summary>
        public int Difficulty { get; set; }

        /// <summary>The first uploaded line it covers, or -1 for a note on no line.</summary>
        public int FirstLine { get; init; } = -1;

        /// <summary>The last uploaded line it covers (inclusive), or -1 for a note on no line.</summary>
        public int LastLine { get; init; } = -1;

        /// <summary>The time it is about, for ordering.</summary>
        public double Time { get; init; }

        /// <summary>How many changes it tells of: 1 for a plain flag, the number of items for a note, the sum of the parts for a coarsened note.</summary>
        public int Changes { get; init; } = 1;

        /// <summary>How many line and word changes were folded into it to fit the room; 0 for a flag that was not coarsened.</summary>
        public int Absorbed { get; init; }

        /// <summary>
        /// For a note, what it lists, one item each, so a coarser note can list them again: a difficulty or set note's
        /// sentences, or a coarser note's changes, each after the word or line it is on. Null for a plain flag.
        /// </summary>
        internal IReadOnlyList<string>? Items { get; init; }

        /// <summary>
        /// For a coarser note shortened to one flag (most of its changes listed, the rest counted), its changes listed in
        /// full, one flag per text, for when the room allows them all.
        /// </summary>
        internal IReadOnlyList<string>? InFull { get; init; }
    }

    /// <summary>What a converted flag is on, in the order <see cref="ReviewChangeBudget"/> keeps them.</summary>
    public enum ReviewChangeLevel
    {
        /// <summary>A note on the whole difficulty or set.</summary>
        Note,

        /// <summary>A flag on a line or a run of lines.</summary>
        Line,

        /// <summary>A flag on one word.</summary>
        Word,
    }
}
