// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using SharpCompress.Compressors.LZMA;
using typebeat.Game.IO.Legacy;
using typebeat.Game.Scoring.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A replay file states how long its blocks are, how large a dictionary they inflate with and how much
    /// they inflate to. Each claim was allocated or followed as written: eight bytes of file took 512 MB,
    /// and a hundred-byte block took 2 GB.
    /// </summary>
    [TestFixture]
    public class ReplayFileSizeClaimTest
    {
        private const int megabyte = 1024 * 1024;

        /// <summary>Where a compressed block states its inflated size, after its five bytes of properties.</summary>
        private const int size_at = 5;

        [Test]
        public void AByteArrayLongerThanTheFileIsNotAllocated()
        {
            var file = new MemoryStream();
            file.Write(BitConverter.GetBytes(512 * megabyte));
            file.Write(new byte[4]);
            file.Position = 0;

            long before = GC.GetAllocatedBytesForCurrentThread();

            Assert.Throws<EndOfStreamException>(() => new SerializationReader(file).ReadByteArray());
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(megabyte));
        }

        [Test]
        public void AByteArrayThatFitsIsRead()
        {
            var file = new MemoryStream();
            file.Write(BitConverter.GetBytes(3));
            file.Write(new byte[] { 7, 8, 9 });
            file.Position = 0;

            Assert.That(new SerializationReader(file).ReadByteArray(), Is.EqualTo(new byte[] { 7, 8, 9 }));
        }

        [Test]
        public void ABlockIsInflatedOnlyToTheSizeItClaims()
        {
            byte[] block = compressed(new string('1', 200_000));
            int read = 0;
            void count() => LegacyScoreDecoder.ReadCompressedData(block, reader =>
            {
                for (read = 0; reader.Read() >= 0; read++) { }
            });

            count();
            Assert.That(read, Is.EqualTo(200_000));

            BitConverter.GetBytes(100_000L).CopyTo(block, size_at);
            Assert.Catch(count);
            Assert.That(read, Is.InRange(1, 100_000));
        }

        [TestCase(-1L)] // "until the data ends", which this client never writes
        [TestCase(LegacyScoreDecoder.MAX_DECOMPRESSED_BYTES + 1L)]
        public void ABlockThatClaimsNoSizeOrTooMuchIsNotInflated(long claim)
        {
            byte[] block = compressed("1|2|3|4,");
            BitConverter.GetBytes(claim).CopyTo(block, size_at);

            Assert.Throws<IOException>(() => LegacyScoreDecoder.ReadCompressedData(block, _ => Assert.Fail("it was read")));
        }

        [Test]
        public void ADictionaryAboveTheLimitIsNotAllocated()
        {
            byte[] block = compressed("1|2|3|4,");
            // the dictionary size is the four bytes after the first
            BitConverter.GetBytes(int.MaxValue).CopyTo(block, 1);

            long before = GC.GetAllocatedBytesForCurrentThread();

            Assert.Throws<IOException>(() => LegacyScoreDecoder.ReadCompressedData(block, _ => { }));
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(megabyte));
        }

        /// <summary>A block as <c>LegacyScoreEncoder</c> writes one: properties, the inflated size, the data.</summary>
        private static byte[] compressed(string text)
        {
            byte[] content = Encoding.ASCII.GetBytes(text);
            var block = new MemoryStream();

            using (var lzma = LzmaStream.Create(new LzmaEncoderProperties(false, 1 << 21, 255), false, block))
            {
                block.Write(lzma.Properties);
                block.Write(BitConverter.GetBytes((long)content.Length));
                lzma.Write(content);
            }

            return block.ToArray();
        }
    }
}
