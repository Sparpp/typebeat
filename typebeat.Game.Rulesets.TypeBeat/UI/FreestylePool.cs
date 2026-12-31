// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using osu.Framework.IO.Stores;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// The shimmer glyphs for an editor label: every candidate in the fixed-width readout font, and in a lyric font of
    /// the player's the largest group sharing an advance there, so a new glyph never moves the text after it.
    /// </summary>
    internal sealed class FreestylePool
    {
        private static readonly ConditionalWeakTable<FontStore, Dictionary<string, char[]>> by_font = new ConditionalWeakTable<FontStore, Dictionary<string, char[]>>();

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
                measured = measure(fonts, TypeBeatStyle.Lyric(1, family).FontName);
                measuredFamily = family;
            }

            return measured;
        }

        /// <summary>
        /// The largest group sharing an advance in the font named <paramref name="fontName"/>, measured once.
        /// </summary>
        public static char[] ForFont(FontStore? fonts, string fontName)
        {
            if (fonts == null)
                return FreestyleGlyphs.FIXED_WIDTH_POOL;

            var pools = by_font.GetOrCreateValue(fonts);

            lock (pools)
            {
                if (!pools.TryGetValue(fontName, out char[]? pool))
                    pools[fontName] = pool = measure(fonts, fontName);

                return pool;
            }
        }

        // On its own: what a lambda captures is created when its method begins, and the one above is called for every word on every frame.
        // SpriteText's lookup order: the font's own glyph, then the default font.
        private static char[] measure(FontStore fonts, string fontName)
            => FreestyleGlyphs.BuildPool(c => (fonts.Get(fontName, c) ?? fonts.Get(null, c))?.XAdvance);
    }
}
