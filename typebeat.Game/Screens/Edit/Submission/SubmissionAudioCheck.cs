// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using osu.Framework.Platform;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;

namespace typebeat.Game.Screens.Edit.Submission
{
    /// <summary>
    /// The client's early copy of the server's upload rule: every difficulty's audio must be MP3, Ogg
    /// Vorbis or WAV by CONTENT (<see cref="AudioFormatProbe"/>), because BASS on Linux decodes nothing
    /// else and the published map would be silent there. The editor checks it before it opens the
    /// submission screen, so a set that breaks the rule never reaches the request that creates (or
    /// reshapes) it server-side; the server still enforces it on its own.
    /// </summary>
    public static class SubmissionAudioCheck
    {
        /// <summary>
        /// Null when every difficulty's audio passes, otherwise the reason the submission stops, naming
        /// the first file that does not.
        /// </summary>
        /// <param name="set">The set being submitted.</param>
        /// <param name="userFileStorage">The game's content store (the <c>files</c> directory).</param>
        public static string? Check(BeatmapSetInfo set, Storage userFileStorage)
        {
            var audioFiles = set.Beatmaps
                                .Select(b => b.Metadata.AudioFile)
                                .Where(f => !string.IsNullOrEmpty(f))
                                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (string audioFile in audioFiles)
            {
                var usage = set.GetFile(audioFile);

                if (usage == null)
                    return $"The audio file {audioFile} is missing from the beatmap set.";

                AudioProbeResult probe;

                using (var stream = userFileStorage.GetStream(usage.File.GetStoragePath()))
                {
                    if (stream == null)
                        return $"The audio file {audioFile} is missing from local storage.";

                    probe = AudioFormatProbe.Probe(stream);
                }

                if (!probe.IsSupported)
                {
                    return $"The audio file {audioFile} {AudioProbeMessages.Problem(probe)}. "
                           + "Replace it with an MP3, Ogg Vorbis or WAV file in the editor's setup screen and submit again.";
                }
            }

            return null;
        }
    }
}
