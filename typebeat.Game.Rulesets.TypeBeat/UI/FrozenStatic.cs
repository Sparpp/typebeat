// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Runtime.CompilerServices;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp.PixelFormats;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// The still placeholder an open FREESTYLE cell shows instead of the <see cref="FreestyleGlyphs"/>
    /// shimmer when <see cref="Configuration.TypeBeatRulesetSetting.AnimatedFreestyle"/> is off: a patch
    /// of frozen TV static, white pixels of varying opacity that the cell tints with its freestyle colour.
    ///
    /// <para>One small noise image per renderer, drawn with nearest filtering so the pixels stay crisp
    /// at any lyric size. Each cell shows its own fixed window of it, picked by its position in the line,
    /// so neighbouring cells differ and a cell looks the same every time the line is shown. Pure and
    /// deterministic like the shimmer: nothing here depends on time or a random source.</para>
    /// </summary>
    public static class FrozenStatic
    {
        /// <summary>The side of the shared noise image, in pixels.</summary>
        public const int IMAGE_SIZE = 64;

        /// <summary>A patch's width in noise pixels.</summary>
        public const int PATCH_WIDTH = 10;

        /// <summary>A patch's height in noise pixels; the patch is drawn at this aspect so its pixels stay square.</summary>
        public const int PATCH_HEIGHT = 14;

        private static readonly ConditionalWeakTable<IRenderer, Texture> textures = new ConditionalWeakTable<IRenderer, Texture>();

        /// <summary>The patch for the freestyle cell at <paramref name="position"/> (a cell index in its line).</summary>
        public static Texture PatchFor(IRenderer renderer, int position)
        {
            var (x, y) = PatchOrigin(position);
            return textures.GetValue(renderer, create).Crop(new RectangleF(x, y, PATCH_WIDTH, PATCH_HEIGHT));
        }

        /// <summary>The top-left pixel of the window the cell at <paramref name="position"/> shows.</summary>
        public static (int X, int Y) PatchOrigin(int position)
        {
            uint h = hash((uint)position, 0x9E3779B9u);
            return ((int)(h % (IMAGE_SIZE - PATCH_WIDTH + 1)), (int)((h >> 16) % (IMAGE_SIZE - PATCH_HEIGHT + 1)));
        }

        /// <summary>
        /// The opacity of noise pixel (<paramref name="x"/>, <paramref name="y"/>): a little over half the
        /// pixels are lit, at 13% to 77%, the rest are clear.
        /// </summary>
        public static float Alpha(int x, int y)
        {
            float v = hash((uint)x, (uint)y + 1u) / (float)uint.MaxValue;
            return v > 0.42f ? (v - 0.3f) * 1.1f : 0f;
        }

        private static Texture create(IRenderer renderer)
        {
            var image = new SixLabors.ImageSharp.Image<Rgba32>(IMAGE_SIZE, IMAGE_SIZE);

            for (int y = 0; y < IMAGE_SIZE; y++)
            {
                for (int x = 0; x < IMAGE_SIZE; x++)
                    image[x, y] = new Rgba32(255, 255, 255, (byte)(Alpha(x, y) * 255));
            }

            var texture = renderer.CreateTexture(IMAGE_SIZE, IMAGE_SIZE, filteringMode: TextureFilteringMode.Nearest);
            texture.SetData(new TextureUpload(image));
            return texture;
        }

        // The same 32-bit finaliser shape as FreestyleGlyphs.Glyph.
        private static uint hash(uint a, uint b)
        {
            unchecked
            {
                uint h = a * 2654435761u ^ b * 2246822519u;
                h ^= h >> 15;
                h *= 2654435761u;
                h ^= h >> 13;
                h *= 3266489917u;
                h ^= h >> 16;
                return h;
            }
        }
    }
}
