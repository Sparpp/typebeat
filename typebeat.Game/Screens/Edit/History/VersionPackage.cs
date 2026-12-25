// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Logging;
using SharpCompress.Common;
using SharpCompress.Writers;
using SharpCompress.Writers.Zip;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Utils;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>The files that replace the local copy of a set. Whatever can be checked is checked before the import, the first change to it.</summary>
    internal static class VersionPackage
    {
        // the value of every Creator line inside [Metadata], and nothing else.
        private static readonly Regex creator_value = new Regex(@"(?<=^\[Metadata\][ \t]*\r?\n(?:(?!\[).*\n)*?[ \t]*Creator[ \t]*:)[^\r\n]*", RegexOptions.Multiline);

        /// <summary>
        /// Imports <paramref name="files"/> over <paramref name="current"/>, with the IDs in their charts and <paramref name="versionNo"/> (null, or if an ID
        /// could not be kept: not stored). <paramref name="isLatest"/> makes it a plain update if the lookup got the IDs right.
        /// <paramref name="beforeImport"/> stops the import by throwing.
        /// </summary>
        public static async Task<(Live<BeatmapSetInfo> Set, bool KeptIds)> ImportAsync(BeatmapManager beatmaps, BeatmapSetInfo current, IReadOnlyList<(string Name, byte[] Content)> files,
                                                                                      bool isLatest, int? versionNo, CancellationToken cancellationToken,
                                                                                      Action? beforeImport = null)
        {
            files = NamesOf(files.Select(f => f.Name)).Zip(files, (name, file) => (name, file.Content)).ToArray();

            var chartHashes = new Dictionary<int, string>(); // by online ID
            var localOnly = new HashSet<string>();

            foreach (var (name, content) in files.Where(f => ReviewCopySource.IsChart(f.Name)))
            {
                int onlineId = BeatmapManager.ReadInfo(new MemoryStream(content)).OnlineID;
                string hash = new MemoryStream(content).ComputeSHA2Hash();

                if (onlineId <= 0)
                    localOnly.Add(hash);
                // KeepOnlineIds could not use it, and runs when the local copy is replaced already.
                else if (!chartHashes.TryAdd(onlineId, hash))
                    throw new InvalidDataException($@"{name} has the online ID of another difficulty.");
            }

            if (chartHashes.Count == 0 && localOnly.Count == 0)
                throw new InvalidDataException(@"A set needs a difficulty.");

            // with room for the headers of each file, as growing it would copy the whole set.
            using var package = new MemoryStream((int)files.Sum(f => f.Content.Length + 4096L));

            // the reader only takes a name for UTF-8 when it is marked so, which it is with this very encoding.
            using (var writer = new ZipWriter(package, new ZipWriterOptions(CompressionType.None) { ArchiveEncoding = new ArchiveEncoding { Default = Encoding.UTF8 } }))
            {
                foreach (var (name, content) in files)
                    writer.Write(name, new MemoryStream(content));
            }

            cancellationToken.ThrowIfCancellationRequested();
            beforeImport?.Invoke();

            // no extension: the importer deletes the file a map's package came from.
            var imported = await beatmaps.ImportAsUpdate(new ProgressNotification(), new ImportTask(package, $@"set {current.OnlineID}"), current).ConfigureAwait(false)
                           ?? throw new InvalidDataException($@"Set {current.OnlineID} could not be imported.");

            try
            {
                // a lookup that failed leaves a difficulty without its ID, and one that finds a newer version online can give it another's.
                // After a rename or a newer upload it is not what is online, and song select would replace it without asking.
                if (!isLatest || !imported.PerformRead(s => s.OnlineID == current.OnlineID && s.AllBeatmapsUpToDate
                                                                                           && s.Beatmaps.All(b => chartHashes.GetValueOrDefault(b.OnlineID) == b.Hash)))
                {
                    // the lookup goes by filename too, so a difficulty that is not online can have been given the ID of one that is.
                    if (localOnly.Count > 0)
                    {
                        imported.PerformWrite(s =>
                        {
                            foreach (var beatmap in s.Beatmaps.AsEnumerable().Where(b => localOnly.Contains(b.Hash)))
                                beatmap.ResetOnlineInfo();
                        });
                    }

                    beatmaps.KeepOnlineIds(imported, current.OnlineID);
                }

                if (versionNo != null)
                    imported.PerformWrite(s => s.RecordOnlineVersionNo(versionNo, chartHashes.Keys));

                return (imported, true);
            }
            catch (Exception e)
            {
                // the import cannot be undone, so the caller gets its set.
                Logger.Log($@"The online IDs of set {current.OnlineID} could not be kept: {e}");
                return (imported, false);
            }
        }

        /// <summary>The names as the importer spells them. Refuses one the server never accepts or the importer never takes, and one used twice.</summary>
        public static IReadOnlyList<string> NamesOf(IEnumerable<string> filenames)
        {
            // the importer does not tell names apart by case either.
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            return filenames.Select(filename =>
            {
                string name = filename.ToStandardisedPath();

                // the writer would drop what is before a colon and a slash at the end.
                if (string.IsNullOrWhiteSpace(name) || name.Contains(':') || name.EndsWith('/') || name.Split('/').Contains(@"..") || FilesystemSanityCheckHelpers.IncursPathTraversalRisk(name))
                    throw new InvalidDataException($@"A version has a file named {filename}.");

                if (!used.Add(name))
                    throw new InvalidDataException($@"A version has two files named {filename}.");

                return name;
            }).ToArray();
        }

        /// <summary>The chart with its creator's present name: the server refuses charts by another.</summary>
        public static byte[] WithCreator(byte[] chart, string creator)
        {
            // Latin-1 has every byte, so what is not the creator comes out as it went in.
            string name = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(creator));
            return Encoding.Latin1.GetBytes(creator_value.Replace(Encoding.Latin1.GetString(chart), match => match.Value.Trim(' ', '\t') == name ? match.Value : name));
        }
    }
}
