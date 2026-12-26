// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using System.Text;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The text song select's search compares: Latin letters without their accents and every apostrophe straight, so that "beyonce"
    /// finds "Beyoncé" and "don't" finds "Don’t". Runs on every field of every map at every key, so a text with nothing to change is handed back as it is.
    /// </summary>
    internal static class SearchTextFolding
    {
        private const char first_latin = '\u00C0';
        private const char last_latin = '\u1EFF';

        /// <summary>The letter without its accents, for everything from <see cref="first_latin"/> to <see cref="last_latin"/>.</summary>
        private static readonly char[] base_letters = createBaseLetters();

        public static string Fold(string text)
        {
            if (Ascii.IsValid(text))
                return text;

            char[]? folded = null;
            int length = 0;
            bool afterLatinLetter = false;

            foreach (char c in text)
            {
                // An accent written as a character of its own, behind its letter.
                bool dropped = afterLatinLetter && isAccent(c);
                char read = fold(c);

                if (folded == null && (dropped || read != c))
                {
                    folded = new char[text.Length];
                    text.CopyTo(0, folded, 0, length);
                }

                if (dropped)
                    continue;

                if (folded != null)
                    folded[length] = read;

                length++;
                afterLatinLetter = char.IsAsciiLetter(read) || isLatinWithAccents(read);
            }

            return folded == null ? text : new string(folded, 0, length);
        }

        private static char fold(char c)
        {
            if (c is >= first_latin and <= last_latin)
                return base_letters[c - first_latin];

            return c is '\u2018' or '\u2019' ? '\'' : c;
        }

        private static bool isAccent(char c) => c is >= '\u0300' and <= '\u036F';

        private static bool isLatinWithAccents(char c) => c is >= first_latin and <= '\u024F' or >= '\u1E00' and <= last_latin;

        private static char[] createBaseLetters()
        {
            char[] letters = new char[last_latin - first_latin + 1];

            for (int i = 0; i < letters.Length; i++)
            {
                char c = (char)(first_latin + i);
                letters[i] = c;

                if (!isLatinWithAccents(c))
                    continue;

                string decomposed = c.ToString().Normalize(NormalizationForm.FormD);

                if (decomposed.Skip(1).All(isAccent))
                    letters[i] = decomposed[0];
            }

            return letters;
        }
    }
}
