// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// The lyrics as they are sung: in the song's own script where the map has it, as the mapper wrote them otherwise.
    /// </summary>
    public static class SungLyrics
    {
        /// <summary>
        /// The words of <paramref name="line"/>. A word with syllable boundaries comes as one entry per syllable, each from its boundary
        /// to the next, one with pauses as one for what is sung between them, and a letter with a hold as one of its own, for the time of the hold. A freestyle mark (<see cref="Typeability.FREESTYLE_MARKER"/>) comes as <see cref="SungWord.FREESTYLE"/>.
        /// </summary>
        public static IReadOnlyList<SungWord> WordsOf(LyricLine line, int index)
        {
            var words = TypeBeatEditorOperations.WordSlots(line)
                                                .SelectMany(slot => slot.UnitIndex is int i
                                                    ? partsOf(line.Units[i], index)
                                                    : new[] { new SungWord(shown(slot.Original, false), slot.StartTime, slot.EndTime, Line: index) })
                                                .ToArray();

            string original = LyricOriginals.CollapseWhitespace(shown(TypeBeatEditorOperations.OriginalCaption(line), true));

            return original.Length > 0 && words.Length > 0 ? inOriginal(original, words) : words;
        }

        /// <param name="text">What is stored.</param>
        /// <param name="freestyle">Whether its freestyle marks are any, rather than the ampersands of the song's own spelling, which are dropped.</param>
        private static string shown(string? text, bool freestyle)
            => string.Concat(PolyglotText.ToNfc(text)
                                         .Where(c => freestyle || !Typeability.IsFreestyle(c))
                                         .Select(c => Typeability.IsFreestyle(c) ? SungWord.FREESTYLE : Typeability.ToPlain(c)));

        private static IEnumerable<SungWord> partsOf(TimedUnit unit, int line)
        {
            string text = unit.Original ?? unit.Text;
            bool freestyle = unit.Text.Any(Typeability.IsFreestyle);

            // The syllables and pauses are cut and the letters held in the typed text, so about as far into the original.
            double ratio = (double)text.Length / Math.Max(1, unit.Text.Length);
            var runs = new List<(int TypedFrom, int From, double Start, double End)>();
            int typed = 0;

            foreach (var run in PausedWord.DisplayRuns(unit.Text, unit, unit.StartTime, unit.EndTime))
            {
                int cut = (int)Math.Round(typed * ratio);

                // A character of the original that stands for several of them is sung from the first to the last.
                if (runs.Count > 0 && (cut <= runs[^1].From || cut >= text.Length))
                    runs[^1] = runs[^1] with { End = run.EndTime };
                else
                    runs.Add((typed, cut, run.StartTime, run.EndTime));

                typed += run.Text.Length;
            }

            var holds = HeldWord.UsableHolds(unit);
            var parts = new List<SungWord>();

            for (int i = 0; i < runs.Count; i++)
            {
                (int typedFrom, int from, double start, double end) = runs[i];
                (int typedTo, int to) = i + 1 < runs.Count ? (runs[i + 1].TypedFrom, runs[i + 1].From) : (unit.Text.Length, text.Length);

                foreach (var hold in holds.Where(h => h.Char >= runs[i].TypedFrom && h.Char < typedTo))
                {
                    int held = Math.Max(from, (int)(hold.Char * ratio));

                    if (held >= to || char.IsSurrogate(text[held]))
                        continue;

                    // A character of the original that also stands for typed letters before the held one is sung from the first of them.
                    double heldFrom = held == from && hold.Char > typedFrom ? start : hold.StartTime;

                    add(from, held, start, heldFrom);
                    add(held, held + 1, heldFrom, hold.EndTime, true);

                    from = held + 1;
                    typedFrom = hold.Char + 1;
                    start = hold.EndTime;
                }

                add(from, to, start, end);
            }

            return parts;

            void add(int from, int to, double start, double end, bool held = false)
            {
                string part = to > from ? shown(text[from..to], freestyle) : string.Empty;

                if (part.Length > 0)
                    parts.Add(new SungWord(part, start, end, parts.Count > 0, line, held));
            }
        }

        /// <summary>
        /// The whole line as the song writes it. The original can say more than its words do, or be there without theirs, so a character
        /// is sung with the one it matches among the <paramref name="words"/>, and those without a match take up the time in between.
        /// </summary>
        private static IReadOnlyList<SungWord> inOriginal(string original, IReadOnlyList<SungWord> words)
        {
            var sung = words.SelectMany((w, i) => w.Text.Where(c => !char.IsWhiteSpace(c)).Select(c => (Character: c, Word: i))).ToArray();
            int[] places = Enumerable.Range(0, original.Length).Where(i => original[i] != ' ').ToArray();
            int?[] matches = match(places.Select(i => original[i]).ToArray(), sung.Select(c => c.Character).ToArray());

            // A mark no word has is an ampersand of the song's own spelling.
            int[] ampersands = places.Where((p, i) => original[p] == SungWord.FREESTYLE && matches[i] == null).ToArray();

            if (ampersands.Length > 0)
            {
                string rest = LyricOriginals.CollapseWhitespace(string.Concat(original.Where((_, i) => !ampersands.Contains(i))));
                return rest.Length > 0 ? inOriginal(rest, words) : words;
            }

            var result = new List<SungWord>();
            int? wordOfLast = null;

            for (int i = 0; i < places.Length; i++)
            {
                bool startsWord = i == 0 || places[i] > places[i - 1] + 1;
                char c = original[places[i]];
                int? word = matches[i] is int m ? sung[m].Word : null;

                if (!startsWord && (word == null ? !char.IsLetterOrDigit(c) && !result[^1].Held : word == wordOfLast))
                {
                    result[^1] = result[^1] with { Text = result[^1].Text + c };
                    continue;
                }

                if (word is int w)
                    result.Add(new SungWord(c.ToString(), words[w].StartTime, words[w].EndTime, !startsWord, words[w].Line, words[w].Held));
                else
                {
                    int next = Array.FindIndex(matches, i, x => x != null);
                    double from = result.Count > 0 ? result[^1].EndTime : words[0].StartTime;
                    double to = Math.Max(from, next < 0 ? words[^1].EndTime : words[sung[matches[next]!.Value].Word].StartTime);

                    result.Add(new SungWord(c.ToString(), from, from + (to - from) / ((next < 0 ? places.Length : next) - i), !startsWord, words[0].Line));
                }

                wordOfLast = word;
            }

            return result;
        }

        /// <summary>
        /// Pairs up as many of the same characters as there can be with both in order: for each of <paramref name="text"/> the place of its
        /// match in <paramref name="other"/>, or null.
        /// </summary>
        private static int?[] match(char[] text, char[] other)
        {
            // How many pairs there can be from here on in both.
            int[,] pairs = new int[text.Length + 1, other.Length + 1];

            for (int i = text.Length - 1; i >= 0; i--)
            {
                for (int j = other.Length - 1; j >= 0; j--)
                    pairs[i, j] = same(i, j) ? pairs[i + 1, j + 1] + 1 : Math.Max(pairs[i + 1, j], pairs[i, j + 1]);
            }

            int?[] matches = new int?[text.Length];

            for (int i = 0, j = 0; i < text.Length && j < other.Length;)
            {
                if (same(i, j))
                    matches[i++] = j++;
                else if (pairs[i + 1, j] >= pairs[i, j + 1])
                    i++;
                else
                    j++;
            }

            return matches;

            bool same(int i, int j) => Typeability.Fold(text[i]) == Typeability.Fold(other[j]);
        }
    }
}
