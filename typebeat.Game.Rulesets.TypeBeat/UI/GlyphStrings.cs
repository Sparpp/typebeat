// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// Shared one-character strings for the glyphs a lyric cell is painted with.
    ///
    /// <para>A cell's <c>Text</c> is a string, and <c>char.ToString()</c> allocates a fresh one on
    /// every call. The gameplay stage repaints every visible cell every frame, and a word gap or a
    /// shimmering freestyle slot writes its glyph on each repaint, so the same handful of
    /// characters were being allocated again and again for text that had not changed. The table
    /// covers Latin-1 (every space, dot, typo and shimmer glyph, plus accented Latin), is built once
    /// and never grows; anything outside it falls back to a normal allocation.</para>
    /// </summary>
    public static class GlyphStrings
    {
        private const int table_size = 256;

        private static readonly string[] table = createTable();

        /// <summary>The string holding just <paramref name="c"/>; the same instance on every call for Latin-1.</summary>
        public static string For(char c) => c < table_size ? table[c] : c.ToString();

        private static string[] createTable()
        {
            string[] strings = new string[table_size];

            for (int i = 0; i < table_size; i++)
                strings[i] = ((char)i).ToString();

            return strings;
        }
    }
}
