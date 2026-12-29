// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Import
{
    /// <summary>
    /// A lyrics document as the auto aligner is given it. The aligner hears a to z only, so every word of another script
    /// is written as the romanisation the map gets, one aligner word for each word of the map. What each of them stands
    /// for is kept here, and <see cref="TimingJsonPostProcess.RomaniseLines"/> puts the original text back beside the
    /// times. A line in Latin letters alone is given as it was written, and so is a word the romaniser cannot spell.
    /// </summary>
    public sealed class AlignerLyrics
    {
        // Where the aligner ends a line, and what it takes off the front of one.
        private static readonly Regex line_end = new Regex("(\r\n|[\n\r\v\f\x1c-\x1e\u0085\u2028\u2029])", RegexOptions.Compiled);
        private static readonly Regex line_start = new Regex(@"^\ufeff?\s*(?:\[\d+:\d{1,2}(?:\.\d+)?\]\s*)*", RegexOptions.Compiled);

        /// <summary>The document to give the aligner.</summary>
        public string Text { get; }

        private readonly IReadOnlyList<Line> lines;

        private AlignerLyrics(string text, IReadOnlyList<Line> lines)
        {
            Text = text;
            this.lines = lines;
        }

        /// <summary>One line: how the aligner was given it, how it was written, and its words, none when it was given as written.</summary>
        internal sealed record Line(string Sent, string Source, IReadOnlyList<Word> Words);

        /// <summary>
        /// One word of a line. <paramref name="Cuts"/> are the places in its romanisation where the aligner was told to
        /// start a syllable, and null when it finds the syllables itself or the word was given as written.
        /// </summary>
        internal sealed record Word(LyricOriginals.RomanisedWord Romanised, bool Respelled, IReadOnlyList<int>? Cuts);

        /// <summary><paramref name="lyrics"/> with its brackets on their own (see <see cref="BackingVocalImport.SeparateBrackets"/>) and romanised under <paramref name="language"/>.</summary>
        public static AlignerLyrics From(string lyrics, string? language)
        {
            lyrics = BackingVocalImport.SeparateBrackets(lyrics);

            var lines = new List<Line>();
            var text = new StringBuilder(lyrics.Length);

            // The line ends are captured, so they come back as every other piece.
            foreach (string piece in line_end.Split(lyrics))
            {
                string start = line_start.Match(piece).Value;
                var line = romanise(LyricOriginals.CollapseWhitespace(piece[start.Length..]), language);

                lines.Add(line);
                text.Append(line.Words.Count == 0 ? piece : start + line.Sent);
            }

            return new AlignerLyrics(text.ToString(), lines);
        }

        private static Line romanise(string source, string? language)
        {
            // The aligner skips a section header ("[Chorus]").
            if (!Romaniser.HasNonLatin(source) || (source[0] == '[' && source.IndexOf(']') == source.Length - 1))
                return new Line(source, source, Array.Empty<Word>());

            string[] tokens = source.Split(' ');
            var chinese = ChineseImport.ForLine(language, tokens);
            var sent = new List<string>();
            var words = new List<Word>();

            foreach (string token in tokens)
            {
                // The aligner reads accented Latin letters itself.
                var pieces = Romaniser.HasNonLatin(token) ? ChineseImport.Words(token, language) : new[] { token };

                for (int i = 0; i < pieces.Count; i++)
                {
                    var romanised = ChineseImport.Read(chinese, pieces[i], i + 1 < pieces.Count ? pieces[i + 1] : null, language, keepMarkers: true);
                    bool respelled = Romaniser.HasNonLatin(pieces[i]) && !romanised.Flagged && romanised.Text.Length > 0 && !romanised.Text.Any(char.IsWhiteSpace);
                    var cuts = respelled ? syllableCuts(romanised, language) : null;

                    words.Add(new Word(romanised, respelled, cuts));
                    sent.Add(!respelled ? pieces[i] : cuts == null ? romanised.Text : string.Join('-', SyllableSegments.SegmentTexts(romanised.Text, cuts)));
                }
            }

            return words.Any(w => w.Respelled) ? new Line(string.Join(' ', sent), source, words) : new Line(source, source, Array.Empty<Word>());
        }

        /// <summary>
        /// The syllables of a word, which the aligner cannot tell from the Latin letters: a block of hangul each (neo|reul,
        /// not ne|o|reul), and the import's own in an alphabet (lyu|bi|myy, not lyu|bi|my|y). Null for the kana and the
        /// characters, whose sounds it finds itself.
        /// </summary>
        private static int[]? syllableCuts(LyricOriginals.RomanisedWord word, string? language)
        {
            if (word.Text.Contains('-') || word.Source.Any(c => c is >= '\u3041' and <= '\u30ff') || ChineseImport.ContainsHan(word.Source))
                return null;

            if (!word.Source.Any(PolyglotText.IsHangulSyllable))
                return ImportSyllables.CutsOf(word.Text, word.Original ?? word.Source, language);

            var cuts = new List<int>();

            // A bracket or a mark on its own is no syllable.
            foreach ((_, int cut) in word.MapSplits(Enumerable.Range(1, Math.Max(0, word.Source.Length - 1)).ToArray()))
            {
                if (word.Text[(cuts.Count == 0 ? 0 : cuts[^1])..cut].Any(char.IsAsciiLetter) && word.Text[cut..].Any(char.IsAsciiLetter))
                    cuts.Add(cut);
            }

            return cuts.ToArray();
        }

        /// <summary>
        /// The line that the aligner answered with <paramref name="text"/>, or null when it was given as written or came
        /// back with another number of words. The aligner answers in the order of the document, so the search goes on from
        /// <paramref name="next"/>.
        /// </summary>
        internal Line? Take(string text, int wordCount, ref int next)
        {
            string answered = LyricOriginals.CollapseWhitespace(text);

            for (int i = next; i < lines.Count; i++)
            {
                if (lines[i].Sent != answered)
                    continue;

                next = i + 1;
                return wordCount > 0 && lines[i].Words.Count == wordCount ? lines[i] : null;
            }

            return null;
        }
    }
}
