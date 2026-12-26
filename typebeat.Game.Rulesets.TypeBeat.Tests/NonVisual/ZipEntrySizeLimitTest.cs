// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Extensions;
using typebeat.Game.IO.Archives;
using typebeat.Game.Utils;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// An archive entry is read whole into memory, so its size is capped. The cap was checked against the
    /// size the archive declares, and an entry declaring none was inflated without limit: a few
    /// kilobytes of archive could ask for all the memory there is.
    /// </summary>
    [TestFixture]
    public class ZipEntrySizeLimitTest
    {
        private const int limit = 1024;

        [Test]
        public void AnEntryThatDeclaresNoSizeIsHeldToTheLimit()
            => Assert.Throws<InsufficientMemoryException>(() => read(declaringNoSize(archiveOf(new byte[64 * limit]))));

        [Test]
        public void AnEntryThatDeclaresNoSizeIsStillReadWhenItFits()
        {
            byte[] content = { 1, 2, 3, 4, 5 };

            Assert.That(read(declaringNoSize(archiveOf(content))), Is.EqualTo(content));
        }

        /// <summary>A map with a long uncompressed song or a large video in it, which the game itself exports, opens again.</summary>
        [Test]
        public void AnEntryOfOverAHundredMegabytesOpensWithTheDefaultLimit()
        {
            const int size = 101 * 1024 * 1024;

            using var reader = new ZipArchiveReader(new MemoryStream(archiveOf(new byte[size])));
            using var entry = reader.GetStream("big.bin");

            Assert.That(entry.Length, Is.EqualTo(size));
        }

        /// <summary>
        /// SharpCompress steps over an entry by the size it declares, and up to 0.50.11 a negative one took it back to
        /// the same entry for good (GHSA-5rmx-wmjg-v3rg). The whole file: one entry of -43 bytes, and the end record.
        /// </summary>
        [Test]
        public void AnEntryOfNegativeSizeIsNotReadForever()
        {
            var archive = new MemoryStream(Convert.FromHexString("504B03042D00000000000000000000000000FFFFFFFF0000000001000C00" + "61" + "01000800D5FFFFFFFFFFFFFF"
                                                                 + "504B050600000000010001002B000000000000000000"));

            var read = Task.Run(() => ZipUtils.IsZipArchive(archive));

            Assert.That(() => read.IsCompleted, Is.True.After(5000, 10));
            Assert.That(read.GetResultSafely(), Is.False);
        }

        /// <summary>
        /// An entry encrypted with WinZip AES names the method inside, and SharpCompress opens one that names AES again until
        /// the stack is full, which ends the process. In the second file only one of the entry's two headers says so.
        /// </summary>
        [TestCase("504B03043300000063000000215A00000000200000001000000005000B00612E6F737501990700020041450363007878787878787878787878787878787878787878787878787878787878787878504B010233003300000063000000215A00000000200000001000000005000B000000000000000000000000000000612E6F73750199070002004145036300504B050600000000010001003E0000004E0000000000")]
        [TestCase("504B03043300000063000000215A00000000200000001000000005000B00612E6F737501990700020041450363007878787878787878787878787878787878787878787878787878787878787878504B010233003300000008000000215A000000002000000010000000050000000000000000000000000000000000612E6F7375504B05060000000001000100330000004E0000000000")]
        public void AnEntryEncryptedWithinItselfIsNotOpened(string archive)
            => Assert.That(ZipUtils.IsZipArchive(new MemoryStream(Convert.FromHexString(archive))), Is.False);

        private static byte[] read(byte[] archive)
        {
            using var reader = new ZipArchiveReader(new MemoryStream(archive));
            reader.MaximumEntrySize = limit;

            using var entry = reader.GetStream("big.bin");
            using var content = new MemoryStream();
            entry.CopyTo(content);

            return content.ToArray();
        }

        private static byte[] archiveOf(byte[] content)
        {
            using var stream = new MemoryStream();

            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            using (var entry = zip.CreateEntry("big.bin").Open())
                entry.Write(content);

            return stream.ToArray();
        }

        /// <summary>Zeroes the uncompressed size in the entry's local header and in the central directory.</summary>
        private static byte[] declaringNoSize(byte[] archive)
        {
            for (int i = 0; i + 30 <= archive.Length; i++)
            {
                if (archive[i] != 'P' || archive[i + 1] != 'K')
                    continue;

                int sizeAt = (archive[i + 2], archive[i + 3]) switch
                {
                    (3, 4) => i + 22,
                    (1, 2) => i + 24,
                    _ => -1,
                };

                if (sizeAt >= 0)
                    Array.Clear(archive, sizeAt, 4);
            }

            return archive;
        }
    }
}
