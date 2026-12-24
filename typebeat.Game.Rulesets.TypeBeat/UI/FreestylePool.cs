// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.IO.Stores;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// The shimmer glyphs for an editor label: every candidate in the fixed-width readout font, and in a lyric font of
    /// the player's the largest group sharing an advance there, so a new glyph never moves the text after it.
    /// </summary>
    internal sealed class FreestylePool
    {
        private string? measuredFamily;
        private char[]? measured;

        /// <param name="fonts">The game's fonts; null when there are none to measure.</param>
        /// <param name="family">The label's lyric family, or null for the fixed-width font.</param>
        public char[] For(FontStore? fonts, string? family)
        {
            if (fonts == null || string.IsNullOrEmpty(family))
                return FreestyleGlyphs.FIXED_WIDTH_POOL;

            if (measured == null || measuredFamily != family)
            {
                string fontName = TypeBeatStyle.Lyric(1, family).FontName;

                // SpriteText's lookup order: the font's own glyph, then the default font.
                measured = FreestyleGlyphs.BuildPool(c => (fonts.Get(fontName, c) ?? fonts.Get(null, c))?.XAdvance);
                measuredFamily = family;
            }

            return measured;
        }
    }
}
