// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// Which part of a mapper's romanised text spells which character. Pinyin has a closed list of syllables and every
    /// character is one, so the text is cut into as many syllables as there are characters.
    /// </summary>
    internal static class ChinesePinyin
    {
        /// <summary>Each initial and the finals it goes with ("-" for none).</summary>
        private static readonly HashSet<string> syllables = new[]
        {
            "- a ai an ang ao e ei en eng er o ou",
            "b a ai an ang ao ei en eng i ian iang iao ie in ing o u",
            "p a ai an ang ao ei en eng i ia ian iao ie in ing o ou u",
            "m a ai an ang ao e ei en eng i ian iao ie in ing iu o ou u",
            "f a an ang ei en eng iao o ou u",
            "d a ai an ang ao e ei en eng i ia ian iao ie in ing iu ong ou u uan ui un uo",
            "t a ai an ang ao e ei eng i ian iao ie ing ong ou u uan ui un uo",
            "n a ai an ang ao e ei en eng i ia ian iang iao ie in ing iu ong ou u uan ue un uo yu yue",
            "l a ai an ang ao e ei eng i ia ian iang iao ie in ing iu o ong ou u uan ue un uo yu yue",
            "g a ai an ang ao e ei en eng ong ou u ua uai uan uang ui un uo",
            "k a ai an ang ao e ei en eng ong ou u ua uai uan uang ui un uo",
            "h a ai an ang ao e ei en eng ong ou u ua uai uan uang ui un uo",
            "j i ia ian iang iao ie in ing iong iu u uan ue un",
            "q i ia ian iang iao ie in ing iong iu u uan ue un",
            "x i ia ian iang iao ie in ing iong iu u uan ue un",
            "zh a ai an ang ao e ei en eng i ong ou u ua uai uan uang ui un uo",
            "ch a ai an ang ao e en eng i ong ou u ua uai uan uang ui un uo",
            "sh a ai an ang ao e ei en eng i ou u ua uai uan uang ui un uo",
            "r an ang ao e en eng i ong ou u ua uan ui un uo",
            "z a ai an ang ao e ei en eng i ong ou u uan ui un uo",
            "c a ai an ang ao e ei en eng i ong ou u uan ui un uo",
            "s a ai an ang ao e ei en eng i ong ou u uan ui un uo",
            "y a ai an ang ao e i in ing o ong ou u uan ue un",
            "w a ai an ang ei en eng o u",
        }.Select(row => row.Split(' ')).SelectMany(row => row.Skip(1).Select(final => row[0] == "-" ? final : row[0] + final)).ToHashSet();

        private const int longest_syllable = 6;

        /// <summary>
        /// Common characters read with no consonant in front. They settle a text that can be cut in two ways, which always
        /// differ in whether a letter ends one syllable or begins the next (fangan is fang and an in 方案, fan and gan in 反感).
        /// </summary>
        private const string starting_with_a_vowel = "啊阿爱愛哎唉哀癌艾碍礙矮埃挨嗳噯蔼藹隘暧曖安暗岸按案黯俺鞍氨庵昂肮骯傲奥奧澳熬凹袄襖懊翱遨"
                                                     + "额額饿餓恶惡鹅鵝俄扼愕蛾厄娥峨遏噩讹訛鳄鱷呃诶欸恩嗯摁儿兒而耳二尔爾贰貳饵餌哦喔噢欧歐偶鸥鷗呕嘔藕殴毆";

        // What a cut costs, the cheapest being taken. Only the order of size matters.
        private const int unlikely = 1;
        private const int across_a_mapper_cut = 4;
        private const int other_words = 50;
        private const int no_syllable = 200;

        /// <summary>The readings that are no whole syllable, each for the few characters that have it.</summary>
        private static bool isShortReading(ReadOnlySpan<char> letters, char character) => letters switch
        {
            "r" => character is '儿' or '兒',
            "n" or "ng" or "m" or "hm" or "hng" => character is '嗯' or '唔' or '呣' or '姆' or '哼' or '噷',
            _ => false,
        };

        /// <summary>One character of a lyric.</summary>
        /// <param name="Character">The character, or a null character when it takes more than one UTF-16 unit.</param>
        /// <param name="Keys">What types it whatever the map says (empty for a mark), or null when the map has to give its reading.</param>
        public readonly record struct Written(char Character, string? Keys)
        {
            public static Written Of(Rune rune)
            {
                char character = rune.IsBmp ? Typeability.ToPlain((char)rune.Value) : '\0';

                if (char.IsAscii(character) && character != '\0')
                    return new Written(character, char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character).ToString() : string.Empty);

                // 〇 is a number to Unicode.
                if (!Rune.IsLetterOrDigit(rune) && Rune.GetUnicodeCategory(rune) != UnicodeCategory.LetterNumber)
                    return new Written(character, string.Empty);

                var romanised = Romaniser.Romanise(rune.ToString());
                return new Written(character, romanised.IsComplete && romanised.Text.Length > 0 && romanised.Text.All(char.IsAsciiLetterOrDigit) ? romanised.Text.ToLowerInvariant() : null);
            }
        }

        /// <summary>
        /// A romanised text as plain letters, with ü as v. Tone marks, tone digits, apostrophes and the rest are left out, but
        /// each remembers that the mapper's text is cut there.
        /// </summary>
        public sealed class Spelling
        {
            private readonly StringBuilder letters = new StringBuilder();

            private readonly HashSet<int> cuts = new HashSet<int>();

            public string Letters => letters.ToString();

            public bool IsCutAt(int index) => cuts.Contains(index);

            /// <param name="text">The next word.</param>
            /// <param name="cutsAt">Where in it the mapper has cut it.</param>
            public Spelling Add(string text, IEnumerable<int>? cutsAt = null)
            {
                int[] at = cutsAt?.ToArray() ?? Array.Empty<int>();
                cuts.Add(letters.Length);

                for (int i = 0; i < text.Length; i++)
                {
                    if (at.Contains(i))
                        cuts.Add(letters.Length);

                    if (char.IsAsciiDigit(text[i]) && text[i] <= '6' && i > 0 && char.IsLetter(text[i - 1]) && !(i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
                    {
                        cuts.Add(letters.Length);
                        continue;
                    }

                    foreach (char c in char.IsSurrogate(text[i]) ? string.Empty : text[i].ToString().Normalize(NormalizationForm.FormD))
                        add(c);
                }

                cuts.Add(letters.Length);
                return this;
            }

            private void add(char c)
            {
                if (char.IsAsciiLetterOrDigit(c))
                    letters.Append(char.ToLowerInvariant(c));
                else if (letters.Length > 0 && letters[^1] == 'u' && (c == '\u0308' || (c == ':' && letters.Length > 1 && letters[^2] is 'n' or 'l')))
                    letters[^1] = 'v';
                else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    cuts.Add(letters.Length);
            }
        }

        /// <summary>The part of <paramref name="spelling"/> each of <paramref name="written"/> is spelled with, or null when it cannot be shared out.</summary>
        public static string[]? Cut(IReadOnlyList<Written> written, Spelling spelling)
        {
            string letters = spelling.Letters;

            // A character on its own is typed with all of it, pinyin or not.
            if (letters.Length > 0 && written.Count(w => w.Keys != string.Empty) == 1)
                return written.Select(w => w.Keys == string.Empty ? string.Empty : letters).ToArray();

            string withU = letters.Replace('v', 'u');
            var known = syllables.GetAlternateLookup<ReadOnlySpan<char>>();
            var costs = new int?[written.Count + 1, letters.Length + 1];
            var lengths = new int[written.Count, letters.Length + 1];
            costs[written.Count, letters.Length] = 0;

            for (int i = written.Count - 1; i >= 0; i--)
            {
                for (int from = 0; from <= letters.Length; from++)
                {
                    if (written[i].Keys is string keys)
                        weighKeys(i, from, keys);
                    else
                        weighReadings(i, from, written[i].Character);
                }
            }

            if (costs[0, 0] == null)
                return null;

            string[] parts = new string[written.Count];

            for (int i = 0, from = 0; i < parts.Length; from += lengths[i++, from])
                parts[i] = letters.Substring(from, lengths[i, from]);

            return parts;

            void weigh(int i, int from, int length, int cost)
            {
                if (costs[i + 1, from + length] + cost is int total && !(costs[i, from] <= total))
                    (costs[i, from], lengths[i, from]) = (total, length);
            }

            void weighKeys(int i, int from, string keys)
            {
                if (string.CompareOrdinal(letters, from, keys, 0, keys.Length) == 0)
                    weigh(i, from, keys.Length, 0);

                // A number the mapper has spelled out, or a word written another way.
                for (int length = 0; keys.Length > 0 && from + length <= letters.Length; length++)
                    weigh(i, from, length, other_words);
            }

            void weighReadings(int i, int from, char character)
            {
                int crossed = 0;

                for (int length = 1; length <= longest_syllable && from + length <= letters.Length; length++)
                {
                    if (length > 1 && spelling.IsCutAt(from + length - 1))
                        crossed += across_a_mapper_cut;

                    if (known.Contains(withU.AsSpan(from, length)))
                    {
                        bool vowel = letters[from] is 'a' or 'e' or 'o';
                        // The n of yinyue ends yin, though nyue is a way to write nüe.
                        bool likely = vowel == starting_with_a_vowel.Contains(character) && (length == 1 || letters[from + 1] != 'y');
                        weigh(i, from, length, crossed + (likely ? 0 : unlikely));
                    }
                    else if (isShortReading(letters.AsSpan(from, length), character))
                        weigh(i, from, length, crossed + unlikely);
                }

                if (from == letters.Length || !spelling.IsCutAt(from))
                    return;

                // Not pinyin, but the mapper has cut it off from the rest.
                int end = from + 1;
                while (!spelling.IsCutAt(end))
                    end++;

                weigh(i, from, end - from, no_syllable);
            }
        }

        /// <summary>
        /// Everything that types <paramref name="character"/> when the map reads it <paramref name="reading"/>, that reading
        /// first. ü has no key of its own: pinyin input methods take v for it, and ue for üe. A map often has it as a plain u, which
        /// says no more than that, so all of the spellings of nü count for nu too. None of them begins with another.
        /// </summary>
        public static string[] SpellingsOf(string reading, char character)
        {
            if (character is '儿' or '兒' && reading is "er" or "r")
                return new[] { reading, "er", "r" };

            if (reading.Length < 2)
                return new[] { reading };

            string rest = reading[1..];

            return reading[0] switch
            {
                'n' or 'l' when rest is "v" or "u" or "yu" => new[] { reading }.Concat(new[] { "v", "u", "yu" }.Select(s => reading[0] + s)).ToArray(),
                'n' or 'l' when rest is "ve" or "ue" or "yue" => new[] { reading }.Concat(new[] { "ve", "ue", "yue", "u:e" }.Select(s => reading[0] + s)).ToArray(),
                'j' or 'q' or 'x' or 'y' when rest[0] is 'u' or 'v' => new[] { reading, reading[0] + "u" + rest[1..], reading[0] + "v" + rest[1..] },
                _ => new[] { reading },
            };
        }
    }
}
