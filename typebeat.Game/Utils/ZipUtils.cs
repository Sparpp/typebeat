// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using SharpCompress.Archives.Zip;

namespace typebeat.Game.Utils
{
    public static class ZipUtils
    {
        public static bool IsZipArchive(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                    return IsZipArchive(stream);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool IsZipArchive(Stream stream)
        {
            try
            {
                stream.Seek(0, SeekOrigin.Begin);

                if (hasAesWithinAes(stream))
                    return false;

                stream.Seek(0, SeekOrigin.Begin);

                using (var arc = ZipArchive.OpenArchive(stream))
                {
                    foreach (var entry in arc.Entries)
                    {
                        using (entry.OpenEntryStream())
                        {
                        }
                    }

                    // aside from opening every zip entry not failing, we also require there to *be* at least one entry.
                    // if there are no entries, the best case is that it's an actual empty zip
                    // and as such probably useless to whatever wants to use it later.
                    // the worst case is that it's actually *not* a zip and instead a stream of binary
                    // which *accidentally* happened to contain the magic sequence of bytes for the zip header (50 4b 05 06),
                    // and if that's the case, then we are *misclassifying* it as a zip by returning `true` unconditionally.
                    return arc.Entries.Any();
                }
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                stream.Seek(0, SeekOrigin.Begin);
            }
        }

        /// <summary>
        /// Whether an entry's WinZip AES field (0x9901, 7 bytes: version, "AE", strength, method) names AES (99) as the method inside.
        /// SharpCompress opens such an entry without end, and a stack overflow cannot be caught. Searched for in the raw bytes,
        /// as an entry has two headers, which can disagree, and only one of them can be read without opening it.
        /// </summary>
        private static bool hasAesWithinAes(Stream stream)
        {
            byte[] buffer = new byte[1 << 16];
            int length = 0;

            for (int read; (read = stream.Read(buffer, length, buffer.Length - length)) > 0;)
            {
                length += read;

                for (int i = 0; i + 11 <= length; i++)
                {
                    if (buffer[i] == 0x01 && buffer.AsSpan(i + 1, 3).SequenceEqual<byte>([0x99, 7, 0])
                                          && buffer.AsSpan(i + 6, 2).SequenceEqual("AE"u8) && buffer.AsSpan(i + 9, 2).SequenceEqual<byte>([99, 0]))
                        return true;
                }

                int kept = Math.Min(length, 10);
                buffer.AsSpan(length - kept, kept).CopyTo(buffer);
                length = kept;
            }

            return false;
        }
    }
}
