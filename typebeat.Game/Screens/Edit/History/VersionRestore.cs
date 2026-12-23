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
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Utils;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>
    /// Replaces the local copy of a set with an older version. Whatever can be checked is checked before the import, the first change to it.
    /// </summary>
    public class VersionRestore(VersionFiles files, BeatmapManager beatmaps, INotificationOverlay? notifications)
    {
        // the value of every Creator line inside [Metadata], and nothing else.
        private static readonly Regex creator_value = new Regex(@"(?<=^\[Metadata\][ \t]*\r?\n(?:(?!\[).*\n)*?[ \t]*Creator[ \t]*:)[^\r\n]*", RegexOptions.Multiline);

        /// <summary>
        /// Returns the set with its charts' IDs, and tells the user if those could not be kept. Can be cancelled until <paramref name="progress"/>
        /// is told 1. The latest version is a plain update unless the lookup gets an ID wrong. <paramref name="creator"/> is the owner's
        /// present name: the server refuses charts by another.
        /// </summary>
        public async Task<Live<BeatmapSetInfo>> RunAsync(BeatmapSetInfo current, APIBeatmapSetVersion version, bool isLatest, string creator, Action<float> progress,
                                                         CancellationToken cancellationToken)
        {
            // the importer does not tell names apart by case either.
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in version.Files)
            {
                if (!names.Add(nameOf(file)))
                    throw new InvalidDataException($@"Version {version.VersionNo} has two files named {file.Filename}.");
            }

            // with room for the headers of each file, as growing it would copy the whole set.
            using var package = new MemoryStream((int)version.Files.Sum(f => f.Size + 4096));
            var chartHashes = new Dictionary<int, string>(); // by online ID

            // the reader only takes a name for UTF-8 when it is marked so, which it is with this very encoding.
            using (var writer = new ZipWriter(package, new ZipWriterOptions(CompressionType.None) { ArchiveEncoding = new ArchiveEncoding { Default = Encoding.UTF8 } }))
            {
                int read = 0;

                foreach (var file in version.Files)
                {
                    byte[] content = await files.ReadAsync(version.VersionNo, file, cancellationToken).ConfigureAwait(false);

                    if (ReviewCopySource.IsChart(file.Filename))
                    {
                        content = withCreator(content, creator);

                        // KeepOnlineIds could not use it, and runs when the local copy is replaced already.
                        int onlineId = BeatmapManager.ReadInfo(new MemoryStream(content)).OnlineID;
                        if (onlineId <= 0 || !chartHashes.TryAdd(onlineId, new MemoryStream(content).ComputeSHA2Hash()))
                            throw new InvalidDataException($@"{file.Filename} of version {version.VersionNo} has no online ID of its own.");
                    }

                    writer.Write(nameOf(file), new MemoryStream(content));
                    progress((float)++read / version.Files.Count);
                }
            }

            if (chartHashes.Count == 0)
                throw new InvalidDataException($@"Version {version.VersionNo} has no difficulties.");

            cancellationToken.ThrowIfCancellationRequested();

            // no extension: the importer deletes the file a map's package came from.
            var restored = await beatmaps.ImportAsUpdate(new ProgressNotification(), new ImportTask(package, $@"version {version.VersionNo}"), current).ConfigureAwait(false)
                           ?? throw new InvalidDataException($@"Version {version.VersionNo} could not be imported.");

            try
            {
                // a lookup that failed leaves a difficulty without its ID, and one that finds a newer version online can give it another's.
                // After a rename or a newer upload it is not what is online, and song select would replace it without asking.
                if (!isLatest || !restored.PerformRead(s => s.OnlineID == current.OnlineID && s.AllBeatmapsUpToDate
                                                                                           && s.Beatmaps.All(b => chartHashes.GetValueOrDefault(b.OnlineID) == b.Hash)))
                    beatmaps.KeepOnlineIds(restored, current.OnlineID);
            }
            catch (Exception e)
            {
                // the import cannot be undone, so the caller gets its set.
                Logger.Log($@"The online IDs of version {version.VersionNo} could not be kept: {e}");
                notifications?.Post(new SimpleErrorNotification { Text = VersionHistoryStrings.OnlineIdsNotKept(version.VersionNo) });
            }

            return restored;
        }

        /// <summary>A file's name as the importer spells it. Refuses one the server never accepts or the importer never takes.</summary>
        private static string nameOf(APIMapReviewCopyFile file)
        {
            string name = file.Filename.ToStandardisedPath();

            // the writer would drop what is before a colon and a slash at the end.
            if (string.IsNullOrWhiteSpace(name) || name.Contains(':') || name.EndsWith('/') || name.Split('/').Contains(@"..") || FilesystemSanityCheckHelpers.IncursPathTraversalRisk(name))
                throw new InvalidDataException($@"A version has a file named {file.Filename}.");

            return name;
        }

        private static byte[] withCreator(byte[] chart, string creator)
        {
            // Latin-1 has every byte, so what is not the creator comes out as it went in.
            string name = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(creator));
            return Encoding.Latin1.GetBytes(creator_value.Replace(Encoding.Latin1.GetString(chart), match => match.Value.Trim(' ', '\t') == name ? match.Value : name));
        }
    }
}
