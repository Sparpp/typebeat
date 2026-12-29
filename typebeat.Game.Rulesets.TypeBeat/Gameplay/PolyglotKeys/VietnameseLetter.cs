// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>The marks of the Vietnamese letters. A letter has at most one of the first four and one tone.</summary>
    [Flags]
    internal enum VietnameseMarks
    {
        None = 0,
        Circumflex = 1,
        Breve = 1 << 1,
        Horn = 1 << 2,
        Stroke = 1 << 3,
        Grave = 1 << 4,
        Acute = 1 << 5,
        Hook = 1 << 6,
        Tilde = 1 << 7,
        Dot = 1 << 8,
        Tones = Grave | Acute | Hook | Tilde | Dot,
    }

    /// <summary>A letter taken apart into the plain letter and its marks: ế is e with a circumflex and an acute.</summary>
    internal readonly record struct VietnameseLetter(char Base, VietnameseMarks Marks)
    {
        /// <summary>Six forms of each vowel: without a tone, then the tones in the order of <see cref="VietnameseMarks"/>.</summary>
        private const string vowels = "aàáảãạăằắẳẵặâầấẩẫậeèéẻẽẹêềếểễệiìíỉĩịoòóỏõọôồốổỗộơờớởỡợuùúủũụưừứửữựyỳýỷỹỵ";

        private const int forms = 6;

        /// <summary>The plain letter and the first mark of each vowel, in the same order.</summary>
        private const string bases = "aaaeeiooouuy";

        /// <inheritdoc cref="bases"/>
        private static readonly VietnameseMarks[] shapes =
        {
            VietnameseMarks.None, VietnameseMarks.Breve, VietnameseMarks.Circumflex,
            VietnameseMarks.None, VietnameseMarks.Circumflex,
            VietnameseMarks.None,
            VietnameseMarks.None, VietnameseMarks.Circumflex, VietnameseMarks.Horn,
            VietnameseMarks.None, VietnameseMarks.Horn,
            VietnameseMarks.None,
        };

        public bool IsVowel => "aeiouy".Contains(char.ToLowerInvariant(Base));

        /// <summary>Takes <paramref name="c"/> apart. A character that is not a Vietnamese letter is its own base.</summary>
        public static VietnameseLetter Of(char c)
        {
            char lower = char.ToLowerInvariant(c);
            int index = vowels.IndexOf(lower);

            if (index < 0 && lower != 'đ')
                return new VietnameseLetter(c, VietnameseMarks.None);

            var (letter, marks) = index < 0 ? ('d', VietnameseMarks.Stroke) : (bases[index / forms], shapes[index / forms]);

            if (index % forms > 0)
                marks |= (VietnameseMarks)((int)VietnameseMarks.Grave << (index % forms - 1));

            return new VietnameseLetter(c == lower ? letter : char.ToUpperInvariant(letter), marks);
        }

        /// <summary>The one character it is written as.</summary>
        public char Compose()
        {
            char lower = char.ToLowerInvariant(Base);
            char composed = Base;

            if (Marks == VietnameseMarks.Stroke)
                composed = 'đ';
            else if (Marks != VietnameseMarks.None)
            {
                foreach (char vowel in vowels)
                {
                    if (Of(vowel) == new VietnameseLetter(lower, Marks))
                        composed = vowel;
                }
            }

            return Base == lower ? composed : char.ToUpperInvariant(composed);
        }

        /// <summary>
        /// The marks <paramref name="key"/> puts on <paramref name="letter"/>, in Telex and in VNI. The w is two of them, but
        /// no letter can have both. Some keyboard layouts type a tone as a character of its own.
        /// </summary>
        public static VietnameseMarks TypedBy(char key, char letter)
        {
            key = char.ToLowerInvariant(key);

            switch (key)
            {
                case 'a' or 'e' or 'o':
                    return key == char.ToLowerInvariant(letter) ? VietnameseMarks.Circumflex : VietnameseMarks.None;

                case '6':
                    return VietnameseMarks.Circumflex;

                case 'w':
                    return VietnameseMarks.Horn | VietnameseMarks.Breve;

                case '7':
                    return VietnameseMarks.Horn;

                case '8':
                    return VietnameseMarks.Breve;

                case 'd' or '9':
                    return VietnameseMarks.Stroke;

                case 'f' or '2' or '\u0300':
                    return VietnameseMarks.Grave;

                case 's' or '1' or '\u0301':
                    return VietnameseMarks.Acute;

                case 'r' or '3' or '\u0309':
                    return VietnameseMarks.Hook;

                case 'x' or '4' or '\u0303':
                    return VietnameseMarks.Tilde;

                case 'j' or '5' or '\u0323':
                    return VietnameseMarks.Dot;

                default:
                    return VietnameseMarks.None;
            }
        }
    }
}
