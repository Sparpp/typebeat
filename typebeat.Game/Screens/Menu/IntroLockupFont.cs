// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using SixLabors.Fonts;
using SixLabors.Fonts.Unicode;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The typeface of the intro's lyrics: Rajdhani SemiBold, bundled with the game (Resources/Fonts, under the SIL Open Font
    /// License beside it). It measures letters for <see cref="IntroLockup"/> and draws each placed letter at the size it
    /// lands on screen, since the game's own fonts are small bitmaps that would blur at this scale.
    /// </summary>
    /// <remarks>
    /// Not safe to use from two threads at once: one intro makes one of these, on the thread it loads on.
    /// </remarks>
    public sealed class IntroLockupFont
    {
        private const string resource_name = "Rajdhani-SemiBold.ttf";

        /// <summary>
        /// The size a letter's ink is sampled at for <see cref="IntroLockup.Glyph.Mask"/>, as a share of
        /// <see cref="IntroLockup.METRIC_EM"/>: a 72 pixel em.
        /// </summary>
        private const float mask_scale = 0.36f;

        /// <summary>
        /// Clear pixels round a drawn letter, so its smoothed edge is not cut off.
        /// </summary>
        private const int padding = 1;

        private readonly TextOptions options;
        private readonly Font font;
        private readonly Dictionary<char, (IntroLockup.Glyph Glyph, IPathCollection Paths)?> glyphs = new Dictionary<char, (IntroLockup.Glyph, IPathCollection)?>();

        private IntroLockupFont(Font font)
        {
            this.font = font;
            options = new TextOptions(font);
        }

        /// <summary>
        /// Reads the bundled font. Null if it is missing or cannot be read.
        /// </summary>
        public static IntroLockupFont? Load()
        {
            var assembly = typeof(IntroLockupFont).Assembly;
            string? name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(resource_name, StringComparison.OrdinalIgnoreCase));

            if (name == null)
                return null;

            using var stream = assembly.GetManifestResourceStream(name);

            if (stream == null)
                return null;

            var family = new FontCollection().Add(stream, CultureInfo.InvariantCulture);
            return new IntroLockupFont(family.CreateFont(IntroLockup.METRIC_EM, family.GetAvailableStyles().First()));
        }

        /// <summary>
        /// A character's shape, or null if the font has nothing to draw for it.
        /// </summary>
        public IntroLockup.Glyph? Glyph(char character) => find(character)?.Glyph;

        private (IntroLockup.Glyph Glyph, IPathCollection Paths)? find(char character)
        {
            if (glyphs.TryGetValue(character, out var known))
                return known;

            return glyphs[character] = measure(character);
        }

        private (IntroLockup.Glyph, IPathCollection)? measure(char character)
        {
            // A lone half of a character outside the basic plane is nothing SixLabors can look up.
            if (char.IsSurrogate(character))
                return null;

            // An unmapped character comes back as the font's "missing" box (glyph 0), which is not worth drawing.
            if (!font.TryGetGlyphs(new CodePoint(character), out var found) || found.Count == 0 || found[0].GlyphMetrics.GlyphId == 0)
                return null;

            string text = character.ToString();
            var paths = TextBuilder.GenerateGlyphs(text, options);
            var ink = paths.Bounds;

            if (ink.Width <= 1 || ink.Height <= 1)
                return null;

            int width = Math.Max(1, (int)MathF.Ceiling(ink.Width * mask_scale)), height = Math.Max(1, (int)MathF.Ceiling(ink.Height * mask_scale));
            bool[] mask = new bool[width * height];

            using (var image = new Image<Rgba32>(width, height))
            {
                var placed = paths.Transform(Matrix3x2.CreateTranslation(-ink.Left, -ink.Top) * Matrix3x2.CreateScale(mask_scale));
                image.Mutate(c => c.Fill(Color.White, placed));

                image.ProcessPixelRows(rows =>
                {
                    for (int y = 0; y < rows.Height; y++)
                    {
                        var row = rows.GetRowSpan(y);

                        for (int x = 0; x < row.Length; x++)
                            mask[y * width + x] = row[x].A > 100;
                    }
                });
            }

            float advance = TextMeasurer.MeasureAdvance(text, options).Width;
            return (new IntroLockup.Glyph(character, advance, ink.Left, ink.Top, ink.Right, ink.Bottom, width, height, mask), paths);
        }

        /// <summary>
        /// Draws a placed letter, white on clear, stretched as the layout has it.
        /// </summary>
        /// <param name="letter">The letter, from <see cref="IntroLockup.Layout"/> with this font's glyphs.</param>
        /// <param name="pixelsPerUnit">How many pixels one stage unit is on screen.</param>
        /// <param name="x">Where the picture's left edge goes on the stage.</param>
        /// <param name="y">Where its top edge goes.</param>
        /// <param name="width">How wide it is on the stage.</param>
        /// <param name="height">How high it is on the stage.</param>
        public Image<Rgba32> Draw(IntroLockup.Letter letter, float pixelsPerUnit, out float x, out float y, out float width, out float height)
        {
            var known = find(letter.Glyph.Character) ?? throw new ArgumentException("The letter is not from this font.", nameof(letter));
            var ink = known.Paths.Bounds;

            float inkWidth = (letter.X1 - letter.X0) * pixelsPerUnit, inkHeight = (letter.Y1 - letter.Y0) * pixelsPerUnit;
            var image = new Image<Rgba32>((int)MathF.Ceiling(inkWidth) + padding * 2, (int)MathF.Ceiling(inkHeight) + padding * 2);

            var placed = known.Paths.Transform(Matrix3x2.CreateTranslation(-ink.Left, -ink.Top)
                                               * Matrix3x2.CreateScale(inkWidth / ink.Width, inkHeight / ink.Height)
                                               * Matrix3x2.CreateTranslation(padding, padding));
            image.Mutate(c => c.Fill(Color.White, placed));

            x = letter.X0 - padding / pixelsPerUnit;
            y = letter.Y0 - padding / pixelsPerUnit;
            width = image.Width / pixelsPerUnit;
            height = image.Height / pixelsPerUnit;
            return image;
        }
    }
}
