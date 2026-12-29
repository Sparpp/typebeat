// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ToolGood.Words;
using System.IO;
using System.Linq;
using System.Text;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Import
{
    /// <summary>
    /// One Mandarin reading pass per source line. Match across individual timestamped characters,
    /// but never across punctuation or line breaks. No dictionary lookup during gameplay.
    /// </summary>
    internal sealed class ChineseImport
    {
        private static readonly Lazy<DictionaryData> dictionary = new Lazy<DictionaryData>(() => new DictionaryData());

        private sealed class DictionaryData
        {
            public readonly Dictionary<string, string[]> Readings = new Dictionary<string, string[]>(StringComparer.Ordinal);
            public readonly int MaxLength;

            public DictionaryData()
            {
                const string name = "typebeat.Game.Rulesets.TypeBeat.Resources.mandarin.readings.txt";
                using var reader = new StreamReader(typeof(ChineseImport).Assembly.GetManifestResourceStream(name)
                                                    ?? throw new FileNotFoundException(name));

                while (reader.ReadLine() is string line)
                {
                    string[] fields = line.Split(' ');
                    Readings.Add(fields[0], fields[1..]);
                    MaxLength = Math.Max(MaxLength, fields[0].Length);
                }
            }
        }

        private static bool enabled(string? language) => language?.Trim().ToLowerInvariant() is
            "chinese" or "zh" or "zh-cn" or "zh-tw" or "zh-hans" or "zh-hant";

        private static bool han(Rune rune) => rune.Value is 0x3007 or >= 0x3400 and <= 0x4dbf
            or >= 0x4e00 and <= 0x9fff or >= 0xf900 and <= 0xfaff or >= 0x20000 and <= 0x2fa1f
            or >= 0x30000 and <= 0x3347f;

        internal static bool IsSyllable(string? original, string? language)
            => enabled(language) && original != null && original.EnumerateRunes().Count(han) == 1;

        // Every part is an exact slice of the input. Timed importers use its UTF-16 length.
        internal static IReadOnlyList<string> Words(string run, string? language)
        {
            if (!enabled(language) || !run.EnumerateRunes().Any(han))
                return JapaneseImport.Words(run, language);

            var parts = new List<string>();
            int start = 0;
            int at = 0;
            bool haveText = false;
            bool previousHan = false;

            foreach (Rune rune in run.EnumerateRunes())
            {
                bool ideograph = han(rune);
                bool text = ideograph || Rune.IsLetterOrDigit(rune);
                bool opening = rune.IsBmp && (Romaniser.MARKS_OPENING.Contains((char)rune.Value) || "([{“".Contains((char)rune.Value));

                if (haveText && (opening || (text && (previousHan || ideograph))))
                {
                    parts.Add(run[start..at]);
                    start = at;
                    haveText = false;
                }

                if (text)
                {
                    haveText = true;
                    previousHan = ideograph;
                }

                at += rune.Utf16SequenceLength;
            }

            if (!haveText && parts.Count > 0)
                parts[^1] += run[start..];
            else
                parts.Add(run[start..]);

            return parts;
        }

        private readonly Queue<string?> syllables = new Queue<string?>();

        private ChineseImport(string line)
        {
            var run = new StringBuilder();
            foreach (var rune in line.EnumerateRunes())
            {
                if (han(rune))
                    run.Append(rune.ToString());
                else
                    flush();
            }
            flush();

            void flush()
            {
                if (run.Length == 0)
                    return;

                // Convert a lookup copy only. The editor retains the exact source and its timestamps.
                string original = run.ToString();
                run.Clear();
                string simplified = WordsHelper.ToSimplifiedChinese(original, 0);
                string[] readings = WordsHelper.GetPinyinList(simplified, false);
                int count = original.EnumerateRunes().Count();

                if (readings.Length != count || simplified.EnumerateRunes().Count() != count)
                {
                    // Never let a length-changing conversion shift later syllables.
                    foreach (var rune in original.EnumerateRunes())
                        syllables.Enqueue(normalise(WordsHelper.GetPinyin(rune.ToString(), false)));
                    return;
                }

                int i = 0;
                for (int offset = 0; offset < simplified.Length; i++)
                {
                    var rest = simplified.AsSpan(offset);
                    string reading = readings[i];
                    if (rest.StartsWith("看着", StringComparison.Ordinal) || rest.StartsWith("看著", StringComparison.Ordinal))
                        readings[i + 1] = "zhe";
                    if (rest.StartsWith("行长", StringComparison.Ordinal))
                    {
                        reading = "hang";
                        readings[i + 1] = "zhang";
                    }
                    if (rest.StartsWith("音乐", StringComparison.Ordinal))
                        readings[i + 1] = "yue";
                    if (rest[0] == '〇')
                        reading = "ling";
                    if (rest[0] == '谁')
                        reading = "shei";
                    if (simplified == "行")
                        reading = "xing";

                    syllables.Enqueue(normalise(reading));
                    offset += Rune.GetRuneAt(simplified, offset).Utf16SequenceLength;
                }
            }
        }

        private static string? normalise(string? value)
            => !string.IsNullOrEmpty(value) && value.All(char.IsAsciiLetter) ? value.ToLowerInvariant() : null;

            var data = dictionary.Value;
            var lookup = data.Readings.GetAlternateLookup<ReadOnlySpan<char>>();

            for (int i = 0; i < line.Length;)
            {
                if (!Rune.TryGetRuneAt(line, i, out Rune rune))
                {
                    i++;
                    continue;
                }

                if (!han(rune))
                {
                    i += rune.Utf16SequenceLength;
                    continue;
                }

                int length = Math.Min(data.MaxLength, line.Length - i);
                string[]? match = null;
                while (length >= rune.Utf16SequenceLength && !lookup.TryGetValue(line.AsSpan(i, length), out match))
                    length--;

                if (match == null)
                {
                    syllables.Enqueue(null);
                    i += rune.Utf16SequenceLength;
                    continue;
                }

                foreach (string reading in match)
                    syllables.Enqueue(reading);

                i += length;
            }
        }

        internal static ChineseImport? ForLine(string? language, IEnumerable<string> tokens)
        {
            if (!enabled(language))
                return null;

            string line = string.Concat(tokens);
            return line.EnumerateRunes().Any(han) ? new ChineseImport(line) : null;
        }

        // Call once per piece, in source order. Keep the actual source on the word for editor corrections.
        internal static LyricOriginals.RomanisedWord Read(ChineseImport? line, string source, string? next, string? language, bool keepMarkers = false)
        {
            if (line == null || !source.EnumerateRunes().Any(han))
                return JapaneseImport.Romanise(source, next, language, keepMarkers);

            var text = new StringBuilder();
            bool missing = false;
            foreach (Rune rune in source.EnumerateRunes())
            {
                if (!han(rune))
                    text.Append(rune.ToString());
                else if (line.syllables.Dequeue() is string reading)
                    text.Append(reading);
                else
                    missing = true;
            }

            var word = LyricOriginals.RomaniseWord(text.ToString(), language, keepMarkers);
            bool flagged = missing || word.Flagged;
            return new LyricOriginals.RomanisedWord(source, flagged ? string.Empty : word.Text, flagged, null, null);
        }
    }
}
