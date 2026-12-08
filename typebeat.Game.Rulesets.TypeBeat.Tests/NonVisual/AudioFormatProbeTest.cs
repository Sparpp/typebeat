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
            const AudioContentKind ogg = AudioContentKind.OggVorbis;
            const AudioContentKind wav = AudioContentKind.Wav;
            const AudioContentKind unsupported = AudioContentKind.Unsupported;

            yield return named("bare MPEG1 Layer III frames", () => mpeg1Layer3(3), mp3, "MP3");
            // Followed by junk, so a wrong frame length cannot be rescued by "the data ended".
            yield return named("MPEG1 Layer III padded frames then junk", () => concat(frames(3, 0xFB, 0x92, 418), junk(kib, 5)), mp3, "MP3");

            // When the data ends before the third header, BASS needs a COMPLETE first frame and a valid,
            // matching header after it (measured: one whole frame alone is refused, one whole frame and
            // the next 4 byte header loads).
            yield return named("a single truncated frame only", () => mpeg1Layer3(1).Take(104).ToArray(), unsupported, "unrecognised data");
            yield return named("a lone 4 byte MPEG header", () => mpeg1Layer3(1).Take(4).ToArray(), unsupported, "unrecognised data");
            yield return named("one complete frame only", () => mpeg1Layer3(1), unsupported, "unrecognised data");
            yield return named("one complete frame then three bytes", () => concat(mpeg1Layer3(1), new byte[] { 0x55, 0x55, 0x55 }), unsupported, "unrecognised data");
            yield return named("one complete frame then the next header only", () => mpeg1Layer3(2).Take(AudioFixtures.MP3_FRAME_LENGTH + 4).ToArray(), mp3, "MP3");
            yield return named("two complete frames only", () => mpeg1Layer3(2), mp3, "MP3");
            yield return named("one complete frame then a mismatched header", () => concat(mpeg1Layer3(1), mpeg1Layer3At48k(1).Take(100).ToArray()), unsupported, "unrecognised data");
            // A header inside the last frame length of a short file must not pass on "the data ended".
            yield return named("short junk with a valid header near its end", headerNearTheEnd, unsupported, "unrecognised data");

            // Three headers that are each valid but do not agree: every chain meets a mismatch or the end.
            yield return named("mismatched sample rates", () => alternating(mpeg1Layer3(1), mpeg1Layer3At48k(1)), unsupported, "unrecognised data");
            yield return named("mismatched versions", () => alternating(mpeg1Layer3(1), frames(1, 0xF3, 0x80, 208)), unsupported, "unrecognised data");
            yield return named("mismatched layers", () => alternating(mpeg1Layer3(1), frames(1, 0xFD, 0xC4, 768)), unsupported, "unrecognised data");

            yield return named("ID3v2 + frames", () => concat(id3(2000), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("two ID3v2 tags + frames", () => concat(id3(2000), id3(500), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3v2 with footer flag + frames", () => concat(id3(2000, footer: true), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3v2 with footer flag + ADTS", () => concat(id3(2000, footer: true), adts()), unsupported, "AAC (ADTS)");
            yield return named("ID3v2 with footer flag + Ogg Vorbis", () => concat(id3(2000, footer: true), oggVorbis()), ogg, "Ogg Vorbis");
            yield return named("ID3v2 larger than 300 KiB + frames", () => concat(id3(310 * kib), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3 only (3 bytes)", () => ascii("ID3"), unsupported, "a truncated ID3 tag");

            // Zero padding is skipped only after an ID3 tag: with no tag BASS refuses even one leading
            // zero before OggS or RIFF, and counts zeros before MPEG frames toward its 16000 byte window.
            yield return named("40 KiB of zeros + frames", () => concat(new byte[40 * kib], mpeg1Layer3(3)), unsupported, "unrecognised data");
            yield return named("ID3v2 + 40 KiB of zeros + frames", () => concat(id3(2000), new byte[40 * kib], mpeg1Layer3(3)), mp3, "MP3");
            yield return named("one zero byte + Ogg Vorbis", () => concat(new byte[1], oggVorbis()), unsupported, "unrecognised data");
            yield return named("one zero byte + RIFF WAVE PCM", () => concat(new byte[1], wavePcm()), unsupported, "unrecognised data");
            yield return named("ID3v2 + 40 KiB of zeros + Ogg Vorbis", () => concat(id3(2000), new byte[40 * kib], oggVorbis()), ogg, "Ogg Vorbis");
            yield return named("ID3v2 + 64 KiB and 1 zeros + Ogg Vorbis", () => concat(id3(2000), new byte[64 * kib + 1], oggVorbis()), unsupported, "unrecognised data");
            yield return named("zeros with no tag, frames at 15996", () => concat(new byte[15996], mpeg1Layer3(3)), mp3, "MP3");
            yield return named("zeros with no tag, frames at 15997", () => concat(new byte[15997], mpeg1Layer3(3)), unsupported, "unrecognised data");
            // The 64 KiB cap is where the 16000 byte window starts counting.
            yield return named("ID3v2 + 64 KiB and 15996 zeros + frames", () => concat(id3(2000), new byte[64 * kib + 15996], mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3v2 + 64 KiB and 15997 zeros + frames", () => concat(id3(2000), new byte[64 * kib + 15997], mpeg1Layer3(3)), unsupported, "unrecognised data");

            yield return named("ID3v2 + ADTS", () => concat(id3(2000), adts()), unsupported, "AAC (ADTS)");
            yield return named("bare ADTS", adts, unsupported, "AAC (ADTS)");
            yield return named("MP4 (ftyp at 4)", mp4Ftyp, unsupported, "an MP4/M4A container");
            yield return named("MP4 starting with moov", () => concat(box("moov", 64), box("mdat", 64)), unsupported, "an MP4/M4A container");
            yield return named("ID3v2 + fLaC", () => concat(id3(2000), ascii("fLaC"), new byte[64]), unsupported, "FLAC");
            yield return named("bare fLaC", () => concat(ascii("fLaC"), new byte[64]), unsupported, "FLAC");
            yield return named("Ogg Vorbis", oggVorbis, ogg, "Ogg Vorbis");
            yield return named("Ogg Opus", () => oggPage(concat(ascii("OpusHead"), new byte[11])), unsupported, "Opus in Ogg");
            yield return named("Ogg FLAC", () => oggPage(concat(new byte[] { 0x7F }, ascii("FLAC"), new byte[46])), unsupported, "FLAC in Ogg");
            yield return named("Ogg Theora", () => oggPage(concat(new byte[] { 0x80 }, ascii("theora"), new byte[35])), unsupported, "an Ogg stream that is not Vorbis");
            yield return named("Ogg page cut inside its header", () => oggVorbis().Take(20).ToArray(), unsupported, "a truncated Ogg stream");
            yield return named("Ogg page cut before its payload", () => oggVorbis().Take(28).ToArray(), unsupported, "an Ogg stream that is not Vorbis");
            yield return named("RIFF WAVE PCM", wavePcm, wav, "WAV (PCM)");
            yield return named("RIFF WAVE float", () => riff("RIFF", "WAVE", chunk("fmt ", fmt(3)), chunk("data", new byte[100])), wav, "WAV (IEEE float)");
            yield return named("RIFF WAVE extensible PCM", () => riff("RIFF", "WAVE", chunk("fmt ", fmtExtensible(1)), chunk("data", new byte[100])), wav, "WAV (PCM)");
            yield return named("RIFF WAVE extensible ADPCM", () => riff("RIFF", "WAVE", chunk("fmt ", fmtExtensible(2)), chunk("data", new byte[100])), unsupported,
                "WAV with an unsupported codec (extensible subformat 2)");
            // An ODD sized chunk first, so the walk has to honour the pad byte to land on "fmt ".
            yield return named("RIFF WAVE with a LIST chunk before fmt", () => riff("RIFF", "WAVE", chunk("LIST", ascii("INFOx")), chunk("fmt ", fmt(1)), chunk("data", new byte[100])),
                wav, "WAV (PCM)");
            // The "fmt " chunk HEADER has to lie wholly within the first 64 KiB: 12 + 8 + 65508 puts it at
            // 65528, ending exactly at 64 KiB; two bytes more and it is out of reach.
            yield return named("RIFF WAVE fmt header ending at 64 KiB", () => riff("RIFF", "WAVE", chunk("LIST", new byte[64 * kib - 28]), chunk("fmt ", fmt(1)), chunk("data", new byte[100])),
                wav, "WAV (PCM)");
            yield return named("RIFF WAVE fmt header past 64 KiB", () => riff("RIFF", "WAVE", chunk("LIST", new byte[64 * kib - 26]), chunk("fmt ", fmt(1)), chunk("data", new byte[100])),
                unsupported, "WAV with no format chunk");
            yield return named("RIFF WAVE ADPCM (tag 2)", () => riff("RIFF", "WAVE", chunk("fmt ", fmt(2)), chunk("data", new byte[100])), unsupported,
                "WAV with an unsupported codec (format tag 2)");
            yield return named("RIFF WAVE with no fmt", () => riff("RIFF", "WAVE", chunk("data", new byte[100])), unsupported, "WAV with no format chunk");
            yield return named("RIFF WAVE fmt chunk of one byte", () => riff("RIFF", "WAVE", chunk("fmt ", new byte[] { 0x01 }), chunk("data", new byte[64])), unsupported,
                "a truncated WAV format chunk");
            // The extensible tag in a plain 16 byte chunk: the SubFormat must not be read from the next chunk.
            yield return named("RIFF WAVE extensible tag in a 16 byte fmt chunk", () =>
            {
                byte[] format = fmt(1);
                format[0] = 0xFE;
                format[1] = 0xFF;
                byte[] data = new byte[64];
                data[0] = 1;
                return riff("RIFF", "WAVE", chunk("fmt ", format), chunk("data", data));
            }, unsupported, "a truncated WAV format chunk");
            yield return named("RIFF AVI", () => riff("RIFF", "AVI ", chunk("LIST", new byte[100])), unsupported, "a RIFF AVI video");
            yield return named("RIFF of another form", () => riff("RIFF", "CDXA", chunk("fmt ", fmt(1))), unsupported, "a RIFF file that is not WAVE");
            yield return named("RF64 WAVE PCM", () => riff("RF64", "WAVE", chunk("ds64", new byte[28]), chunk("fmt ", fmt(1)), chunk("data", new byte[100])), wav, "WAV (PCM)");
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
            yield return named("empty stream", Array.Empty<byte>, unsupported, "no data");
            yield return named("ID3v2 tag and nothing after it", () => id3(2000), unsupported, "no data");
            yield return named("3 bytes", () => new byte[] { 0xFF, 0xFB, 0x90 }, unsupported, "unrecognised data");

            // BASS looks for the first frame within 16000 bytes: a header at offset 15996 at most.
            yield return named("MPEG frames starting 15996 into junk", () => concat(junk(15996, 1), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("MPEG frames starting 15997 into junk", () => concat(junk(15997, 1), mpeg1Layer3(3)), unsupported, "unrecognised data");
            yield return named("ID3v2 + zeros + MPEG frames starting 15996 into junk", () => concat(id3(2000), new byte[1000], junk(15996, 1), mpeg1Layer3(3)), mp3, "MP3");
            yield return named("ID3v2 + zeros + MPEG frames starting 15997 into junk", () => concat(id3(2000), new byte[1000], junk(15997, 1), mpeg1Layer3(3)), unsupported, "unrecognised data");
            yield return named("MPEG frames starting 100 KiB into non-zero junk", () => concat(junk(100 * kib, 1), mpeg1Layer3(3)), unsupported, "unrecognised data");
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
            Assert.That(result, Is.EqualTo(new AudioProbeResult(AudioContentKind.Unsupported, "unreadable data")));
        }

        /// <summary>A corrupt zip entry throws InvalidDataException rather than an IOException.</summary>
        [Test]
        public void AnEntryThatFailsAsCorruptIsUnsupportedRatherThanAThrow()
        {
            var result = AudioFormatProbe.Probe(new ForwardOnlyStream(mpeg1Layer3(3), maxRead: 512, throwAfter: 0, failure: () => new InvalidDataException("bad deflate")));
            Assert.That(result, Is.EqualTo(new AudioProbeResult(AudioContentKind.Unsupported, "unreadable data")));
        }

        [Test]
        public void ATagThatRunsPastTheEndIsUnsupported()
            => Assert.That(AudioFormatProbe.Probe(new MemoryStream(id3(5000).Take(1000).ToArray())),
                Is.EqualTo(new AudioProbeResult(AudioContentKind.Unsupported, "a truncated ID3 tag")));

        private static TestCaseData named(string name, Func<byte[]> build, AudioContentKind kind, string description)
            => new TestCaseData(build, kind, description).SetName($"ClassifiesByContent({name})");

        private static byte[] mpeg1Layer3(int count) => frames(count, 0xFB, 0x90, AudioFixtures.MP3_FRAME_LENGTH);

        /// <summary>MPEG1 Layer III, 128 kbps, 48 kHz, no padding: 144 * 128000 / 48000 = 384 bytes.</summary>
        private static byte[] mpeg1Layer3At48k(int count) => frames(count, 0xFB, 0x94, 384);

        /// <summary>An A frame, a B frame, another A frame, then the first 100 bytes of a B frame.</summary>
        private static byte[] alternating(byte[] a, byte[] b) => concat(a, b, a, b.Take(100).ToArray());

        private static byte[] oggVorbis() => oggPage(concat(new byte[] { 0x01 }, ascii("vorbis"), new byte[23]));

        private static byte[] wavePcm() => riff("RIFF", "WAVE", chunk("fmt ", fmt(1)), chunk("data", new byte[100]));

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
        private static byte[] oggPage(byte[] payload)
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

        private static byte[] headerNearTheEnd()
        {
            byte[] bytes = junk(2000, 8);
            bytes[1800] = 0xFF;
            bytes[1801] = 0xFB;
            bytes[1802] = 0x90;
            bytes[1803] = 0x00;
            return bytes;
        }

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
            private readonly Func<Exception> failure;
            private long position;

            public long BytesRead => position;

            public ForwardOnlyStream(byte[] data, int maxRead, long throwAfter = long.MaxValue, Func<Exception>? failure = null)
            {
                this.data = data;
                this.maxRead = maxRead;
                this.throwAfter = throwAfter;
                this.failure = failure ?? (() => new IOException("the stream broke"));
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (position >= throwAfter)
                    throw failure();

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
