// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using typebeat.Game.Audio;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Pins <see cref="AudioFormatProbe"/>, the content rule a map's audio has to pass (MP3, Ogg Vorbis
    /// or WAV, the formats BASS decodes on Linux). The server carries the same rule and the same case
    /// table, so a case here that changes outcome is a mirror edit there.
    /// </summary>
    [TestFixture]
    public class AudioFormatProbeTest
    {
        private const int kib = 1024;

        /// <summary>
        /// Every case is fed through a stream that cannot seek and hands out at most 7 bytes per read,
        /// the shape a zip entry stream has at its worst.
        /// </summary>
        [TestCaseSource(nameof(cases))]
        public void ClassifiesByContent(Func<byte[]> build, AudioContentKind kind, string description)
        {
            var result = AudioFormatProbe.Probe(new ForwardOnlyStream(build(), maxRead: 7));

            Assert.Multiple(() =>
            {
                Assert.That(result.Kind, Is.EqualTo(kind));
                Assert.That(result.Description, Is.EqualTo(description));
                Assert.That(result.IsSupported, Is.EqualTo(kind != AudioContentKind.Unsupported));
            });
        }

        private static IEnumerable<TestCaseData> cases()
        {
            const AudioContentKind mp3 = AudioContentKind.Mp3;
            const AudioContentKind unsupported = AudioContentKind.Unsupported;

            yield return named("bare MPEG1 Layer III frames", () => mpeg1Layer3(3), mp3, "MP3");
            // Followed by junk, so a wrong frame length cannot be rescued by "the data ended".
            yield return named("MPEG1 Layer III padded frames then junk", () => concat(frames(3, 0xFB, 0x92, 418), junk(kib, 5)), mp3, "MP3");
            yield return named("a single truncated frame only", () => mpeg1Layer3(1).Take(104).ToArray(), mp3, "MP3");
            yield return named("ID3v2 + frames", () => concat(id3(2000), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("two ID3v2 tags + frames", () => concat(id3(2000), id3(500), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3v2 with footer flag + frames", () => concat(id3(2000, footer: true), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3v2 with footer flag + ADTS", () => concat(id3(2000, footer: true), adts()), unsupported, "AAC (ADTS)");
            yield return named("ID3v2 larger than 300 KiB + frames", () => concat(id3(310 * kib), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("40 KiB of zeros + frames", () => concat(new byte[40 * kib], mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3v2 + ADTS", () => concat(id3(2000), adts()), unsupported, "AAC (ADTS)");
            yield return named("bare ADTS", adts, unsupported, "AAC (ADTS)");
            yield return named("MP4 (ftyp at 4)", mp4Ftyp, unsupported, "an MP4/M4A container");
            yield return named("MP4 starting with moov", () => concat(box("moov", 64), box("mdat", 64)), unsupported, "an MP4/M4A container");
            yield return named("ID3v2 + fLaC", () => concat(id3(2000), ascii("fLaC"), new byte[64]), unsupported, "FLAC");
            yield return named("bare fLaC", () => concat(ascii("fLaC"), new byte[64]), unsupported, "FLAC");
            yield return named("Ogg Vorbis", () => ogg(concat(new byte[] { 0x01 }, ascii("vorbis"), new byte[23])), AudioContentKind.OggVorbis, "Ogg Vorbis");
            yield return named("Ogg Opus", () => ogg(concat(ascii("OpusHead"), new byte[11])), unsupported, "Opus in Ogg");
            yield return named("Ogg FLAC", () => ogg(concat(new byte[] { 0x7F }, ascii("FLAC"), new byte[46])), unsupported, "FLAC in Ogg");
            yield return named("Ogg Theora", () => ogg(concat(new byte[] { 0x80 }, ascii("theora"), new byte[35])), unsupported, "an Ogg stream that is not Vorbis");
            yield return named("RIFF WAVE PCM", () => riff("RIFF", "WAVE", chunk("fmt ", fmt(1)), chunk("data", new byte[100])), AudioContentKind.Wav, "WAV (PCM)");
            yield return named("RIFF WAVE float", () => riff("RIFF", "WAVE", chunk("fmt ", fmt(3)), chunk("data", new byte[100])), AudioContentKind.Wav, "WAV (IEEE float)");
            yield return named("RIFF WAVE extensible PCM", () => riff("RIFF", "WAVE", chunk("fmt ", fmtExtensible(1)), chunk("data", new byte[100])), AudioContentKind.Wav, "WAV (PCM)");
            yield return named("RIFF WAVE extensible ADPCM", () => riff("RIFF", "WAVE", chunk("fmt ", fmtExtensible(2)), chunk("data", new byte[100])), unsupported,
                "a WAV file with a compressed codec");
            // An ODD sized chunk first, so the walk has to honour the pad byte to land on "fmt ".
            yield return named("RIFF WAVE with a LIST chunk before fmt", () => riff("RIFF", "WAVE", chunk("LIST", ascii("INFOx")), chunk("fmt ", fmt(1)), chunk("data", new byte[100])),
                AudioContentKind.Wav, "WAV (PCM)");
            yield return named("RIFF WAVE ADPCM (tag 2)", () => riff("RIFF", "WAVE", chunk("fmt ", fmt(2)), chunk("data", new byte[100])), unsupported, "a WAV file with a compressed codec");
            yield return named("RIFF WAVE with no fmt", () => riff("RIFF", "WAVE", chunk("data", new byte[100])), unsupported, "a WAV file with no format header");
            yield return named("RIFF AVI", () => riff("RIFF", "AVI ", chunk("LIST", new byte[100])), unsupported, "a RIFF file that is not WAV (AVI or similar)");
            yield return named("RF64 WAVE PCM", () => riff("RF64", "WAVE", chunk("ds64", new byte[28]), chunk("fmt ", fmt(1)), chunk("data", new byte[100])), AudioContentKind.Wav, "WAV (PCM)");
            yield return named("AIFF", () => concat(ascii("FORM"), new byte[] { 0, 0, 0, 100 }, ascii("AIFF"), new byte[100]), unsupported, "AIFF");
            yield return named("WebM", () => concat(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01 }, new byte[100]), unsupported, "a Matroska/WebM container");
            yield return named("ASF", () => concat(new byte[] { 0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C }, new byte[100]),
                unsupported, "an ASF/WMA container");
            // FF F3: MPEG 2, Layer III. 64 kbps at 22.05 kHz: 72 * 64000 / 22050 = 208 bytes. Junk after,
            // as above, so the length is actually pinned.
            yield return named("MPEG2 Layer III frames", () => concat(frames(3, 0xF3, 0x80, 208), junk(kib, 6)), mp3, "MP3");
            // FF FD: MPEG 1, Layer II. 256 kbps at 48 kHz: 144 * 256000 / 48000 = 768 bytes.
            yield return named("MPEG1 Layer II frames", () => concat(frames(3, 0xFD, 0xC4, 768), junk(kib, 7)), mp3, "MP3");
            yield return named("random bytes containing one isolated valid-looking MPEG header", isolatedHeader, unsupported, "unrecognised data");
            yield return named("empty stream", Array.Empty<byte>, unsupported, "unrecognised data");
            yield return named("3 bytes", () => new byte[] { 0xFF, 0xFB, 0x90 }, unsupported, "unrecognised data");
            yield return named("MPEG frames starting 100 KiB into non-zero junk", () => concat(junk(100 * kib, 1), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("MPEG frames starting 300 KiB into junk", () => concat(junk(300 * kib, 2), mpeg1Layer3(3)), unsupported, "unrecognised data");
        }

        [Test]
        public void TheMinimalFixtureIsAnMp3()
            => Assert.That(AudioFormatProbe.Probe(new MemoryStream(AudioFixtures.MinimalMp3())).Kind, Is.EqualTo(AudioContentKind.Mp3));

        [Test]
        public void NeverReadsTheWholeFile()
        {
            // A real song with a large cover-art tag: the probe reads through the tag and one scan
            // window, never the megabytes of audio after it.
            byte[] song = concat(id3(2 * kib * kib), mpeg1Layer3(3), junk(16 * kib * kib, 3));
            var stream = new ForwardOnlyStream(song, maxRead: int.MaxValue);

            Assert.That(AudioFormatProbe.Probe(stream).Kind, Is.EqualTo(AudioContentKind.Mp3));
            Assert.That(stream.BytesRead, Is.LessThan(3 * kib * kib));
        }

        [Test]
        public void AStreamThatFailsMidReadIsUnsupportedRatherThanAThrow()
        {
            var result = AudioFormatProbe.Probe(new ForwardOnlyStream(concat(id3(100 * kib), mpeg1Layer3(3)), maxRead: 512, throwAfter: 4096));
            Assert.That(result.Kind, Is.EqualTo(AudioContentKind.Unsupported));
        }

        [Test]
        public void ATagThatRunsPastTheEndIsUnsupported()
            => Assert.That(AudioFormatProbe.Probe(new MemoryStream(id3(5000).Take(1000).ToArray())).Kind, Is.EqualTo(AudioContentKind.Unsupported));

        private static TestCaseData named(string name, Func<byte[]> build, AudioContentKind kind, string description)
            => new TestCaseData(build, kind, description).SetName($"ClassifiesByContent({name})");

        private static byte[] mpeg1Layer3(int count) => frames(count, 0xFB, 0x90, AudioFixtures.MP3_FRAME_LENGTH);

        /// <summary><paramref name="count"/> frames of <paramref name="length"/> bytes, each a header and silence.</summary>
        private static byte[] frames(int count, byte b1, byte b2, int length)
        {
            byte[] bytes = new byte[count * length];

            for (int i = 0; i < count; i++)
            {
                bytes[i * length] = 0xFF;
                bytes[i * length + 1] = b1;
                bytes[i * length + 2] = b2;
            }

            return bytes;
        }

        /// <summary>
        /// An ID3v2.4 tag whose BODY is <paramref name="size"/> bytes of non-zero filler (so the zero
        /// skip cannot paper over a mis-skipped tag), plus the footer when flagged.
        /// </summary>
        private static byte[] id3(int size, bool footer = false)
        {
            byte[] header =
            {
                (byte)'I', (byte)'D', (byte)'3', 4, 0, (byte)(footer ? 0x10 : 0),
                (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F),
            };

            byte[] body = Enumerable.Repeat((byte)0x55, size).ToArray();

            if (!footer)
                return concat(header, body);

            byte[] footerBytes = (byte[])header.Clone();
            footerBytes[0] = (byte)'3';
            footerBytes[1] = (byte)'D';
            footerBytes[2] = (byte)'I';

            return concat(header, body, footerBytes);
        }

        /// <summary>Three ADTS frames' worth: MPEG-4 AAC LC, 44.1 kHz, stereo.</summary>
        private static byte[] adts()
            => concat(new byte[] { 0xFF, 0xF1, 0x50, 0x80, 0x02, 0x1F, 0xFC }, new byte[200]);

        private static byte[] mp4Ftyp()
            => concat(new byte[] { 0, 0, 0, 0x20 }, ascii("ftypM4A "), new byte[4], ascii("M4A mp42isom"), new byte[4], box("moov", 64));

        private static byte[] box(string type, int size)
            => concat(new[] { (byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size }, ascii(type), new byte[size - 8]);

        /// <summary>A single Ogg page (beginning of stream) carrying <paramref name="payload"/> as one segment.</summary>
        private static byte[] ogg(byte[] payload)
        {
            byte[] header = new byte[27];
            Encoding.ASCII.GetBytes("OggS").CopyTo(header, 0);
            header[5] = 0x02;
            header[14] = 0x01;
            header[26] = 1;

            return concat(header, new[] { (byte)payload.Length }, payload);
        }

        private static byte[] riff(string magic, string form, params byte[][] chunks)
        {
            byte[] body = concat(chunks);
            return concat(ascii(magic), le32(4 + body.Length), ascii(form), body);
        }

        /// <summary>A RIFF chunk, padded to an even length as the format requires.</summary>
        private static byte[] chunk(string id, byte[] data)
            => concat(ascii(id), le32(data.Length), data, data.Length % 2 == 1 ? new byte[1] : Array.Empty<byte>());

        /// <summary>A 16 byte WAVEFORMAT: the tag, stereo, 44.1 kHz, 16 bits.</summary>
        private static byte[] fmt(int tag)
            => concat(le16(tag), le16(2), le32(44100), le32(44100 * 4), le16(4), le16(16));

        /// <summary>A 40 byte WAVEFORMATEXTENSIBLE whose SubFormat GUID starts with <paramref name="subFormat"/>.</summary>
        private static byte[] fmtExtensible(int subFormat)
            => concat(le16(0xFFFE), le16(2), le32(44100), le32(44100 * 4), le16(4), le16(16), le16(22), le16(16), le32(3),
                le16(subFormat), new byte[] { 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 });

        private static byte[] isolatedHeader()
        {
            byte[] bytes = junk(10 * kib, 4);
            bytes[5000] = 0xFF;
            bytes[5001] = 0xFB;
            bytes[5002] = 0x90;
            bytes[5003] = 0x00;
            return bytes;
        }

        /// <summary>Seeded filler in 0x01..0xFE: never zero (the zero skip) and never a frame sync.</summary>
        private static byte[] junk(int length, int seed)
        {
            var random = new Random(seed);
            byte[] bytes = new byte[length];

            for (int i = 0; i < length; i++)
                bytes[i] = (byte)random.Next(1, 0xFF);

            return bytes;
        }

        private static byte[] ascii(string text) => Encoding.ASCII.GetBytes(text);

        private static byte[] le16(int value) => new[] { (byte)value, (byte)(value >> 8) };

        private static byte[] le32(int value) => new[] { (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24) };

        private static byte[] concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

        /// <summary>
        /// A stream that only goes forward: every seek and length query throws, reads are capped, and
        /// it can be told to fail part way through.
        /// </summary>
        private class ForwardOnlyStream : Stream
        {
            private readonly byte[] data;
            private readonly int maxRead;
            private readonly long throwAfter;
            private long position;

            public long BytesRead => position;

            public ForwardOnlyStream(byte[] data, int maxRead, long throwAfter = long.MaxValue)
            {
                this.data = data;
                this.maxRead = maxRead;
                this.throwAfter = throwAfter;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (position >= throwAfter)
                    throw new IOException("the stream broke");

                int read = (int)Math.Min(Math.Min(count, maxRead), data.Length - position);
                Array.Copy(data, position, buffer, offset, read);
                position += read;
                return read;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
