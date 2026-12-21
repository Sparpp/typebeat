// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Works out how the intro types the beatdrop map's lyrics: which lines, and when each character lands.
    /// </summary>
    /// <remarks>
    /// The intro scrubber page draws its preview from a JavaScript copy of this. Keep the two in step.
    /// </remarks>
    public static class IntroLyrics
    {
        /// <summary>
        /// The least a character takes on average when the typing is behind the singing: two a frame at 60 fps.
        /// </summary>
        private const double fastest = 1000 / 120.0;

        /// <summary>
        /// A line's last character lands at least this long before the line goes.
        /// </summary>
        private const double finish_margin = 50;

        /// <summary>
        /// A line is typed only if it stays up for this long on top of the least time it takes to type.
        /// </summary>
        private const double reading_time = 150;

        /// <summary>
        /// A line that starts being sung less than this long before the end is left out: it would replace a finished line, or
        /// push the keyboard aside, only to go again.
        /// </summary>
        private const double too_late = 300;

        /// <summary>
        /// One line of the lyrics as the intro types it. It stays until the next one starts.
        /// </summary>
        public sealed class TypedLine
        {
            /// <summary>
            /// The line as it ends up.
            /// </summary>
            public readonly string Text;

            /// <summary>
            /// When each character of <see cref="Text"/> lands.
            /// </summary>
            public readonly IReadOnlyList<double> Times;

            public double Start => Times[0];

            public TypedLine(string text, IReadOnlyList<double> times)
            {
                Text = text;
                Times = times;
            }

            /// <summary>
            /// How many characters have landed by <paramref name="time"/>.
            /// </summary>
            public int TypedBy(double time)
            {
                int typed = 0;

                while (typed < Times.Count && Times[typed] <= time)
                    typed++;

                return typed;
            }
        }

        /// <summary>
        /// The lines to type between <paramref name="from"/> and <paramref name="to"/>, in order. Each word starts landing when it
        /// starts being sung, a word split into syllables one syllable at a time, its characters spaced by
        /// <paramref name="gaps"/> and closer together only where the next word comes sooner. What was sung of a line before
        /// <paramref name="from"/> is typed from there, and the typing catches up with the singing.
        /// </summary>
        /// <param name="pieces">Every word of the song with its sung times, a word split into syllables as one entry per
        /// syllable (see <see cref="Rulesets.Ruleset.GetSungWords"/>).</param>
        /// <param name="from">When typing can start, on the same clock as the pieces.</param>
        /// <param name="to">When everything goes.</param>
        /// <param name="gaps">The time from each keystroke to the next, used in turn, over and over.</param>
        public static IReadOnlyList<TypedLine> Lines(IEnumerable<SungWord> pieces, double from, double to, IReadOnlyList<double> gaps)
        {
            var candidates = pieces.GroupBy(p => p.Line)
                                   .Where(l => l.Max(p => p.EndTime) > from)
                                   .Select(wordsOf)
                                   .OrderBy(startOf)
                                   .ToList();

            double startOf(List<List<SungWord>> line) => Math.Max(from, line[0][0].StartTime);

            var lines = new List<TypedLine>();
            double until = to;

            // From the last line back: what a line has time for depends on when the one after it takes over.
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                if (to - startOf(candidates[i]) < too_late)
                    continue;

                var line = type(candidates[i], from, until, gaps);

                if (line == null)
                    continue;

                lines.Insert(0, line);
                until = line.Start;
            }

            return lines;
        }

        private static List<List<SungWord>> wordsOf(IEnumerable<SungWord> line)
        {
            var words = new List<List<SungWord>>();

            foreach (var piece in line)
            {
                if (!piece.ContinuesWord || words.Count == 0)
                    words.Add(new List<SungWord>());

                words[^1].Add(piece);
            }

            return words;
        }

        /// <summary>
        /// Types one line, or returns null if there is no time for it before <paramref name="until"/>.
        /// </summary>
        private static TypedLine? type(List<List<SungWord>> words, double from, double until, IReadOnlyList<double> gaps)
        {
            double deadline = until - finish_margin;

            // The words there is time to type: a word is typed whole or left out, with everything after it.
            var typed = words.TakeWhile(w => Math.Max(from, w[0].StartTime) + w.Sum(p => p.Text.Length) * fastest <= deadline).ToList();

            if (typed.Count == 0)
                return null;

            // What is typed in one go: each word or syllable from when it is sung, and the space after a word with it.
            var runs = new List<(double Start, string Text)>();

            for (int i = 0; i < typed.Count; i++)
            {
                int left = typed[i].Sum(p => p.Text.Length);

                for (int j = 0; j < typed[i].Count; j++)
                {
                    var piece = typed[i][j];
                    string text = j == typed[i].Count - 1 && i < typed.Count - 1 ? piece.Text + ' ' : piece.Text;

                    // A syllable sung too late to be typed comes early, so that the word is whole by the end.
                    double start = Math.Max(from, Math.Min(piece.StartTime, deadline - left * fastest));
                    left -= piece.Text.Length;

                    if (runs.Count > 0 && runs[^1].Start >= start)
                        runs[^1] = (runs[^1].Start, runs[^1].Text + text);
                    else
                        runs.Add((start, text));
                }
            }

            string whole = string.Concat(runs.Select(r => r.Text));

            if (until - runs[0].Start < whole.Length * fastest + reading_time)
                return null;

            var times = new List<double>();
            double free = runs[0].Start;

            for (int i = 0; i < runs.Count; i++)
            {
                int first = times.Count, count = runs[i].Text.Length;
                double start = Math.Max(runs[i].Start, free);
                double next = i + 1 < runs.Count ? runs[i + 1].Start : deadline;

                double unhurried = 0;
                for (int k = 0; k < count; k++)
                    unhurried += gaps[(first + k) % gaps.Count];

                double length = Math.Max(count * fastest, Math.Min(unhurried, next - start));
                double passed = 0;

                for (int k = 0; k < count; k++)
                {
                    times.Add(start + passed / unhurried * length);
                    passed += gaps[(first + k) % gaps.Count];
                }

                free = start + length;
            }

            // Still behind at the end: the whole line is typed a little faster.
            if (times[^1] > deadline)
            {
                double squeeze = (deadline - times[0]) / (times[^1] - times[0]);

                for (int i = 1; i < times.Count; i++)
                    times[i] = times[0] + (times[i] - times[0]) * squeeze;
            }

            return new TypedLine(whole, times);
        }
    }
}
