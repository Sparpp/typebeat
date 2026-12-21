// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Picks the beatdrop map's words the intro builds up round its keyboard.
    /// </summary>
    public static class IntroLyrics
    {
        /// <summary>
        /// The words sung between <paramref name="from"/> and <paramref name="to"/>, in order. Each is its pieces: one for a
        /// plain word, one per syllable for a word the map splits, each timed by when it starts being sung, since a piece
        /// stays once it has appeared. A word still being sung as the stretch begins starts at <paramref name="from"/>, with
        /// the syllables it has reached by then as one piece; words sung before that are left out.
        /// </summary>
        /// <param name="pieces">Every word of the song with its sung times, a word split into syllables as one entry per
        /// syllable (see <see cref="Rulesets.Ruleset.GetSungWords"/>).</param>
        /// <param name="from">The start of the stretch, on the same clock as the pieces.</param>
        /// <param name="to">Its end: a piece that starts here or later is left out.</param>
        public static IReadOnlyList<IReadOnlyList<SungWord>> Words(IEnumerable<SungWord> pieces, double from, double to)
        {
            var words = new List<List<SungWord>>();

            foreach (var piece in pieces)
            {
                if (!piece.ContinuesWord || words.Count == 0)
                    words.Add(new List<SungWord>());

                words[^1].Add(piece);
            }

            var shown = new List<IReadOnlyList<SungWord>>();

            foreach (var word in words)
            {
                var inside = word.Where(p => p.StartTime < to).ToList();

                if (inside.Count == 0 || inside.Max(p => p.EndTime) <= from)
                    continue;

                var result = new List<SungWord>();

                // What has been sung of the word by the time the stretch begins shows at once, as one piece.
                var begun = inside.Where(p => p.StartTime <= from).ToList();
                if (begun.Count > 0)
                    result.Add(new SungWord(string.Concat(begun.Select(p => p.Text)), from, Math.Max(from, begun.Max(p => p.EndTime))));

                result.AddRange(inside.Where(p => p.StartTime > from));

                for (int i = 0; i < result.Count; i++)
                    result[i] = result[i] with { ContinuesWord = i > 0 };

                shown.Add(result);
            }

            return shown.OrderBy(w => w[0].StartTime).ToList();
        }
    }
}
