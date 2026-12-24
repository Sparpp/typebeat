// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using Kawazu;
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
        /// <summary>
        /// The words of a run of text without spaces, as the dictionary divides it. A long vowel mark the
        /// dictionary cuts off (夢|ー) stays with the word it lengthens.
        /// </summary>
        internal static IReadOnlyList<string> Words(string run, string? language)
        {
            if (JapaneseReading.Segment(run, language) is not { } pieces)
                return new[] { run };

            var words = new List<string>(pieces.Count);

            foreach (string piece in pieces)
            {
                if (words.Count > 0 && char.IsLetter(words[^1][^1]) && piece[0] is ('ー' or 'ｰ') && piece.All(c => c is 'ー' or 'ｰ' || char.IsPunctuation(c)))
                    words[^1] += piece;
                else
                    words.Add(piece);
            }

            return words;
        }

        /// <summary>
        /// Romanises one of <see cref="Words"/>. The dictionary cuts most past tenses and te forms after the small
        /// tsu (笑っ|た), which spells nothing on its own: the consonant it doubles in <paramref name="next"/>, the
        /// word after it in the same run, closes this word ("warat ta").
        /// </summary>
        internal static LyricOriginals.RomanisedWord Romanise(string word, string? next, string? language, bool keepMarkers = false)
        {
            var romanised = LyricOriginals.RomaniseWord(word, language, keepMarkers);
            return next != null && JapaneseReading.IsJapanese(language) && romanised.Text.Length > 0 && endsInSmallTsu(word)
                ? romanised.EndingIn(doubledConsonant(next))
                : romanised;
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
