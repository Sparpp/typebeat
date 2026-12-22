// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.IO;
using System.Reflection;
using System.Threading;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Memory;

namespace typebeat.Game.Graphics
{
    /// <summary>
    /// Narrows what ImageSharp will decode for the whole process. osu-framework loads every texture
    /// (beatmap backgrounds, storyboards, skins, online covers) with stb_image first, and what that
    /// cannot read with ImageSharp, under options of its own. Both pick the decoder from the file's first bytes,
    /// not its name. So a downloaded beatmap's "bg.jpg" can really be a BMP. Load an image that someone else made
    /// through <see cref="TextureUpload"/>: <c>Image.Load</c> uses <see cref="SixLabors.ImageSharp.Configuration.Default"/>, where only TIFF is off.
    ///
    /// <para>ImageSharp 3.1.11 (the version osu-framework pins) has a BigTIFF decoder that a crafted file
    /// can keep in an endless loop (GHSA-wmxv-xphr-5c9g, fixed in 3.2.0). No beatmap or skin needs TIFF,
    /// so it is switched off: a refused image is treated like any unreadable one and not shown.</para>
    /// </summary>
    public static class ImageDecodingGuard
    {
        private static readonly object apply_lock = new object();

        private static bool applied;

        /// <summary>Switches off what no image the game loads needs. Safe to call more than once.</summary>
        public static void Apply()
        {
            lock (apply_lock)
            {
                if (applied)
                    return;

                var refuse = new RefusingDecoder();

                SixLabors.ImageSharp.Configuration.Default.ImageFormatsManager.SetDecoder(TiffFormat.Instance, refuse);

                // A crafted PNG's text chunk keeps ImageSharp 3.1.11 in an endless loop or makes it allocate 2 GB
                // (GHSA-44ch-5xxf-8g8f, fixed in 3.2.1). The advisory's workaround is to skip metadata, which no
                // texture needs, but the framework keeps its decoder options to itself. The test fails if they move.
                if (typeof(TextureUpload).GetField("DECODER_OPTIONS", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is DecoderOptions options)
                {
                    typeof(DecoderOptions).GetProperty(nameof(DecoderOptions.SkipMetadata))!.SetValue(options, true);

                    // A BMP says how large its palette is, and 3.1.11 allocates that unchecked, up to 2 GB
                    // (GHSA-728h-j83x-rx28, fixed in 3.2.1).
                    options.Configuration.ImageFormatsManager.SetDecoder(BmpFormat.Instance, refuse);

                    // A few bytes can declare gigabytes of pixels, or of frames, of which a texture shows the first.
                    options.Configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 256 }); // 8192x8192
                    typeof(DecoderOptions).GetProperty(nameof(DecoderOptions.MaxFrames))!.SetValue(options, 1u);
                    options.Configuration.ImageFormatsManager.SetDecoder(PngFormat.Instance, new FirstFramePngDecoder());

                    // stb_image has no such limits (a 1x1 PNG can take 3 GB), and is C code whose authors advise against it
                    // where a slow security fix is a risk. Without it PNG, JPEG, WebP and GIF still load; BMP, TGA and PSD do not.
                    typeof(TextureUpload).GetField("stbiNotFound", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, true);
                }

                applied = true;
            }
        }

        /// <summary>3.1.11 decodes every frame that lacks its control chunk, unless the limit is the 0 that the property does not take.</summary>
        private class FirstFramePngDecoder : ImageDecoder
        {
            protected override Image<TPixel> Decode<TPixel>(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
                => PngDecoder.Instance.Decode<TPixel>(limit(options), stream);

            protected override Image Decode(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
                => PngDecoder.Instance.Decode(limit(options), stream);

            protected override ImageInfo Identify(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
                => PngDecoder.Instance.Identify(options, stream);

            private static DecoderOptions limit(DecoderOptions options)
            {
                var limited = new DecoderOptions { Configuration = options.Configuration, SkipMetadata = options.SkipMetadata };
                typeof(DecoderOptions).GetField("maxFrames", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(limited, 0u);
                return limited;
            }
        }

        /// <summary>A decoder that refuses every image, so the format is detected but never parsed.</summary>
        private class RefusingDecoder : ImageDecoder
        {
            private const string message = "type!beat does not decode this kind of image (see ImageDecodingGuard).";

            protected override Image<TPixel> Decode<TPixel>(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
                => throw new InvalidImageContentException(message);

            protected override Image Decode(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
                => throw new InvalidImageContentException(message);

            protected override ImageInfo Identify(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
                => throw new InvalidImageContentException(message);
        }
    }
}
