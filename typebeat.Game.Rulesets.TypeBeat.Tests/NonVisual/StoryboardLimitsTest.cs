// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;
using osu.Framework.Timing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.IO;
using typebeat.Game.Skinning;
using typebeat.Game.Storyboards;
using typebeat.Game.Storyboards.Drawables;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>A line of a downloaded map's storyboard can ask for more work than the game can do.</summary>
    [TestFixture]
    public class StoryboardLimitsTest
    {
        /// <summary>Each frame is an object of its own when the storyboard loads, so a few lines could ask for gigabytes.</summary>
        [TestCase(10000, 3)]
        [TestCase(40000, 2)]
        [TestCase(int.MaxValue, 0)]
        public void AnimationsPastTheFramesOfAStoryboardAreLeftOut(int frames, int elements)
            => Assert.That(decode(string.Concat(Enumerable.Repeat($"Animation,Foreground,Centre,\"a.png\",320,240,{frames},10,LoopForever\n", 3))).GetLayer("Foreground").Elements, Has.Count.EqualTo(elements));

        /// <summary>A small file can hold hundreds of images that are each just within the limit for one.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ImagesPastTheMemoryOfAStoryboardAreNotShown(bool fromTheSkinOfTheMap)
        {
            using var image = new Image<L8>(8192, 8192);
            using var png = new MemoryStream();
            image.SaveAsPng(png, new PngEncoder { BitDepth = PngBitDepth.Bit1, ColorType = PngColorType.Grayscale });

            var file = new ImageDecodingGuardTest.SingleFileStore("a.png", png.ToArray());
            using var store = fromTheSkinOfTheMap ? new MapSkin().StoreFor(file) : new DrawableStoryboard.LimitedTextureLoaderStore(file);

            for (int i = 0; i < 9; i++)
            {
                using var texture = store.Get("a.png");
                Assert.That(texture != null, Is.EqualTo(i < 8), $"image {i}");
            }
        }

        /// <summary>The game goes through every pass of a loop: two billion of a microsecond froze it.</summary>
        [TestCase("0.001", 0)]
        [TestCase("500", 6000)]
        public void ALoopIsHeldToPassesTheGameCanFollow(string duration, int passes)
        {
            var sprite = (StoryboardSprite)decode($"Sprite,Foreground,Centre,\"a.png\",320,240\n L,0,2000000000\n  F,0,0,{duration},0,1").GetLayer("Foreground").Elements.Single();
            var drawable = new DrawableStoryboardSprite(sprite) { Clock = new FramedClock(new ManualClock()) };

            sprite.LoopingGroups.Single().Alpha.Single().ApplyTransforms(drawable);

            Assert.That(drawable.Transforms.Max(t => t.LoopCount), Is.EqualTo(passes));
        }

        /// <summary>A hundred sprites with such a loop froze the game for 46 seconds.</summary>
        [Test]
        public void LoopsPastTheTimeOfAStoryboardAreLeftOut()
            => Assert.That(decode(string.Concat(Enumerable.Repeat("Sprite,Foreground,Centre,\"a.png\",320,240\n L,0,2000000000\n  F,0,0,500,0,1\n", 12))).GetLayer("Foreground").Elements
                .Count(e => ((StoryboardSprite)e).LoopingGroups.Single().Alpha.Count == 1), Is.EqualTo(10));

        [Test]
        public void VideosPastTheFourthAreLeftOut()
            => Assert.That(decode(string.Concat(Enumerable.Repeat("Video,0,\"a.mp4\"\n", 5))).GetLayer("Video").Elements, Has.Count.EqualTo(4));

        private class MapSkin : LegacyBeatmapSkin
        {
            public MapSkin()
                : base(new BeatmapInfo { BeatmapSet = new BeatmapSetInfo() }, null)
            {
            }

            public IResourceStore<TextureUpload> StoreFor(IResourceStore<byte[]> files) => CreateTextureLoaderStore(null!, files);
        }

        private static Storyboard decode(string events)
        {
            using var reader = new LineBufferedReader(new MemoryStream(Encoding.UTF8.GetBytes($"osu file format v14\n[Events]\n{events}\n")));
            return new LegacyStoryboardDecoder().Decode(reader);
        }
    }
}
