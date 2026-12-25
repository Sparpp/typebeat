// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Kawazu;
using NMeCab.Specialized;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Import
{
    /// <summary>
    /// Spells Japanese lyrics as they are imported or typed into the editor. Play, ratings and stored replays
    /// read the lyric of a saved map again through <see cref="JapaneseReading"/> and
    /// <see cref="LyricOriginals.RomaniseWord"/>, so the answers of those two may never change: what they get wrong
    /// for new text is put right here.
    /// </summary>
    internal static class JapaneseImport
    {
        private static readonly object gate = new object();
        private static readonly Lazy<MeCabIpaDicTagger> tagger = new Lazy<MeCabIpaDicTagger>(() => MeCabIpaDicTagger.Create(JapaneseDictionary.UnpackedDirectory));

        /// <summary>
        /// The words of a run of text without spaces, as the dictionary divides it. A long vowel mark the
        /// dictionary cuts off (夢|ー) stays with the word it lengthens.
        /// </summary>
        internal static IReadOnlyList<string> Words(string run, string? language)
        {
            if (!JapaneseReading.IsJapanese(language) || !run.Any(Utilities.IsKanji) || parse(Typeability.ToPlain(run)) is not { } nodes)
                return new[] { run };

            var words = new List<string>(nodes.Length);
            string opening = string.Empty;
            int at = 0;

            // Punctuation joins the words as in JapaneseReading.Segment. That one finds no words at all in a run with one
            // that Kawazu fails on (照る照る坊主).
            foreach (string surface in nodes.Select(n => n.Surface).Where(s => s.Length > 0))
            {
                // Cut from the run itself: the dictionary read its escaped marks as plain ones.
                string piece = run.Substring(at, surface.Length);
                at += piece.Length;

                if (piece.All(c => char.IsPunctuation(c) || Typeability.IsStandIn(c)))
                {
                    if (words.Count == 0 || Romaniser.MARKS_OPENING.Contains(piece[0]) || "([{“".Contains(Typeability.ToPlain(piece[0])))
                        opening += piece;
                    else
                        words[^1] += piece;

                    continue;
                }

                if (words.Count > 0 && opening.Length == 0 && char.IsLetter(words[^1][^1]) && piece.All(c => c is 'ー' or 'ｰ'))
                    words[^1] += piece;
                else
                    words.Add(opening + piece);

                opening = string.Empty;
            }

            if (opening.Length > 0 && words.Count > 0)
                words[^1] += opening;

            return words.Count > 1 ? words : new[] { run };
        }

        /// <summary>
        /// Romanises one of <see cref="Words"/>. The dictionary cuts most past tenses and te forms after the small
        /// tsu (笑っ|た), which spells nothing on its own: the consonant it doubles in <paramref name="next"/>, the
        /// word after it in the same run, closes this word ("warat ta").
        /// </summary>
        internal static LyricOriginals.RomanisedWord Romanise(string word, string? next, string? language, bool keepMarkers = false)
        {
            var romanised = romaniseMixed(word, language) ?? LyricOriginals.RomaniseWord(word, language, keepMarkers);
            return next != null && JapaneseReading.IsJapanese(language) && romanised.Text.Length > 0 && endsInSmallTsu(word)
                ? romanised.EndingIn(doubledConsonant(next))
                : romanised;
        }

        /// <summary>
        /// Romanises a word with kana between its kanji (当たり前, 話し言葉) by the dictionary's reading of the whole
        /// word. Kawazu divides that reading over the characters wrongly: it loses or repeats parts of it. Null for
        /// every other word and where the dictionary has no reading.
        /// </summary>
        private static LyricOriginals.RomanisedWord? romaniseMixed(string word, string? language)
        {
            if (!JapaneseReading.IsJapanese(language) || !kanaBetweenKanji(word) || parse(word) is not { } nodes || !nodes.Any(n => kanaBetweenKanji(n.Surface)))
                return null;

            var reading = new StringBuilder();
            // The characters each kana of the reading spells.
            var spans = new List<(int Start, int End)>();
            int at = 0;

            foreach (var node in nodes)
            {
                string surface = node.Surface;
                var parts = surface.Select(c => c.ToString()).ToArray();

                if (surface.Any(Utilities.IsKanji))
                {
                    string kana = Utilities.ToRawHiragana(node.Reading ?? string.Empty);

                    if (kana.Length == 0 || !kana.All(Utilities.IsKana))
                        return null;

                    parts = JapaneseCharacterReadings.Split(surface, kana);

                    // Fewer syllables than characters (しょ for 背負). Only the spelling counts here: a unit takes in every
                    // character its syllable is spread over.
                    if (parts.Length != surface.Length)
                        parts = JapaneseCharacterReadings.Split(surface, kana, legacySyllables: true);

                    if (parts.Length != surface.Length)
                        return null;
                }

                foreach (string part in parts)
                {
                    reading.Append(part);
                    spans.AddRange(Enumerable.Repeat((at, at + 1), part.Length));
                    at++;
                }
            }

            var spelled = Romaniser.Romanise(reading.ToString(), "japanese");

            if (at != word.Length || !spelled.IsComplete)
                return null;

            var units = spelled.Units.Select(u =>
            {
                int start = spans[u.SourceStart].Start;
                return u with { SourceStart = start, SourceLength = spans[u.SourceStart + u.SourceLength - 1].End - start };
            }).ToArray();

            // One source word is one typed word: no space after a mark (see LyricOriginals.RomaniseWord).
            int[] index = new int[spelled.Text.Length + 1];
            for (int i = 0; i < spelled.Text.Length; i++)
                index[i + 1] = index[i] + (spelled.Text[i] == ' ' ? 0 : 1);

            return new LyricOriginals.RomanisedWord(word, spelled.Text.Replace(" ", string.Empty), false, new Romaniser.Result(spelled.Text, spelled.Unromanised, units), index);
        }

        private static bool kanaBetweenKanji(string text)
        {
            int first = text.TakeWhile(c => !Utilities.IsKanji(c)).Count();
            return text.Skip(first).SkipWhile(Utilities.IsKanji).Any(Utilities.IsKanji);
        }

        /// <summary>The dictionary's words of <paramref name="text"/>, or null when they do not spell all of it.</summary>
        private static MeCabIpaDicNode[]? parse(string text)
        {
            try
            {
                MeCabIpaDicNode[] nodes;

                // The tagger is mutable.
                lock (gate)
                    nodes = tagger.Value.Parse(text);

                return string.Concat(nodes.Select(n => n.Surface)) == text ? nodes : null;
            }
            catch (Exception)
            {
                // JapaneseReading is asked next, and logs a dictionary that cannot be loaded.
                return null;
            }
        }

        /// <summary>
        /// <paramref name="unit"/> with its cuts linked to its original when it ends in a doubled consonant. Read
        /// alone, 分かっ is "waka", so the cuts of "wa|kat" could not be found in it later.
        /// </summary>
        internal static TimedUnit WithOriginalCuts(TimedUnit unit)
        {
            if (unit.OriginalSplits.Count > 0 || !EndsInDoubledConsonant(unit.Text, unit.Original))
                return unit;

            var links = SyllableSegments.SplitsFor(unit)
                                        .Select(cut => (Cut: cut, Source: OriginalLyricAlignment.SourceCut(unit.Original!, unit.Text[..^1], cut, "japanese")))
                                        .Where(c => c.Source != null)
                                        .Select(c => new OriginalLyricSplit(c.Cut, c.Source!.Value))
                                        .ToArray();
            return links.Length == 0 ? unit : OriginalLyricSubdivisions.WithExplicit(unit, links);
        }

        /// <summary><paramref name="line"/> with each word spelled as its original reads alone, to match the words with an original.</summary>
        internal static LyricLine AsRead(LyricLine line) => !line.Units.Any(u => EndsInDoubledConsonant(u.Text, u.Original)) ? line : new LyricLine
        {
            RawText = line.RawText,
            Original = line.Original,
            StartTime = line.StartTime,
            EndTime = line.EndTime,
            SingEndTime = line.SingEndTime,
            Units = line.Units.Select(u => EndsInDoubledConsonant(u.Text, u.Original)
                ? new TimedUnit { Text = u.Text[..^1], Original = u.Original, StartTime = u.StartTime, EndTime = u.EndTime }
                : u).ToArray(),
        };

        /// <summary>Whether a word carries the consonant that <see cref="Romanise"/> adds.</summary>
        internal static bool EndsInDoubledConsonant(string text, string? original)
            => original != null && endsInSmallTsu(original) && text.Length > 1 && isDoubling(text[^1]);

        private static bool endsInSmallTsu(string text) => text.Length > 0 && text[^1] is 'っ' or 'ッ' or 'ｯ';

        // An n does not double in typed Japanese: at the end of a word it reads as ん.
        private static bool isDoubling(char c) => c is >= 'a' and <= 'z' && !"aiueon".Contains(c);

        private static string doubledConsonant(string next)
        {
            string kana = string.Concat(next.TakeWhile(Utilities.IsKana));

            if (kana.Length == 0 || endsInSmallTsu(kana[..1]))
                return string.Empty;

            string doubled = Romaniser.Romanise("っ" + kana, "japanese").Text;
            return doubled.Length > 1 && isDoubling(doubled[0]) && (doubled[0] == doubled[1] || doubled.StartsWith("tch", StringComparison.Ordinal))
                ? doubled[..1]
                : string.Empty;
        }
    }
}
