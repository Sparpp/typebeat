// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.
using System;
using System.Collections.Generic;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay
{
    internal static class JapaneseCharacterReadings
    {
        // Written small because they belong to the kana before them (きょ, ふぁ, くゎ).
        private const string small_kana = "ぁぃぅぇぉゃゅょゎ";

        private static readonly JapaneseTextCache<(string Surface, string Reading, bool LegacySyllables), string[]> readings = new JapaneseTextCache<(string, string, bool), string[]>(2048);

        /// <summary>
        /// The part of <paramref name="reading"/> each character of <paramref name="surface"/> is read as, or nothing when
        /// it cannot be divided over them. A syllable stays with one character: 今日 is きょ and う, as "kyou" cannot type
        /// き and then ょう.
        /// </summary>
        /// <param name="surface">The characters.</param>
        /// <param name="reading">Their reading together, in hiragana.</param>
        /// <param name="legacySyllables">Divide inside a syllable as well, the way recordings without
        /// <see cref="Replays.TypeBeatReplayFrame.JapaneseWholeSyllables"/> were played.</param>
        internal static string[] Split(string surface, string reading, bool legacySyllables = false)
            => readings.GetOrAdd((surface, reading, legacySyllables), static key => split(key.Surface, key.Reading, key.LegacySyllables));

        /// <summary>Whether <paramref name="kana"/> belongs to the syllable of the kana before it.</summary>
        internal static bool IsSmall(char kana) => small_kana.Contains(kana);

        private static string[] split(string surface, string reading, bool legacySyllables)
        {
            var memo = new Dictionary<(int, int), (double Cost, string[] Parts)>();
            return solve(0, 0).Parts;

            (double Cost, string[] Parts) solve(int character, int kana)
            {
                if (character == surface.Length)
                    return (kana == reading.Length ? 0 : double.PositiveInfinity, Array.Empty<string>());
                if (memo.TryGetValue((character, kana), out var cached))
                    return cached;
                var best = (Cost: double.PositiveInfinity, Parts: Array.Empty<string>());
                int remaining = surface.Length - character;
                // A small kana written in the lyric is a character of its own (the ゃ of じゃない).
                if (!legacySyllables && character > 0 && kana < reading.Length && IsSmall(reading[kana])
                    && (char.IsSurrogate(surface[character]) || JapaneseRomaji.Hiragana(surface[character].ToString())[0] != reading[kana]))
                    return best;
                for (int length = 1; length <= reading.Length - kana - remaining + 1; length++)
                {
                    string part = reading.Substring(kana, length);
                    var tail = solve(character + 1, kana + length);
                    if (double.IsPositiveInfinity(tail.Cost))
                        continue;
                    bool known = OriginalLyricAlignment.Matches(surface[character].ToString(), Romaniser.Romanise(part, "japanese").Text, "japanese");
                    // Irregular compound readings still retain their contextual pronunciation.
                    // Choose balanced kana spans only where individual readings cannot resolve it.
                    double cost = tail.Cost + (known ? 0 : 100) + Math.Abs(length - reading.Length / (double)surface.Length);
                    if (cost < best.Cost)
                    {
                        var parts = new string[tail.Parts.Length + 1];
                        parts[0] = part;
                        Array.Copy(tail.Parts, 0, parts, 1, tail.Parts.Length);
                        best = (cost, parts);
                    }
                }
                memo[(character, kana)] = best;
                return best;
            }
        }
    }
}
