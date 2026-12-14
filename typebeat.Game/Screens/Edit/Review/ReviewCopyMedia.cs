// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using typebeat.Game.Utils;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Which files of an upload a review copy may leave out. A video is never required (the copy is for placing flags, and the
    /// upload's own package leaves videos out), except a file that is also a difficulty's audio: an old map imported from a
    /// video file alone names the same file as its <c>AudioFilename</c> and on its <c>[Events]</c> Video line, and the server's
    /// package keeps it for exactly that reason. Leaving that one out makes the copy silent.
    /// </summary>
    /// <remarks>The charts are read line by line, the way the decoder reads those two lines, so no chart is decoded for this.</remarks>
    public static class ReviewCopyMedia
    {
        /// <summary>
        /// Whether a file may be left out of a review copy: a video that none of <paramref name="audioFiles"/> names.
        /// </summary>
        /// <param name="filename">The file's name in the set.</param>
        /// <param name="audioFiles">The files the upload's charts name as their audio (<see cref="AudioNamedBy"/>).</param>
        public static bool MayLeaveOut(string filename, IReadOnlySet<string> audioFiles) => IsVideo(filename) && !audioFiles.Contains(filename);

        /// <summary>
        /// Whether a file is a video by its extension.
        /// </summary>
        public static bool IsVideo(string filename) => SupportedExtensions.VIDEO_EXTENSIONS.Contains(Path.GetExtension(filename).ToLowerInvariant());

        /// <summary>
        /// The files the charts name as their audio (<c>[General] AudioFilename</c>), with front slashes, in any case.
        /// </summary>
        public static HashSet<string> AudioNamedBy(IEnumerable<byte[]> charts)
        {
            var audio = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (byte[] chart in charts)
            {
                foreach (string line in sectionLines(chart, @"[General]"))
                {
                    string[] pair = line.Split(':', 2, StringSplitOptions.TrimEntries);

                    if (pair.Length == 2 && pair[0] == @"AudioFilename" && pair[1].Length > 0)
                        audio.Add(pair[1].Replace('\\', '/'));
                }
            }

            return audio;
        }

        /// <summary>
        /// The files the charts' <c>[Events]</c> Video lines name, as the decoder reads them: a Video line naming a file
        /// without a video extension is how some old maps name their background, which is not a video.
        /// </summary>
        public static HashSet<string> VideosNamedBy(IEnumerable<byte[]> charts)
        {
            var videos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (byte[] chart in charts)
            {
                foreach (string line in sectionLines(chart, @"[Events]"))
                {
                    string[] split = line.Split(',');

                    if (split.Length < 3 || !(split[0].Trim() == @"Video" || split[0].Trim() == @"1"))
                        continue;

                    string filename = split[2].Replace(@"\\", @"\").Trim().Trim('"').Replace('\\', '/');

                    if (IsVideo(filename))
                        videos.Add(filename);
                }
            }

            return videos;
        }

        /// <summary>
        /// The trimmed lines of one section of a chart, comments left out.
        /// </summary>
        private static IEnumerable<string> sectionLines(byte[] chart, string section)
        {
            using (var reader = new StreamReader(new MemoryStream(chart, false), Encoding.UTF8))
            {
                bool inSection = false;

                while (reader.ReadLine() is string line)
                {
                    string trimmed = line.Trim();

                    if (trimmed.StartsWith('['))
                    {
                        inSection = trimmed.Equals(section, StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (inSection && !trimmed.StartsWith(@"//", StringComparison.Ordinal))
                        yield return trimmed;
                }
            }
        }
    }
}
