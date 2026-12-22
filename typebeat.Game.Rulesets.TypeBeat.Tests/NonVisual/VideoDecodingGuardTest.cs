// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using FFmpeg.AutoGen;
using NUnit.Framework;
using osu.Framework.Graphics.Rendering.Dummy;
using osu.Framework.Graphics.Video;
using typebeat.Game.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>Pins <see cref="VideoDecodingGuard"/> through the framework's own decoder.</summary>
    [TestFixture]
    public class VideoDecodingGuardTest
    {
        [TestCase("4096x2304.webm", false, true)]
        [TestCase("4096x2320.webm", false, false)]
        [TestCase("4096x2320.webm", true, false)]
        public void AVideoIsHeldTo4K(string name, bool containerSaysSmall, bool plays)
        {
            VideoDecodingGuard.Apply();

            byte[] file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "NonVisual", "fixtures", "video", name));

            // the height in the container: 2320 becomes 16
            if (containerSaysSmall)
                file[file.AsSpan().IndexOf(new byte[] { 0xBA, 0x82, 0x09, 0x10 }) + 2] = 0;

            using var decoder = new VideoDecoder(new DummyRenderer(), new MemoryStream(file));
            decoder.StartDecoding();

            var time = Stopwatch.StartNew();
            bool played = false;

            while (!played && decoder.State is VideoDecoder.DecoderState.Ready or VideoDecoder.DecoderState.Running && time.ElapsedMilliseconds < 10000)
            {
                played = decoder.GetDecodedFrames().Any();
                Thread.Sleep(10);
            }

            Assert.That(played || decoder.GetDecodedFrames().Any(), Is.EqualTo(plays));
        }

        /// <summary>FFmpeg decodes the first frames when it looks for streams, out of reach of the limit. Only a decoder finds the pixel format.</summary>
        [Test]
        public unsafe void NothingIsDecodedWhileLookingForStreams()
        {
            VideoDecodingGuard.Apply();

            using var decoder = new VideoDecoder(new DummyRenderer(), File.OpenRead(Path.Combine(AppContext.BaseDirectory, "NonVisual", "fixtures", "video", "4096x2304.webm")));
            decoder.StartDecoding();
            var format = (AVFormatContext*)Pointer.Unbox(typeof(VideoDecoder).GetField("formatContext", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(decoder)!);

            Assert.That(format->streams[0]->codecpar->format, Is.EqualTo((int)AVPixelFormat.AV_PIX_FMT_NONE));
        }
    }
}
