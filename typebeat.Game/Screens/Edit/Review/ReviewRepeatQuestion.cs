// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// The question whether to flag a mistake in the other places a mapset has it too. The player answers it, and goes through
    /// its places, in the <see cref="EditorReviewSession"/> that asks it.
    /// </summary>
    public sealed class ReviewRepeatQuestion
    {
        /// <summary>The unsent flag the places were found from, as it was then.</summary>
        public APIMapReviewFlag Source { get; }

        /// <summary><see cref="ReviewRepeats.Mistake"/>.</summary>
        public string Mistake { get; }

        /// <summary>The places, in the order they are gone through.</summary>
        public IReadOnlyList<ReviewRepeatPlace> Places => places;

        /// <summary>The place last gone to or clicked, or null before the first.</summary>
        public ReviewRepeatPlace? Current => index < 0 ? null : places[index];

        /// <summary>Which place that is, counted from 1; 0 before the first.</summary>
        public int Position => index + 1;

        /// <summary>How many places are not left out.</summary>
        public int KeptCount => places.Count(p => !p.LeftOut);

        private readonly List<ReviewRepeatPlace> places;
        private int index = -1;

        internal ReviewRepeatQuestion(APIMapReviewFlag source, ReviewRepeats found)
        {
            Source = source;
            Mistake = found.Mistake;
            places = found.Flags.Select(f => new ReviewRepeatPlace(f)).ToList();
        }

        internal void GoTo(ReviewRepeatPlace place) => index = places.IndexOf(place);

        /// <summary>Takes out the places <paramref name="dropped"/> picks. The one before a current place that goes is current then.</summary>
        /// <returns>Whether there were any.</returns>
        internal bool Drop(Func<ReviewRepeatPlace, bool> dropped)
        {
            int before = places.Count;

            for (int i = places.Count - 1; i >= 0; i--)
            {
                if (!dropped(places[i]))
                    continue;

                places.RemoveAt(i);

                if (i <= index)
                    index--;
            }

            return places.Count < before;
        }
    }

    /// <summary>One of the places of a <see cref="ReviewRepeatQuestion"/>.</summary>
    public sealed class ReviewRepeatPlace(APIMapReviewFlag flag)
    {
        /// <summary>The flag it would get.</summary>
        public APIMapReviewFlag Flag { get; } = flag;

        /// <summary>Whether the player does not want it flagged.</summary>
        public bool LeftOut { get; internal set; }
    }
}
