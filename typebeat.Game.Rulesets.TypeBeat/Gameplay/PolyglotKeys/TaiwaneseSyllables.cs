// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// Taiwanese syllables in plain letters, in either of the two romanisations in use, Tai-lo and POJ. There is no dictionary:
    /// what a character is read as comes from the map's romanised text.
    /// </summary>
    internal static class TaiwaneseSyllables
    {
        /// <summary>The raised n of POJ, "nn" on the keyboard.</summary>
        private const char nasal = '\u207F';

        /// <summary>The dot of a POJ o, a second o on the keyboard.</summary>
        private const char dot = '\u0358';

        // The accents of tones 2, 3, 5, 6, 7, 8 and 9 (which each romanisation writes its own way). Tones 1 and 4 have none.
        private const string tone_marks = "\u0301\u0300\u0302\u030C\u0304\u030D\u030B\u0306";
        private const string tone_digits = "23567899";

        private const int longest = 9;
        private const int impossible = 1_000_000;

        private static readonly Regex syllable = new Regex(@"^(?:tsh?|chh?|[ptk]h?|ng|[bmnlgjhs])?(?:"
                                                           + @"(?:i?a|ir?)(?:[mnptk]|ng)|i?o(?:[mpk]|ng)|u[nt]|[uo]a(?:[ntk]|ng)|e(?:k|ng)"
                                                           + @"|(?:[aeiou]|oo|ee|ai|au|ia|iau|io|iu|[uo]ai?|[uo]e|ui|ir|ere?)(?:h|nnh?|hnn)?"
                                                           + @"|(?:m|ng)h?)$", RegexOptions.CultureInvariant);

        /// <summary>What the two romanisations write differently. The longer of a pair that holds the other comes second.</summary>
        private static readonly (string, string)[] equivalents =
        {
            ("ts", "ch"), ("ua", "oa"), ("ue", "oe"), ("ing", "eng"), ("ik", "ek"), ("onn", "oonn"), ("nnh", "hnn"),
        };

        /// <summary>The tone a key types, as its digit: the digit itself, or the accent on its own. Otherwise '\0'.</summary>
        public static char ToneOf(char key)
            => key is >= '1' and <= '9' ? key : tone_marks.IndexOf(key) is >= 0 and int index ? tone_digits[index] : '\0';

        /// <summary>The plain letters <paramref name="c"/> is typed with (none for an accent) and its tone, or null when it is no Latin letter.</summary>
        public static (string Letters, char Tone)? KeysOf(char c)
        {
            if (char.IsAsciiLetter(c))
                return (c.ToString(), '\0');

            if (c is nasal or dot)
                return (c == dot ? "o" : "nn", '\0');

            if (c < 0x80 || char.IsSurrogate(c))
                return null;

            string letters = string.Empty;
            char tone = '\0';

            foreach (char part in Typeability.SpellSpecialLetters(c.ToString().Normalize(NormalizationForm.FormD)))
            {
                if (OriginalHolds.IsAccent(part))
                    tone = ToneOf(part);
                else if (char.IsAsciiLetter(part))
                    letters += part;
                else
                    return null;
            }

            return (letters, tone);
        }

        /// <summary>Whether <paramref name="c"/> is typed as a syllable: a han character, or a sign of another script used as one.</summary>
        public static bool IsCharacter(char c) => IsCharacter(new Rune(char.IsSurrogate(c) ? '\0' : c));

        public static bool IsCharacter(Rune rune) => Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.OtherLetter || rune.Value is '\u3005' or '\u3007';

        /// <summary>Whether plain letters can be cut into Taiwanese syllables.</summary>
        public static bool IsTaiwanese(string letters)
        {
            letters = letters.ToLowerInvariant();
            var reached = new bool[letters.Length + 1];
            reached[0] = true;

            for (int at = 0; at < letters.Length; at++)
            {
                for (int length = 1; reached[at] && length <= Math.Min(longest, letters.Length - at); length++)
                    reached[at + length] |= syllable.IsMatch(letters.AsSpan(at, length));
            }

            return reached[^1];
        }

        /// <summary>Every way to type a reading, as the map writes it first. One that is no Taiwanese syllable is only typed as it is.</summary>
        public static IReadOnlyList<string> SpellingsOf(string reading)
        {
            var spellings = new List<string> { reading };

            if (!syllable.IsMatch(reading))
                return spellings;

            foreach (var (one, other) in equivalents)
            {
                spellings.AddRange(spellings.Where(s => s.Contains(one) || s.Contains(other))
                                            .Select(s => s.Contains(other) ? s.Replace(other, one) : s.Replace(one, other)).ToArray());
            }

            return spellings;
        }

        /// <summary>
        /// Shares a romanised text out between the characters of the words it spells, one syllable each. The result has one
        /// reading for each character that is a cell, or is null when the text does not fit the words.
        /// </summary>
        public static IReadOnlyList<string>? Share(string? romanised, IEnumerable<string> words)
        {
            var breaks = new HashSet<int> { 0 };
            var text = new StringBuilder();

            foreach (char c in romanised ?? string.Empty)
            {
                if (KeysOf(c) is { } keys)
                    text.Append(keys.Letters.ToLowerInvariant());
                else
                    breaks.Add(text.Length);
            }

            string letters = text.ToString();
            breaks.Add(letters.Length);
            var parts = words.SelectMany(partsOf).ToArray();

            if (letters.Length == 0)
                return null;

            if (parts.Length == 1)
                return parts[0].IsCell ? new[] { letters } : Array.Empty<string>();

            var known = new Dictionary<(int, int), (int Cost, int Length)>();

            if (best(0, 0).Cost >= impossible)
                return null;

            var readings = new List<string>();

            for (int part = 0, at = 0; part < parts.Length; at += best(part++, at).Length)
            {
                if (parts[part].IsCell)
                    readings.Add(letters.Substring(at, best(part, at).Length));
            }

            return readings;

            (int Cost, int Length) best(int part, int at)
            {
                if (part == parts.Length)
                    return (at == letters.Length ? 0 : impossible, 0);

                if (known.TryGetValue((part, at), out var found))
                    return found;

                found = (impossible, 0);

                foreach (var (cost, length) in parts[part].Latin == null ? syllablesAt(at) : latinAt(parts[part], at))
                {
                    int total = cost + best(part + 1, at + length).Cost;

                    if (total < found.Cost)
                        found = (total, length);
                }

                return known[(part, at)] = found;
            }

            IEnumerable<(int Cost, int Length)> syllablesAt(int at)
            {
                for (int length = 1; at + length <= letters.Length; length++)
                {
                    bool whole = breaks.Contains(at + length);

                    if (length <= longest && syllable.IsMatch(letters.AsSpan(at, length)))
                        yield return (breaks.Contains(at) ? 0 : costOfCut(at, length), length);
                    else if (whole && breaks.Contains(at))
                        yield return (100, length); // set apart by the mapper, so it is one character's all the same

                    if (whole)
                        yield break;
                }
            }

            // Where the mapper wrote several syllables together, a syllable seldom starts with a vowel, and more seldom takes
            // an n or ng that can end the one before.
            int costOfCut(int at, int length)
            {
                if (length == 1 || "aeiou".Contains(letters[at]))
                    return 2;

                return letters[at] == 'n' && (letters[at + 1] == 'g' || "aeiou".Contains(letters[at - 1])) ? 3 : 0;
            }

            // The text a map stores has lost the raised n and the dot.
            IEnumerable<(int Cost, int Length)> latinAt(Part part, int at)
                => new[] { part.Latin!, part.Stored! }.Where(l => string.CompareOrdinal(letters, at, l, 0, l.Length) == 0).Select(l => (0, l.Length));
        }

        /// <summary>A character of a word, or a run of Latin letters between two.</summary>
        private readonly record struct Part(bool IsCell, string? Latin = null, string? Stored = null);

        private static IEnumerable<Part> partsOf(string word)
        {
            string latin = string.Empty, stored = string.Empty;

            foreach (Rune rune in PolyglotText.CellText(word).EnumerateRunes())
            {
                if (!IsCharacter(rune) && rune.IsBmp && KeysOf((char)rune.Value) is { } keys)
                {
                    latin += keys.Letters.ToLowerInvariant();
                    stored += rune.Value is nasal or dot ? string.Empty : keys.Letters.ToLowerInvariant();
                    continue;
                }

                if (latin.Length > 0)
                    yield return new Part(false, latin, stored);

                latin = stored = string.Empty;

                // A character the game cannot hold in a cell still has its syllable in the text.
                if (IsCharacter(rune))
                    yield return new Part(rune.IsBmp && Typeability.IsPolyglotTypeCell((char)rune.Value));
            }

            if (latin.Length > 0)
                yield return new Part(false, latin, stored);
        }
    }
}
