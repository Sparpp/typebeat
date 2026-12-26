// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace typebeat.Game.Rulesets.TypeBeat.Import
{
    /// <summary>
    /// The song as one run of the aligner script gets it (an alignment or a separation): a copy named after its content.
    /// The script names what it keeps in its work folder after the file it is given, and uses what it finds there as
    /// that file's as long as it is newer. Given the player's own files, two songs called "audio.mp3" meet there, and
    /// the second is timed to the first.
    ///
    /// <para>What it keeps of the sound is about 13 MB a minute, and 30 with the vocals separated. Disposing this deletes
    /// it, except for the last song that was done with, which a player may well run again. The model's output, small and
    /// slow to make, is kept under names of its own and always stays.</para>
    /// </summary>
    internal sealed class AlignerSong : IDisposable
    {
        /// <summary>The copy to hand to the script.</summary>
        public string AudioPath { get; }

        /// <summary>The names in the work folders that a run has to itself for now. Two may run at once, a cancelled one still ending or an import beside the editor's.</summary>
        private static readonly List<string> in_use = new List<string>();

        private readonly string workFolder;
        private readonly bool installedByGame;
        private readonly string originalName;
        private readonly string name;
        private bool succeeded;

        private AlignerSong(string lyricLabDir, string audioPath, string originalName)
        {
            workFolder = Path.Combine(lyricLabDir, "work");
            installedByGame = File.Exists(Path.Combine(lyricLabDir, AlignerEnvironment.DEVICE_MARKER_FILE));
            this.originalName = originalName;
            AudioPath = audioPath;
            name = Path.GetFileNameWithoutExtension(audioPath);

            lock (in_use)
                in_use.Add(name);
        }

        /// <summary>
        /// Copies the song at <paramref name="audioPath"/> for a run of the script in <paramref name="lyricLabDir"/>.
        /// Null, and why, when it cannot be read or copied.
        /// </summary>
        public static AlignerSong? Prepare(string lyricLabDir, string audioPath, out string? failure)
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
                return new AlignerSong(lyricLabDir, copy, Path.GetFileName(audioPath));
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

        /// <summary>The run did all it was asked to, so what the script kept of the song is whole.</summary>
        public void Succeeded() => succeeded = true;

        public void Dispose()
        {
            deleteFolder(Path.GetDirectoryName(AudioPath)!);

            lock (in_use)
            {
                in_use.Remove(name);

                if (!Directory.Exists(workFolder))
                    return;

                // "<name>.wav", "<name>.mix16k.wav", "<name>.vocals16k.wav", and what Demucs separated, in "<its model>/<name>".
                // Whatever cannot be deleted now is tried again after the next run.
                foreach (string file in Directory.GetFiles(workFolder, "*.wav"))
                {
                    if (canGo(Path.GetFileName(file).Split('.')[0]))
                        deleteFile(file);
                }

                foreach (string separated in Directory.GetDirectories(workFolder).SelectMany(Directory.GetDirectories))
                {
                    if (canGo(Path.GetFileName(separated)))
                        deleteFolder(separated);
                }
            }
        }

        /// <summary>
        /// Whether the sound kept under a name is of no more use. In an install the game made (the only kind with the marker
        /// of its setup) that is every other name: before songs were given as copies, the names were those of the player's
        /// files, or the guid of the editor's copy. Any other folder with the script may be someone's own, and only what
        /// the game named itself goes from there, a hash or such a guid.
        /// </summary>
        private bool canGo(string kept)
            => (installedByGame || (kept.Length is 32 or 64 && kept.All(char.IsAsciiHexDigitLower))) && !in_use.Contains(kept) && !(succeeded && kept == name);

        private static void deleteFile(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // best effort
            }
        }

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
