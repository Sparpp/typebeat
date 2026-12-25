// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Localisation;
using typebeat.Game.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.History
{
    public enum VersionSectionState
    {
        Changed,
        Added,
        Removed,
    }

    /// <summary>
    /// What changed on one difficulty, or on the whole set when <paramref name="OnlineId"/> is null. Only a difficulty both versions
    /// have comes with its chart in each, <paramref name="OlderChart"/> and <paramref name="NewerChart"/>.
    /// </summary>
    public sealed record VersionSection(LocalisableString Name, long? OnlineId, VersionSectionState State, IReadOnlyList<VersionChange> Changes,
                                        string? OlderChart = null, string? NewerChart = null);

    /// <summary>What differs between two versions of a set: the whole set first, then each difficulty.</summary>
    public class VersionComparer(VersionFiles files, IReviewChangeConverter converter)
    {
        public Task<IReadOnlyList<VersionSection>> CompareAsync(APIBeatmapSetVersion older, APIBeatmapSetVersion newer, CancellationToken cancellationToken)
            => Task.Run(() => compare(older, newer, cancellationToken), cancellationToken);

        /// <summary>
        /// The difficulties that have another name in the newer version. A file list shows such a one as added and removed: only
        /// the charts have the ID, so they are read where there are names on both sides.
        /// </summary>
        public Task<IReadOnlyList<(string From, string To)>> FindRenamedAsync(APIBeatmapSetVersion older, APIBeatmapSetVersion newer, CancellationToken cancellationToken)
            => Task.Run(() => findRenamed(older, newer, cancellationToken), cancellationToken);

        private async Task<IReadOnlyList<(string From, string To)>> findRenamed(APIBeatmapSetVersion older, APIBeatmapSetVersion newer, CancellationToken cancellationToken)
        {
            var renamed = new List<(string From, string To)>();
            var (gone, added) = VersionSummary.OnOneSide(older.Files, newer.Files);

            if (gone.Count == 0 || added.Count == 0)
                return renamed;

            var was = new Dictionary<int, string>();

            foreach (var file in gone)
            {
                if ((await read(older.VersionNo, file, cancellationToken).ConfigureAwait(false)).OnlineId is int id)
                    was[id] = VersionSummary.DifficultyName(file.Filename);
            }

            foreach (var file in added)
            {
                if ((await read(newer.VersionNo, file, cancellationToken).ConfigureAwait(false)).OnlineId is int id && was.Remove(id, out string? name))
                    renamed.Add((name, VersionSummary.DifficultyName(file.Filename)));
            }

            return renamed;
        }

        private async Task<IReadOnlyList<VersionSection>> compare(APIBeatmapSetVersion older, APIBeatmapSetVersion newer, CancellationToken cancellationToken)
        {
            var gone = older.Files.Where(f => ReviewCopySource.IsChart(f.Filename)).ToList();
            var changed = new List<APIMapReviewCopyFile>();
            int unchanged = 0;

            foreach (var file in newer.Files.Where(f => ReviewCopySource.IsChart(f.Filename)))
            {
                int same = gone.FindIndex(f => string.Equals(f.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase));

                if (same < 0)
                    changed.Add(file);
                else
                {
                    gone.RemoveAt(same);
                    unchanged++;
                }
            }

            var was = new List<Chart>();

            foreach (var file in gone)
                was.Add(await read(older.VersionNo, file, cancellationToken).ConfigureAwait(false));

            var found = new List<(Chart Chart, VersionSectionState State, int? Index)>();
            var difficulties = new List<ReviewChangeDifficulty>();

            foreach (var file in changed)
            {
                var now = await read(newer.VersionNo, file, cancellationToken).ConfigureAwait(false);
                int match = now.OnlineId == null ? -1 : was.FindIndex(c => c.OnlineId == now.OnlineId);

                if (match < 0)
                    found.Add((now, VersionSectionState.Added, null));
                else
                {
                    found.Add((now, VersionSectionState.Changed, difficulties.Count));
                    difficulties.Add(new ReviewChangeDifficulty(now.OnlineId!.Value, string.Empty, was[match].Text, now.Text));
                    was.RemoveAt(match);
                }
            }

            found.AddRange(was.Select(c => (c, VersionSectionState.Removed, (int?)null)));

            // the converter puts a setting on the whole set when every difficulty given has it, so each unchanged one stands in, unread.
            // A lone difficulty gets one too, or its own rename would read as the whole set's.
            if (difficulties.Count == 1)
                unchanged = Math.Max(unchanged, 1);

            difficulties.AddRange(Enumerable.Repeat(new ReviewChangeDifficulty(0, string.Empty, string.Empty, string.Empty), unchanged));

            var changes = converter.Compare(difficulties, cancellationToken).ToLookup(c => c.Difficulty);
            var sections = new List<VersionSection>();

            var others = VersionSummary.Between(older.Files.Where(f => !ReviewCopySource.IsChart(f.Filename)).ToList(),
                newer.Files.Where(f => !ReviewCopySource.IsChart(f.Filename)).ToList());

            // a file has no place in the song, which a flag on the set says.
            var whole = changes[null].Concat(others.Select(o => new VersionChange(null, string.Empty, o.ToString(), new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_SET })))
                                     .ToList();

            if (whole.Count > 0)
                sections.Add(new VersionSection(VersionHistoryStrings.WholeSet, null, VersionSectionState.Changed, whole));

            foreach (var (chart, state, index) in found)
            {
                var here = index == null ? new List<VersionChange>() : changes[index].ToList();
                var both = index is int i ? difficulties[i] : null;

                if (state != VersionSectionState.Changed || here.Count > 0)
                    sections.Add(new VersionSection(chart.Name, chart.OnlineId, state, here, both?.UploadedText, both?.LocalText));
            }

            return sections;
        }

        private async Task<Chart> read(int versionNo, APIMapReviewCopyFile file, CancellationToken cancellationToken)
        {
            byte[] content = await files.ReadAsync(versionNo, file, cancellationToken).ConfigureAwait(false);
            var info = BeatmapManager.ReadInfo(new MemoryStream(content));
            bool known = info.OnlineID > 0;

            return new Chart(known ? info.OnlineID : null, known && info.DifficultyName.Length > 0 ? info.DifficultyName : file.Filename, Encoding.UTF8.GetString(content));
        }

        private sealed record Chart(int? OnlineId, string Name, string Text);
    }
}
