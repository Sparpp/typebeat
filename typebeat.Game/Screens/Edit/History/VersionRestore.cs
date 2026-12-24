// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>
    /// Replaces the local copy of a set with an older version. Whatever can be checked is checked before the import, the first change to it.
    /// </summary>
    public class VersionRestore(VersionFiles files, BeatmapManager beatmaps, INotificationOverlay? notifications)
    {
        /// <summary>
        /// Returns the set with its charts' IDs, and tells the user if those could not be kept. Can be cancelled until <paramref name="progress"/>
        /// is told 1. The latest version is a plain update unless the lookup gets an ID wrong. <paramref name="creator"/> is the owner's
        /// present name: the server refuses charts by another. <paramref name="newestVersionNo"/> is what the set then counts as made from: the
        /// owner saw that version in the list, and wants the older one in its place.
        /// </summary>
        public async Task<Live<BeatmapSetInfo>> RunAsync(BeatmapSetInfo current, APIBeatmapSetVersion version, bool isLatest, string creator, Action<float> progress,
                                                         CancellationToken cancellationToken, int? newestVersionNo = null)
        {
            var names = VersionPackage.NamesOf(version.Files.Select(f => f.Filename));
            var contents = new List<(string Name, byte[] Content)>();

            foreach (var file in version.Files)
            {
                byte[] content = await files.ReadAsync(version.VersionNo, file, cancellationToken).ConfigureAwait(false);

                if (ReviewCopySource.IsChart(file.Filename))
                {
                    content = VersionPackage.WithCreator(content, creator);

                    // every difficulty of a version was online.
                    if (BeatmapManager.ReadInfo(new MemoryStream(content)).OnlineID <= 0)
                        throw new InvalidDataException($@"{file.Filename} of version {version.VersionNo} has no online ID of its own.");
                }

                contents.Add((names[contents.Count], content));
                progress((float)contents.Count / version.Files.Count);
            }

            var (restored, keptIds) = await VersionPackage.ImportAsync(beatmaps, current, contents, isLatest, newestVersionNo, cancellationToken).ConfigureAwait(false);

            if (!keptIds)
                notifications?.Post(new SimpleErrorNotification { Text = VersionHistoryStrings.OnlineIdsNotKept(version.VersionNo) });

            return restored;
        }
    }
}
