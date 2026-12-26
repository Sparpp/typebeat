// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Text;
using osu.Framework.Platform;

namespace typebeat.Game.Extensions
{
    public static class StorageExtensions
    {
        /// <summary>
        /// Writes a whole text file, replacing the one there only once the new text is completely on disk. When writing fails (a full disk),
        /// the old file is left as it was and the exception is thrown on.
        /// </summary>
        /// <remarks>
        /// <see cref="Storage.CreateFileSafely"/> replaces the old file even when writing to its stream failed.
        /// </remarks>
        public static void WriteAllTextSafely(this Storage storage, string path, string text)
        {
            string temporaryPath = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, $"_{Path.GetFileName(path)}_{Guid.NewGuid()}");

            try
            {
                using (var stream = storage.GetStream(temporaryPath, FileAccess.Write, FileMode.Create))
                {
                    stream.Write(new UTF8Encoding(false).GetBytes(text));
                    stream.Flush();
                }

                storage.Move(temporaryPath, path);
            }
            catch
            {
                storage.Delete(temporaryPath);
                throw;
            }
        }
    }
}
