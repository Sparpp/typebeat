// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace typebeat.Game.Rulesets.TypeBeat.Import
{
    /// <summary>
    /// The song as one run of the aligner script gets it (an alignment or a separation): a copy named after its content.
    /// The script names what it keeps in its work folder after the file it is given, and uses what it finds there as
    /// that file's as long as it is newer. Given the player's own files, two songs called "audio.mp3" meet there, and
    /// the second is timed to the first.
    /// </summary>
    internal sealed class AlignerSong : IDisposable
    {
        /// <summary>The copy to hand to the script.</summary>
        public string AudioPath { get; }

        private readonly string originalName;

        private AlignerSong(string audioPath, string originalName)
        {
            AudioPath = audioPath;
            this.originalName = originalName;
        }

        /// <summary>Copies the song at <paramref name="audioPath"/>. Null, and why, when it cannot be read or copied.</summary>
        public static AlignerSong? Prepare(string audioPath, out string? failure)
        {
            string folder = Path.Combine(Path.GetTempPath(), "typebeat_align", Guid.NewGuid().ToString("N"));

            try
            {
                string name;

                using (var stream = File.OpenRead(audioPath))
                    name = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();

                Directory.CreateDirectory(folder);

                string copy = Path.Combine(folder, name + Path.GetExtension(audioPath));
                File.Copy(audioPath, copy);

                // Older than anything the script keeps, all of which is this very song's under this name.
                File.SetAttributes(copy, FileAttributes.Normal);
                File.SetLastWriteTimeUtc(copy, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

                failure = null;
                return new AlignerSong(copy, Path.GetFileName(audioPath));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                deleteFolder(folder);
                failure = e.Message;
                return null;
            }
        }

        /// <summary>The timing.json of an alignment of this song, naming the file the copy was made of.</summary>
        public string WithOriginalName(string timingJson)
            => timingJson.Replace(JsonSerializer.Serialize(Path.GetFileName(AudioPath)), JsonSerializer.Serialize(originalName));

        public void Dispose() => deleteFolder(Path.GetDirectoryName(AudioPath)!);

        private static void deleteFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // best effort
            }
        }
    }
}
