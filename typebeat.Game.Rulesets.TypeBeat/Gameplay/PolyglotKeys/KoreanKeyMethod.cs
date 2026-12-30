// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// Korean on the plain keyboard: the 2-set layout. A hangul block is already one cell per key (<see cref="PolyglotText.HangulKeys"/>),
    /// so a key only has to become the letter it types.
    ///
    /// <para>Caps Lock counts as Shift, although a Korean input method ignores it: from the character alone the two look the same.</para>
    /// </summary>
    internal sealed class KoreanKeyMethod : PolyglotKeyMethod
    {
        private const string keys = "qwertyuiopasdfghjklzxcvbnm";
        private const string plain = "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ";

        // The rest of the keys type the same with Shift.
        private const string shifted_keys = "QWERTOP";
        private const string shifted = "ㅃㅉㄸㄲㅆㅒㅖ";

        /// <summary>None for a line with a letter of another script (愛): it has no key here.</summary>
        public override PolyglotKeyPlan? PlanFor(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive)
            => line.Cells.Any(c => c.IsTypeable && char.IsLetter(c.Expected) && !char.IsAscii(c.Expected) && !isLetter(c.Expected)) ? null : new Plan(line);

        private static bool isLetter(char c) => c is >= 'ㄱ' and <= 'ㆎ';

        /// <summary>The letter <paramref name="key"/> types, or the character itself when it is no letter key.</summary>
        internal static char LetterOf(char key)
        {
            if (shifted_keys.IndexOf(key) is >= 0 and int tense)
                return shifted[tense];

            return keys.IndexOf(char.ToLowerInvariant(key)) is >= 0 and int index ? plain[index] : key;
        }

        /// <summary>The two letters that make up a compound letter no single key types, or null.</summary>
        private static string? pairOf(char letter) => letter switch
        {
            'ㅘ' => "ㅗㅏ",
            'ㅙ' => "ㅗㅐ",
            'ㅚ' => "ㅗㅣ",
            'ㅝ' => "ㅜㅓ",
            'ㅞ' => "ㅜㅔ",
            'ㅟ' => "ㅜㅣ",
            'ㅢ' => "ㅡㅣ",
            'ㄳ' => "ㄱㅅ",
            'ㄵ' => "ㄴㅈ",
            'ㄶ' => "ㄴㅎ",
            'ㄺ' => "ㄹㄱ",
            'ㄻ' => "ㄹㅁ",
            'ㄼ' => "ㄹㅂ",
            'ㄽ' => "ㄹㅅ",
            'ㄾ' => "ㄹㅌ",
            'ㄿ' => "ㄹㅍ",
            'ㅀ' => "ㄹㅎ",
            'ㅄ' => "ㅂㅅ",
            _ => null,
        };

        private sealed class Plan : PolyglotKeyPlan
        {
            private readonly TypingLine line;

            public Plan(TypingLine line)
            {
                this.line = line;
            }

            public override char Translate(char key, int cell) => isLetter(line.Cells[cell].Expected) ? LetterOf(key) : key;

            public override PolyglotKeyGroup? GroupAt(int cell) => pairOf(line.Cells[cell].Expected) is string pair ? new Pair(cell, pair) : null;
        }

        /// <summary>A compound letter written on its own (ㄳ, ㅄ), which is one cell and two keys. Inside a block its two are cells of their own.</summary>
        private sealed class Pair : PolyglotKeyGroup
        {
            private readonly string pair;

            public Pair(int cell, string pair)
                : base(cell, cell + 1)
            {
                this.pair = pair;
            }

            public override PolyglotKeyMatch Read(string keys)
            {
                string typed = Typed(keys);

                if (typed == pair)
                    return PolyglotKeyMatch.Whole();

                return pair.StartsWith(typed, StringComparison.Ordinal) ? PolyglotKeyMatch.PREFIX : PolyglotKeyMatch.NONE;
            }

            public override IReadOnlyList<(char Letter, int Key)> Unfinished(string keys) => new[] { (LetterOf(keys[0]), 0) };

            public override string Typed(string keys) => string.Concat(Array.ConvertAll(keys.ToCharArray(), LetterOf));
        }
    }
}
