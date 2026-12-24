// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.Extensions;
using typebeat.Game.IO;

namespace typebeat.Game.Screens.Edit.Submission
{
    /// <summary>
    /// Reads the words of every difficulty of a set from its stored files.
    /// </summary>
    public static class SubmissionLyrics
    {
        /// <param name="set">The set being submitted.</param>
        /// <param name="userFileStorage">The game's content store (the <c>files</c> directory).</param>
        /// <returns>Each difficulty's words, see <see cref="Rulesets.Ruleset.GetLyrics"/>. One that cannot be read is left out.</returns>
        public static IReadOnlyList<(string Typed, string Original)> Read(BeatmapSetInfo set, Storage userFileStorage)
        {
            var lyrics = new List<(string, string)>();

            foreach (var beatmapInfo in set.Beatmaps)
            {
                try
                {
                    if (beatmapInfo.File is not { } file)
                        continue;

                    using var stream = userFileStorage.GetStream(file.File.GetStoragePath());

                    if (stream == null)
                        continue;

                    using var reader = new LineBufferedReader(stream);

                    var beatmap = Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
                    lyrics.Add(beatmapInfo.Ruleset.CreateInstance().GetLyrics(beatmap));
                }
                catch (Exception e)
                {
                    Logger.Error(e, $@"Could not read the lyrics of {beatmapInfo}");
                }
            }

            return lyrics;
        }
    }
}
