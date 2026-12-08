// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;

namespace typebeat.Game.Audio
{
    /// <summary>What a map's audio file actually contains, as far as playback is concerned.</summary>
    public enum AudioContentKind
    {
        Mp3,
        OggVorbis,
        Wav,
        Unsupported,
    }

    /// <summary>
    /// The outcome of <see cref="AudioFormatProbe.Probe"/>: the kind, and a short human phrase for it
    /// that reads after "contains" in a message ("MP3", "an MP4/M4A container", "Opus in Ogg").
    /// </summary>
    public readonly record struct AudioProbeResult(AudioContentKind Kind, string Description)
    {
        public bool IsSupported => Kind != AudioContentKind.Unsupported;
    }

    /// <summary>
    /// Classifies audio data by CONTENT, the way BASS does when it opens a file: the extension is not an
    /// input, so Ogg Vorbis data in a file named .mp3 is supported and AAC in a file named .mp3 is not.
    /// </summary>
    /// <remarks>
    /// <para>WHY. BASS on Linux decodes only MPEG audio (MP3/MP2/MP1), Ogg Vorbis and WAV; Windows and
    /// macOS cope with more only through OS codecs. A map's AudioFilename therefore has to be one of
    /// those three or the map is silent for some players. Upstream osu's verifier (CheckSongFormat)
    /// draws the same line by decoded content.</para>
    ///
    /// <para>MIRRORED. The server carries the same rule (Typebeat.Web.Packages.AudioFormatProbe) and the
    /// two are run on the same inputs, so a change to a step here is a change there.</para>
    ///
    /// <para>The probe reads FORWARD ONLY (a zip entry stream cannot seek), never holds more than the
    /// classification window in memory, and never throws for malformed or truncated input: that is
    /// <see cref="AudioContentKind.Unsupported"/>.</para>
    ///
    /// <para>Steps: (1) skip every leading ID3v2 tag; (2) only when a tag was skipped, skip up to 64 KiB
    /// of zero bytes after it; (3) classify what starts there: Ogg (by the first page's codec), RIFF/RF64
    /// WAVE (by the "fmt " format tag), the MP4/MOV boxes, FLAC, AIFF, Matroska, WavPack, Monkey's Audio,
    /// ASF, ADTS AAC, and finally three consecutive MPEG audio frames whose first header starts at
    /// offset 15996 or less.</para>
    ///
    /// <para>MEASURED against the libbass osu.Framework ships, opened with TrackBass's flags and the
    /// default BASS_CONFIG_VERIFY: with no ID3 tag one leading zero byte makes BASS refuse Ogg and WAV,
    /// and zeros before MPEG frames count toward its 16000 byte detection window; a first MPEG header at
    /// offset 15996 loads and one at 15997 does not; and when the data ends early BASS needs a complete
    /// first frame and the next header, not one frame alone.</para>
    /// </remarks>
    public static class AudioFormatProbe
    {
        /// <summary>Most zero bytes skipped between the ID3 tags and the audio.</summary>
        private const int max_zero_padding = 64 * 1024;

        /// <summary>Window a RIFF file's "fmt " chunk HEADER has to lie wholly within.</summary>
        private const int riff_window = 64 * 1024;

        /// <summary>
        /// The first MPEG frame header has to start at or before this offset from the classification
        /// point: BASS detects a stream within its first 16000 bytes (BASS_CONFIG_VERIFY, which
        /// osu.Framework leaves at its default), and a header is 4 bytes.
        /// </summary>
        private const int max_first_frame_offset = 16000 - 4;

        /// <summary>
        /// Bytes buffered past the classification point: the RIFF window plus room for an extensible
        /// "fmt " chunk's SubFormat. That also covers the MPEG scan plus the three frames a candidate
        /// needs (the largest frame is 2881 bytes, Layer II, MPEG 2.5, 160 kbps at 8 kHz, padded), so
        /// the buffer's own cap can never look like the data ending.
        /// </summary>
        private const int classify_window = riff_window + 1024;

        private const string no_data = "no data";
        private const string unrecognised = "unrecognised data";
        private const string unreadable = "unreadable data";
        private const string truncated_tag = "a truncated ID3 tag";

        public static AudioProbeResult Probe(Stream stream)
        {
            try
            {
                return probe(new ForwardReader(stream));
            }
            catch (Exception)
            {
                // A stream that fails mid-read (an IOException, or InvalidDataException from a corrupt
                // zip entry) is as unplayable as a malformed one.
                return unsupported(unreadable);
            }
        }

        /// <summary>
        /// Whether <paramref name="result"/> is no audio at all (empty, unrecognised, unreadable or a
        /// cut off tag), as opposed to audio in a format maps cannot use.
        /// </summary>
        public static bool IsNotAudio(AudioProbeResult result)
            => !result.IsSupported && result.Description is no_data or unrecognised or unreadable or truncated_tag;

        private static AudioProbeResult probe(ForwardReader reader)
        {
            bool tagged = false;

            // 1. Every leading ID3v2 tag: "ID3", 2 version bytes, flags, 4 syncsafe size bytes.
            while (reader.Ensure(3) == 3 && reader[0] == 'I' && reader[1] == 'D' && reader[2] == '3')
            {
                if (reader.Ensure(10) < 10)
                    return unsupported(truncated_tag);

                long size = ((long)(reader[6] & 0x7F) << 21) | ((long)(reader[7] & 0x7F) << 14) | ((long)(reader[8] & 0x7F) << 7) | (long)(reader[9] & 0x7F);
                long length = 10 + size + ((reader[5] & 0x10) != 0 ? 10 : 0);

                if (!reader.Skip(length))
                    return unsupported(truncated_tag);

                tagged = true;
            }

            // An MP4 box opens with a big-endian size whose high bytes are zero, so the zero skip
            // below would eat into it. Its type field is read here, before the skip, as well as
            // after it (step c).
            bool mp4BoxBeforeZeros = reader.Ensure(8) == 8 && isMp4BoxType(reader.Window(8), 4);

            // 2. Zero padding, only after a tag: with no tag BASS refuses even one leading zero before
            // Ogg or WAV, and counts zeros before MPEG frames toward its detection window, so they stay
            // in front of the classification.
            if (tagged)
                skipZeroPadding(reader);

            int available = reader.Ensure(classify_window);

            if (available == 0)
                return unsupported(no_data);

            return classify(reader.Window(available), mp4BoxBeforeZeros);
        }

        private static void skipZeroPadding(ForwardReader reader)
        {
            int skipped = 0;

            while (skipped < max_zero_padding)
            {
                int available = reader.Ensure(Math.Min(4096, max_zero_padding - skipped));

                if (available == 0)
                    return;

                int zeros = 0;
                while (zeros < available && reader[zeros] == 0)
                    zeros++;

                reader.Advance(zeros);
                skipped += zeros;

                if (zeros < available)
                    return;
            }
        }

        /// <param name="data">
        /// The data from the classification point. Shorter than <see cref="classify_window"/> only
        /// when the stream ended, so its end is the end of the data.
        /// </param>
        /// <param name="mp4BoxBeforeZeros">Whether bytes 4 to 7 named an MP4 box BEFORE the zero skip.</param>
        private static AudioProbeResult classify(ReadOnlySpan<byte> data, bool mp4BoxBeforeZeros)
        {
            if (startsWith(data, 0, "OggS"))
                return classifyOgg(data);

            if (data.Length >= 12 && (startsWith(data, 0, "RIFF") || startsWith(data, 0, "RF64")))
            {
                if (startsWith(data, 8, "WAVE"))
                    return classifyWave(data);

                if (startsWith(data, 0, "RIFF"))
                    return unsupported(startsWith(data, 8, "AVI ") ? "a RIFF AVI video" : "a RIFF file that is not WAVE");
            }

            if (mp4BoxBeforeZeros || isMp4BoxType(data, 4))
                return unsupported("an MP4/M4A container");

            if (startsWith(data, 0, "fLaC"))
                return unsupported("FLAC");

            if (startsWith(data, 0, "FORM"))
                return unsupported("AIFF");

            if (startsWith(data, 0, 0x1A, 0x45, 0xDF, 0xA3))
                return unsupported("a Matroska/WebM container");

            if (startsWith(data, 0, "wvpk"))
                return unsupported("WavPack");

            if (startsWith(data, 0, "MAC "))
                return unsupported("Monkey's Audio");

            if (startsWith(data, 0, 0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11))
                return unsupported("an ASF/WMA container");

            if (data.Length >= 2 && data[0] == 0xFF && (data[1] & 0xF6) == 0xF0)
                return unsupported("AAC (ADTS)");

            int scanEnd = Math.Min(max_first_frame_offset + 1, data.Length);

            for (int p = 0; p < scanEnd; p++)
            {
                if (data[p] == 0xFF && isMpegFrameChain(data, p))
                    return new AudioProbeResult(AudioContentKind.Mp3, "MP3");
            }

            return unsupported(unrecognised);
        }

        /// <summary>Whether the four bytes at <paramref name="offset"/> are a top level MP4/QuickTime box type.</summary>
        private static bool isMp4BoxType(ReadOnlySpan<byte> data, int offset)
            => startsWith(data, offset, "ftyp") || startsWith(data, offset, "moov") || startsWith(data, offset, "mdat") || startsWith(data, offset, "free")
               || startsWith(data, offset, "wide") || startsWith(data, offset, "skip") || startsWith(data, offset, "pnot");

        private static AudioProbeResult classifyOgg(ReadOnlySpan<byte> data)
        {
            if (data.Length < 27)
                return unsupported("a truncated Ogg stream");

            int payload = 27 + data[26];

            if (startsWith(data, payload, 0x01, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s'))
                return new AudioProbeResult(AudioContentKind.OggVorbis, "Ogg Vorbis");

            if (startsWith(data, payload, "OpusHead"))
                return unsupported("Opus in Ogg");

            if (startsWith(data, payload, 0x7F, (byte)'F', (byte)'L', (byte)'A', (byte)'C'))
                return unsupported("FLAC in Ogg");

            return unsupported("an Ogg stream that is not Vorbis");
        }

        private static AudioProbeResult classifyWave(ReadOnlySpan<byte> data)
        {
            // Chunks: 4 byte id, 4 byte little-endian size, data padded to an even length. Only a chunk
            // header lying wholly within the first 64 KiB is read.
            int limit = Math.Min(riff_window, data.Length);
            long position = 12;

            while (position + 8 <= limit)
            {
                int chunk = (int)position;
                long size = readUInt32LittleEndian(data, chunk + 4);

                if (startsWith(data, chunk, "fmt "))
                {
                    int body = chunk + 8;

                    // The tag and the SubFormat are read from the chunk's own bytes, never from the
                    // chunk that follows one too short to hold them.
                    if (size < 2 || body + 2 > data.Length)
                        return unsupported("a truncated WAV format chunk");

                    int tag = readUInt16LittleEndian(data, body);

                    switch (tag)
                    {
                        case 1:
                            return new AudioProbeResult(AudioContentKind.Wav, "WAV (PCM)");

                        case 3:
                            return new AudioProbeResult(AudioContentKind.Wav, "WAV (IEEE float)");

                        case 0xFFFE:
                        {
                            // WAVE_FORMAT_EXTENSIBLE: the codec is the first two bytes of the SubFormat
                            // GUID, 24 bytes into the chunk body.
                            if (size < 26 || body + 26 > data.Length)
                                return unsupported("a truncated WAV format chunk");

                            int subFormat = readUInt16LittleEndian(data, body + 24);

                            if (subFormat == 1)
                                return new AudioProbeResult(AudioContentKind.Wav, "WAV (PCM)");

                            if (subFormat == 3)
                                return new AudioProbeResult(AudioContentKind.Wav, "WAV (IEEE float)");

                            return unsupported($"WAV with an unsupported codec (extensible subformat {subFormat})");
                        }

                        default:
                            return unsupported($"WAV with an unsupported codec (format tag {tag})");
                    }
                }

                position += 8 + size + (size & 1);
            }

            return unsupported("WAV with no format chunk");
        }

        /// <summary>
        /// Whether a valid MPEG audio frame header starts at <paramref name="p"/> and is followed by valid
        /// headers with the same version, layer and sample rate at the next two frame positions (three
        /// consecutive frames). When the data ends before one of those positions, every header that is
        /// there must be valid and there must be at least TWO: a complete first frame and the header
        /// after it. BASS refuses one complete frame alone, even with a few bytes after it, and loads
        /// one complete frame followed by the next 4 byte header.
        /// </summary>
        private static bool isMpegFrameChain(ReadOnlySpan<byte> data, int p)
        {
            if (!tryReadMpegHeader(data, p, out var first))
                return false;

            long position = p + first.Length;
            int headers = 1;

            while (headers < 3)
            {
                if (position + 4 > data.Length)
                    return headers >= 2;

                if (!tryReadMpegHeader(data, (int)position, out var next)
                    || next.Version != first.Version || next.Layer != first.Layer || next.SampleRateIndex != first.SampleRateIndex)
                    return false;

                headers++;
                position += next.Length;
            }

            return true;
        }

        private readonly record struct MpegHeader(int Version, int Layer, int SampleRateIndex, int Length);

        private static readonly int[] bitrates_v1_l1 = { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 };
        private static readonly int[] bitrates_v1_l2 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 };
        private static readonly int[] bitrates_v1_l3 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        private static readonly int[] bitrates_v2_l1 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 };
        private static readonly int[] bitrates_v2_l23 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };

        private static readonly int[] sample_rates_v1 = { 44100, 48000, 32000 };
        private static readonly int[] sample_rates_v2 = { 22050, 24000, 16000 };
        private static readonly int[] sample_rates_v25 = { 11025, 12000, 8000 };

        /// <summary>
        /// Reads the four byte header at <paramref name="p"/>. Version bits: 3 MPEG 1, 2 MPEG 2, 0 MPEG
        /// 2.5, 1 reserved. Layer bits: 3 Layer I, 2 Layer II, 1 Layer III, 0 reserved.
        /// </summary>
        private static bool tryReadMpegHeader(ReadOnlySpan<byte> data, int p, out MpegHeader header)
        {
            header = default;

            if (p < 0 || p + 4 > data.Length)
                return false;

            byte b1 = data[p + 1];
            byte b2 = data[p + 2];

            if (data[p] != 0xFF || (b1 & 0xE0) != 0xE0)
                return false;

            int version = (b1 >> 3) & 3;
            int layer = (b1 >> 1) & 3;
            int bitrateIndex = b2 >> 4;
            int sampleRateIndex = (b2 >> 2) & 3;
            int padding = (b2 >> 1) & 1;

            if (version == 1 || layer == 0 || bitrateIndex == 0 || bitrateIndex == 15 || sampleRateIndex == 3)
                return false;

            bool mpeg1 = version == 3;

            int[] bitrates = layer switch
            {
                3 => mpeg1 ? bitrates_v1_l1 : bitrates_v2_l1,
                2 => mpeg1 ? bitrates_v1_l2 : bitrates_v2_l23,
                _ => mpeg1 ? bitrates_v1_l3 : bitrates_v2_l23,
            };

            int[] sampleRates = version switch
            {
                3 => sample_rates_v1,
                2 => sample_rates_v2,
                _ => sample_rates_v25,
            };

            int bitrate = bitrates[bitrateIndex] * 1000;
            int sampleRate = sampleRates[sampleRateIndex];

            int length = layer switch
            {
                3 => (12 * bitrate / sampleRate + padding) * 4,
                2 => 144 * bitrate / sampleRate + padding,
                _ => (mpeg1 ? 144 : 72) * bitrate / sampleRate + padding,
            };

            header = new MpegHeader(version, layer, sampleRateIndex, length);
            return true;
        }

        private static AudioProbeResult unsupported(string description) => new AudioProbeResult(AudioContentKind.Unsupported, description);

        private static bool startsWith(ReadOnlySpan<byte> data, int offset, string ascii)
        {
            if (offset < 0 || offset + ascii.Length > data.Length)
                return false;

            for (int i = 0; i < ascii.Length; i++)
            {
                if (data[offset + i] != ascii[i])
                    return false;
            }

            return true;
        }

        private static bool startsWith(ReadOnlySpan<byte> data, int offset, params byte[] bytes)
        {
            if (offset < 0 || offset + bytes.Length > data.Length)
                return false;

            return data.Slice(offset, bytes.Length).SequenceEqual(bytes);
        }

        private static long readUInt32LittleEndian(ReadOnlySpan<byte> data, int offset)
            => offset + 4 > data.Length ? 0 : (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));

        private static int readUInt16LittleEndian(ReadOnlySpan<byte> data, int offset)
            => data[offset] | (data[offset + 1] << 8);

        /// <summary>
        /// A forward only view of a stream with a growable look-ahead buffer. Nothing is ever sought, so
        /// a zip entry stream works.
        /// </summary>
        private sealed class ForwardReader
        {
            private readonly Stream stream;
            private byte[] buffer = new byte[4096];
            private int start;
            private int end;
            private bool ended;

            public ForwardReader(Stream stream)
            {
                this.stream = stream;
            }

            public byte this[int offset] => buffer[start + offset];

            /// <summary>
            /// Buffers up to <paramref name="count"/> bytes from the current position and returns how
            /// many are available, which is fewer only when the stream has ended.
            /// </summary>
            public int Ensure(int count)
            {
                if (end - start >= count || ended)
                    return Math.Min(count, end - start);

                if (buffer.Length - start < count)
                {
                    byte[] target = buffer.Length < count ? new byte[Math.Max(count, buffer.Length * 2)] : buffer;
                    Buffer.BlockCopy(buffer, start, target, 0, end - start);
                    end -= start;
                    start = 0;
                    buffer = target;
                }

                while (end - start < count)
                {
                    int read = stream.Read(buffer, end, buffer.Length - end);

                    if (read <= 0)
                    {
                        ended = true;
                        break;
                    }

                    end += read;
                }

                return Math.Min(count, end - start);
            }

            public ReadOnlySpan<byte> Window(int count) => new ReadOnlySpan<byte>(buffer, start, count);

            public void Advance(int count) => start += count;

            /// <summary>Discards <paramref name="count"/> bytes. False when the stream ends first.</summary>
            public bool Skip(long count)
            {
                long buffered = end - start;

                if (count <= buffered)
                {
                    start += (int)count;
                    return true;
                }

                count -= buffered;
                start = end = 0;

                while (count > 0)
                {
                    int read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));

                    if (read <= 0)
                    {
                        ended = true;
                        return false;
                    }

                    count -= read;
                }

                return true;
            }
        }
    }
}
