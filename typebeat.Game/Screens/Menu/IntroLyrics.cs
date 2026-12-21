// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Picks the beatdrop map's words the intro shows in place of its flashes: the words sung in that stretch of the intro,
    /// when there is enough singing in it.
    /// </summary>
    public static class IntroLyrics
    {
        /// <summary>
        /// How much of the stretch has to be sung for its words to show.
        /// </summary>
        public const double MIN_SUNG_SHARE = 0.5;

        /// <summary>
        /// The words sung between <paramref name="from"/> and <paramref name="to"/>, each cut to that stretch and in the
        /// order they start, or null when singing fills less than <see cref="MIN_SUNG_SHARE"/> of it. Only singing inside
        /// the stretch counts, so a word that starts just as the stretch ends adds next to nothing, and words sung over each
        /// other count once.
        /// </summary>
        public static IReadOnlyList<SungWord>? Between(IEnumerable<SungWord> words, double from, double to)
        {
            var inside = words.Where(w => w.StartTime < to && w.EndTime > from)
                              .Select(w => w with { StartTime = Math.Max(w.StartTime, from), EndTime = Math.Min(w.EndTime, to) })
                              .OrderBy(w => w.StartTime)
                              .ToList();

            double sung = 0;
            double sungUntil = from;

            foreach (var word in inside)
            {
                sung += Math.Max(0, word.EndTime - Math.Max(word.StartTime, sungUntil));
                sungUntil = Math.Max(sungUntil, word.EndTime);
            }

            return sung >= MIN_SUNG_SHARE * (to - from) ? inside : null;
        }

        /// <summary>
        /// The word being sung at <paramref name="time"/>, or null between words. When two words are sung at once, the one
        /// that started later.
        /// </summary>
        /// <param name="words">The words, in the order they start (as <see cref="Between"/> gives them).</param>
        /// <param name="time">The moment, on the same clock as the words.</param>
        public static string? SungAt(IReadOnlyList<SungWord> words, double time)
        {
            string? sung = null;

            foreach (var word in words)
            {
                if (word.StartTime > time)
                    break;

                if (time < word.EndTime)
                    sung = word.Text;
            }

            return sung;
        }
    }
}
