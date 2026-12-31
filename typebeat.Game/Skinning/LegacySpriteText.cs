// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Sprites;
using osu.Framework.IO.Stores;
using osu.Framework.Text;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;

namespace typebeat.Game.Skinning
{
    public sealed partial class LegacySpriteText : OsuSpriteText
    {
        /// <summary>
        /// The Private Use Area character for internally representing the "pp" suffix for performance counters.
        /// </summary>
        public const char PP_SUFFIX_CHAR = '\uebd9';

        public Vector2? MaxSizePerGlyph { get; init; }
        public bool FixedWidth { get; init; }

        private readonly LegacyFont font;

        private LegacyGlyphStore glyphStore = null!;

        protected override char FixedWidthReferenceCharacter => '5';

        protected override char[] FixedWidthExcludeCharacters => new[] { ',', '.', '%', 'x', PP_SUFFIX_CHAR };

        // ReSharper disable once UnusedMember.Global
        // being unused is the point here
        public new FontUsage Font
        {
            get => base.Font;
            set => throw new InvalidOperationException(@"Attempting to use this setter will not work correctly. "
                                                       + $@"Use specific init-only properties exposed by {nameof(LegacySpriteText)} instead.");
        }

        public LegacySpriteText(LegacyFont font)
        {
            this.font = font;

            Shadow = false;
            UseFullGlyphHeight = false;
        }

        [BackgroundDependencyLoader]
        private void load(ISkinSource skin, FontStore fonts)
        {
            string fontPrefix = skin.GetFontPrefix(font);
            base.Font = new FontUsage(fontPrefix, 1, fixedWidth: FixedWidth);
            Spacing = new Vector2(-skin.GetFontOverlap(font), 0);

            glyphStore = new LegacyGlyphStore(fontPrefix, skin, fonts, MaxSizePerGlyph);

            // cache common lookups ahead of time.
            foreach (char c in FixedWidthExcludeCharacters)
                glyphStore.Get(fontPrefix, c);
            for (int i = 0; i < 10; i++)
                glyphStore.Get(fontPrefix, (char)('0' + i));
        }

        protected override TextBuilder CreateTextBuilder(ITexturedGlyphLookupStore store) => base.CreateTextBuilder(glyphStore);

        private class LegacyGlyphStore : ITexturedGlyphLookupStore
        {
            /// <summary>
            /// The height given to a character of the game's font standing in for a missing picture, close to that of usual skin digits.
            /// </summary>
            private const float fallback_height = 60;

            private readonly ISkin skin;
            private readonly FontStore fonts;
            private readonly Vector2? maxSize;

            private readonly string fontName;

            private readonly Dictionary<char, ITexturedCharacterGlyph?> cache = new Dictionary<char, ITexturedCharacterGlyph?>();

            public LegacyGlyphStore(string fontName, ISkin skin, FontStore fonts, Vector2? maxSize)
            {
                this.fontName = fontName;
                this.skin = skin;
                this.fonts = fonts;
                this.maxSize = maxSize;
            }

            public ITexturedCharacterGlyph? Get(string? fontName, char character)
            {
                // We only service one font.
                if (fontName != this.fontName)
                    return null;

                if (cache.TryGetValue(character, out var cached))
                    return cached;

                string lookup = getLookupName(character);

                var texture = skin.GetTexture($"{fontName}-{lookup}");

                TexturedCharacterGlyph? glyph = null;

                if (texture != null)
                {
                    if (maxSize != null)
                        texture = texture.WithMaximumSize(maxSize.Value);

                    glyph = new TexturedCharacterGlyph(new CharacterGlyph(character, 0, 0, texture.Width, 0, null), texture, 1f / texture.ScaleAdjust);
                }
                else
                    glyph = getFallbackGlyph(character);

                cache[character] = glyph;
                return glyph;
            }

            /// <summary>
            /// The game's own font for a digit or sign no skin in use has a picture of, so that counters never show nothing.
            /// </summary>
            private TexturedCharacterGlyph? getFallbackGlyph(char character)
            {
                if (!char.IsAsciiDigit(character) && !@",.%x".Contains(character))
                    return null;

                var glyph = fonts.Get(OsuFont.Default.With(weight: FontWeight.SemiBold).FontName, character);

                if (glyph == null || glyph.Texture.Width == 0)
                    return null;

                float height = Math.Min(fallback_height, maxSize?.Y ?? fallback_height);
                float scale = height * glyph.Width / glyph.Texture.Width;

                return new TexturedCharacterGlyph(new CharacterGlyph(character,
                    glyph.XOffset * height / scale, glyph.YOffset * height / scale, glyph.XAdvance * height / scale, 0, null), glyph.Texture, scale);
            }

            private static string getLookupName(char character)
            {
                switch (character)
                {
                    case ',':
                        return "comma";

                    case '.':
                        return "dot";

                    case '%':
                        return "percent";

                    case PP_SUFFIX_CHAR:
                        return "pp";

                    default:
                        return character.ToString();
                }
            }

            public Task<ITexturedCharacterGlyph?> GetAsync(string fontName, char character) => Task.Run(() => Get(fontName, character));
        }
    }
}
