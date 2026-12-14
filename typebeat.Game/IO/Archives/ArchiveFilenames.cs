// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Extensions;
using osu.Framework.Extensions.IEnumerableExtensions;

namespace typebeat.Game.IO.Archives
{
    public static class ArchiveFilenames
    {
        /// <summary>
        /// Each file in <paramref name="reader"/>, with the name an import stores it under: a folder that every file in the
        /// archive shares is dropped, and the path separators are standardised. Anything that reads a package without
        /// importing it uses this too, so its names match an import of the same package.
        /// </summary>
        /// <exception cref="InvalidOperationException">Two names differ only by case.</exception>
        public static IEnumerable<(string original, string shortened)> Shortened(ArchiveReader reader)
        {
            string prefix = reader.Filenames.GetCommonPrefix();
            if (!(prefix.EndsWith('/') || prefix.EndsWith('\\')))
                prefix = string.Empty;

            // filename lookups on models are case insensitive (see `BeatmapSetInfoExtensions.GetFile()`), but an
            // archive can contain both "audio.mp3" and "Audio.MP3". importing such a pair would result in a model which
            // throws on any file lookup or be unclear which file should be chosen should that be guarded
            var seenFilenames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string file in reader.Filenames)
            {
                string shortened = file.Substring(prefix.Length).ToStandardisedPath();

                if (!seenFilenames.Add(shortened))
                    throw new InvalidOperationException($@"Multiple files with the name ""{shortened}"" (ignoring case) are present. Only one of them can be kept.");

                yield return (file, shortened);
            }
        }
    }
}
