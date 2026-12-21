// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Picks the beatdrop map's words the intro shows. Words go by when they start: each one shows from its start until the
    /// next one starts, so a word stays up through a pause until the next replaces it. A word split into syllables fills in
    /// one syllable at a time.
    /// </summary>
    public static class IntroLyrics
    {
        /// <summary>
        /// How much of the stretch a word has to be showing for <see cref="Between"/> to show the words at all.
        /// </summary>
        public const double MIN_SHOWN_SHARE = 0.5;

        /// <summary>
        /// The words (and syllables) to show between <paramref name="from"/> and <paramref name="to"/>, in order, each timed
        /// from its start to the next one's start (the last to <paramref name="to"/>). A word still being sung as the stretch
        /// begins shows from its beginning, with the syllables it has reached by then; words sung before that are left out.
        /// </summary>
        public static IReadOnlyList<SungWord> Shown(IEnumerable<SungWord> words, double from, double to)
        {
            // Each piece with the word it belongs to, so a word's syllables stand or fall together.
            var pieces = new List<(SungWord Piece, int Word)>();
            int word = -1;

            foreach (var piece in words)
            {
                if (!piece.ContinuesWord || word < 0)
                    word++;

                pieces.Add((piece, word));
            }

            var starts = new List<SungWord>();

            foreach (var group in pieces.GroupBy(p => p.Word))
            {
                var wordPieces = group.Select(p => p.Piece).Where(p => p.StartTime < to).ToList();

                if (wordPieces.Count == 0 || wordPieces.Max(p => p.EndTime) <= from)
                    continue;

                // What has been sung of the word by the time the stretch begins shows at once, as one piece.
                var begun = wordPieces.Where(p => p.StartTime <= from).ToList();
                if (begun.Count > 0)
                    starts.Add(new SungWord(string.Concat(begun.Select(p => p.Text)), from, from, begun[0].ContinuesWord));

                starts.AddRange(wordPieces.Where(p => p.StartTime > from));
            }

            starts = starts.OrderBy(p => p.StartTime).ToList();

            var shown = new List<SungWord>();

            for (int i = 0; i < starts.Count; i++)
            {
                double until = i + 1 < starts.Count ? starts[i + 1].StartTime : to;

                // A word replaced the moment it starts (two starting together) never shows.
                if (until > starts[i].StartTime)
                    shown.Add(starts[i] with { EndTime = until });
            }

            return shown;
        }

        /// <summary>
        /// <see cref="Shown"/>, or null when a word would show for less than <see cref="MIN_SHOWN_SHARE"/> of the stretch,
        /// which is when the first word starts too late into it.
        /// </summary>
        public static IReadOnlyList<SungWord>? Between(IEnumerable<SungWord> words, double from, double to)
        {
            var shown = Shown(words, from, to);

            if (shown.Count == 0 || to - shown[0].StartTime < MIN_SHOWN_SHARE * (to - from))
                return null;

            return shown;
        }

        /// <summary>
        /// The text showing at <paramref name="time"/>: the word, as far as its syllables have got. Null before the first.
        /// </summary>
        /// <param name="words">The words as <see cref="Shown"/> gives them.</param>
        /// <param name="time">The moment, on the same clock as the words.</param>
        public static string? SungAt(IReadOnlyList<SungWord> words, double time)
        {
            int current = -1;

            for (int i = 0; i < words.Count && words[i].StartTime <= time; i++)
            {
                if (time < words[i].EndTime)
                    current = i;
            }

            if (current < 0)
                return null;

            int first = current;
            while (first > 0 && words[first].ContinuesWord)
                first--;

            return string.Concat(words.Skip(first).Take(current - first + 1).Select(w => w.Text));
        }
    }
}
