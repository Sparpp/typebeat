// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// Groups utility methods used to handle beatmap metadata.
    /// </summary>
    public static class MetadataUtils
    {
        /// <summary>
        /// Returns <see langword="true"/> if the character <paramref name="c"/> can be used in <see cref="BeatmapMetadata.Artist"/> and <see cref="BeatmapMetadata.Title"/> fields.
        /// Characters not matched by this method can be placed in <see cref="BeatmapMetadata.ArtistUnicode"/> and <see cref="BeatmapMetadata.TitleUnicode"/>.
        /// </summary>
        public static bool IsRomanised(char c) => char.IsAscii(c) && !char.IsControl(c);

        /// <summary>
        /// Returns <see langword="true"/> if the string <paramref name="str"/> can be used in <see cref="BeatmapMetadata.Artist"/> and <see cref="BeatmapMetadata.Title"/> fields.
        /// Strings not matched by this method can be placed in <see cref="BeatmapMetadata.ArtistUnicode"/> and <see cref="BeatmapMetadata.TitleUnicode"/>.
        /// </summary>
        public static bool IsRomanised(string? str) => string.IsNullOrEmpty(str) || str.All(IsRomanised);

        /// <summary>
        /// Writes <paramref name="str"/> for the <see cref="BeatmapMetadata.Artist"/> and <see cref="BeatmapMetadata.Title"/> fields:
        /// accents are dropped ("Beyonce") and typographic marks become the keyboard's. A name in another script has no such spelling
        /// and is returned whole, since a name with letters missing is worse than one that is not romanised.
        /// </summary>
        public static string Romanise(string? str)
        {
            if (string.IsNullOrEmpty(str) || IsRomanised(str))
                return str ?? string.Empty;

            var stringBuilder = new StringBuilder(str.Length);

            try
            {
                foreach (char c in string.Concat(str.Select(romanisedMark)).Normalize(NormalizationForm.FormKD))
                {
                    if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                        stringBuilder.Append(c);
                }
            }
            catch (ArgumentException)
            {
                // Half a surrogate pair cannot be normalised.
                return str;
            }

            string romanised = stringBuilder.ToString().Trim();
            return romanised.Length > 0 && IsRomanised(romanised) ? romanised : str;
        }

        /// <summary>The letters and marks that are not an ASCII one with an accent.</summary>
        private static string romanisedMark(char c) => c switch
        {
            '\u2018' or '\u2019' or '\u201B' or '\u2032' or '\u00B4' => "'",
            '\u201C' or '\u201D' or '\u201E' or '\u2033' => "\"",
            >= '\u2010' and <= '\u2015' => "-",
            'ß' => "ss",
            'æ' => "ae",
            'Æ' => "Ae",
            'œ' => "oe",
            'Œ' => "Oe",
            'ø' => "o",
            'Ø' => "O",
            'ł' => "l",
            'Ł' => "L",
            'đ' or 'ð' => "d",
            'Đ' or 'Ð' => "D",
            'þ' => "th",
            'Þ' => "Th",
            'ı' => "i",
            _ => c.ToString(),
        };
    }
}
