// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Graphics;
using typebeat.Game.Utils;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Pins <see cref="ImageDecodingGuard"/>: with it applied, a TIFF reaches osu-framework's texture store
    /// as "no texture" (the same as any unreadable file), and the formats beatmaps actually use still load.
    /// The file name says ".jpg" on purpose: ImageSharp picks the decoder from the content.
    /// </summary>
    [TestFixture]
    public class ImageDecodingGuardTest
    {
        [OneTimeSetUp]
        public void SetUp() => ImageDecodingGuard.Apply();

        [Test]
        public void TiffIsRefused()
        {
            byte[] tiff = encode((image, stream) => image.SaveAsTiff(stream));

            Assert.Catch<InvalidImageContentException>(() => Image.Load<Rgba32>(tiff));
            Assert.That(load("bg.jpg", tiff), Is.Null, "the texture store treats a refused image as missing");
        }

        [Test]
        public void PngAndJpegStillLoad()
        {
            using (var png = load("bg.png", encode((image, stream) => image.SaveAsPng(stream))))
                Assert.That(png?.Width, Is.EqualTo(4));

            using (var jpeg = load("bg.jpg", encode((image, stream) => image.SaveAsJpeg(stream))))
                Assert.That(jpeg?.Width, Is.EqualTo(4));
        }

        /// <summary>GHSA-44ch-5xxf-8g8f: a text chunk that says it holds 2 GB of exif.</summary>
        [Test]
        public void ATextChunkInAPngIsNotRead() => assertRefusedCheaply(pngWithTextChunk());

        /// <summary>GHSA-728h-j83x-rx28: a header that says it has a palette of 440 million colours.</summary>
        [Test]
        public void ABmpDoesNotChooseItsPaletteSize()
        {
            byte[] bmp = encode((image, stream) => image.Save(stream, new BmpEncoder { BitsPerPixel = BmpBitsPerPixel.Pixel8 }));

            BitConverter.GetBytes(int.MaxValue).CopyTo(bmp, 10); // where the pixels start
            BitConverter.GetBytes(440_000_000).CopyTo(bmp, 46); // colours in the palette

            assertRefusedCheaply(bmp);
        }

        [TestCase(8192, true)]
        [TestCase(8193, false)]
        public void AnImageIsHeldTo8192By8192(int height, bool loads)
        {
            using var image = new Image<L8>(8192, height);
            using var png = new MemoryStream();
            image.SaveAsPng(png, new PngEncoder { BitDepth = PngBitDepth.Bit1, ColorType = PngColorType.Grayscale });

            using (var texture = load("bg.png", png.ToArray()))
                Assert.That(texture != null, Is.EqualTo(loads));
        }

        /// <summary>stb_image, which has no such limit, would make 12000x12000 pixels of these 18 bytes.</summary>
        [Test]
        public void StbImageIsNotAsked()
            => Assert.That(load("bg.jpg", new byte[] { 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xE0, 0x2E, 0xE0, 0x2E, 24, 0 }), Is.Null);

        /// <summary>A few bytes hold a frame, and each is decoded at full size.</summary>
        [TestCase("gif")]
        [TestCase("webp")]
        [TestCase("png")]
        [TestCase("png without control chunks")]
        public void OnlyTheFirstFrameIsDecoded(string format)
        {
            using var animation = new Image<Rgba32>(4, 4);
            animation.Frames.CreateFrame(new Rgba32(200, 240, 80));

            using var stream = new MemoryStream();
            animation.Save(stream, format == "gif" ? new GifEncoder() : format == "webp" ? new WebpEncoder() : new PngEncoder());
            byte[] file = stream.ToArray();

            if (format == "png without control chunks")
            {
                byte[] gamma = { 0, 0, 0, 4, 0x67, 0x41, 0x4D, 0x41, 0, 0, 0xB1, 0x8F, 0x0B, 0xFC, 0x61, 0x05 };

                for (int i = file.AsSpan().IndexOf("fcTL"u8); i >= 0; i = file.AsSpan().IndexOf("fcTL"u8))
                    file = file.Take(i - 4).Concat(gamma).Concat(file.Skip(i + 34)).ToArray();
            }

            using var texture = load("bg.png", file);
            var image = (Image<Rgba32>)typeof(TextureUpload).GetField("image", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(texture)!;
            Assert.That(image.Frames, Has.Count.EqualTo(1));
        }

        /// <summary>The editor reads a background's colours by itself when its setup page opens.</summary>
        [Test]
        public void ComboColoursAreReadUnderTheSameGuard()
        {
            Assert.That(BackgroundComboColourExtractor.Extract(new MemoryStream(encode((image, stream) => image.SaveAsPng(stream)))), Is.Not.Empty);

            long before = GC.GetAllocatedBytesForCurrentThread();

            Assert.Catch(() => BackgroundComboColourExtractor.Extract(new MemoryStream(pngWithTextChunk())));
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(100_000_000));
        }

        private static byte[] pngWithTextChunk()
        {
            byte[] chunk = Encoding.ASCII.GetBytes("tEXtRaw profile type exif\0\nexif\n2000000000\n00\n");
            byte[] size = { 0, 0, 0, (byte)(chunk.Length - 4) };
            byte[] checksum = { 0x14, 0x83, 0x44, 0xe4 };
            byte[] startOfNextChunk = new byte[12];

            // after the signature and the header chunk
            return encode((image, stream) => image.SaveAsPng(stream)).Take(33).Concat(size).Concat(chunk).Concat(checksum).Concat(startOfNextChunk).ToArray();
        }

        private static void assertRefusedCheaply(byte[] data)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(load("bg.png", data), Is.Null);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(100_000_000));
        }

        [Test]
        public void ApplyingTwiceIsHarmless()
        {
            ImageDecodingGuard.Apply();

            using (var png = load("bg.png", encode((image, stream) => image.SaveAsPng(stream))))
                Assert.That(png, Is.Not.Null);
        }

        private static byte[] encode(Action<Image<Rgba32>, Stream> save)
        {
            using var image = new Image<Rgba32>(4, 4, new Rgba32(200, 240, 80));
            using var stream = new MemoryStream();
            save(image, stream);
            return stream.ToArray();
        }

        private static TextureUpload? load(string name, byte[] data)
            => new TextureLoaderStore(new SingleFileStore(name, data)).Get(name);

        internal class SingleFileStore : IResourceStore<byte[]>
        {
            private readonly string name;
            private readonly byte[] data;

            public SingleFileStore(string name, byte[] data)
            {
                this.name = name;
                this.data = data;
            }

            public byte[] Get(string name) => name == this.name ? data : null!;

            public Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult(Get(name));

            public Stream? GetStream(string name) => name == this.name ? new MemoryStream(data) : null;

            public IEnumerable<string> GetAvailableResources() => new[] { name };

            public void Dispose()
            {
            }
        }
    }
}
