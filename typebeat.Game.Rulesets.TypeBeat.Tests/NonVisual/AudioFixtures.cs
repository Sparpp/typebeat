// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.IO;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The smallest audio file the import path accepts. Every import probes its audio by content
    /// (<see cref="typebeat.Game.Audio.AudioFormatProbe"/>), so a fixture standing in for "an mp3"
    /// has to look like one: three silent MPEG 1 Layer III frames, 128 kbps at 44.1 kHz.
    /// </summary>
    public static class AudioFixtures
    {
        /// <summary>One MPEG 1 Layer III frame at 128 kbps, 44.1 kHz, unpadded: 144 * 128000 / 44100 bytes.</summary>
        public const int MP3_FRAME_LENGTH = 417;

        public static byte[] MinimalMp3()
        {
            byte[] bytes = new byte[MP3_FRAME_LENGTH * 3];

            for (int frame = 0; frame < 3; frame++)
            {
                int at = frame * MP3_FRAME_LENGTH;
                bytes[at] = 0xFF;
                bytes[at + 1] = 0xFB;
                bytes[at + 2] = 0x90;
                bytes[at + 3] = 0x00;
            }

            return bytes;
        }

        /// <summary>Writes <see cref="MinimalMp3"/> to <paramref name="path"/>, whatever its extension.</summary>
        public static void WriteMinimalMp3(string path) => File.WriteAllBytes(path, MinimalMp3());
    }
}
