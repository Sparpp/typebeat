// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Picks the beatdrop map's words the intro shows in place of its resting keyboard. Words go by when they start: each one shows
    /// from its start until the next one starts, so a word stays up through a pause until the next replaces it.
    /// </summary>
    public static class IntroLyrics
    {
        /// <summary>
        /// How much of the stretch a word has to be showing for the words to show at all.
        /// </summary>
        public const double MIN_SHOWN_SHARE = 0.5;

        /// <summary>
        /// The words to show between <paramref name="from"/> and <paramref name="to"/>, in order, each timed from its start
        /// to the next one's start (the last to <paramref name="to"/>), or null when a word would show for less than
        /// <see cref="MIN_SHOWN_SHARE"/> of the stretch, which is when the first word starts too late into it. A word still
        /// being sung as the stretch begins shows from its beginning; words sung before that are left out.
        /// </summary>
        public static IReadOnlyList<SungWord>? Between(IEnumerable<SungWord> words, double from, double to)
        {
            var starts = words.Where(w => w.StartTime < to && (w.StartTime >= from || w.EndTime > from))
                              .Select(w => w with { StartTime = Math.Max(w.StartTime, from) })
                              .OrderBy(w => w.StartTime)
                              .ToList();

            var shown = new List<SungWord>();

            for (int i = 0; i < starts.Count; i++)
            {
                double until = i + 1 < starts.Count ? starts[i + 1].StartTime : to;

                // A word replaced the moment it starts (two starting together) never shows.
                if (until > starts[i].StartTime)
                    shown.Add(starts[i] with { EndTime = until });
            }

            if (shown.Count == 0 || to - shown[0].StartTime < MIN_SHOWN_SHARE * (to - from))
                return null;

            return shown;
        }

        /// <summary>
        /// The word showing at <paramref name="time"/>, or null before the first.
        /// </summary>
        /// <param name="words">The words as <see cref="Between"/> gives them.</param>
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
