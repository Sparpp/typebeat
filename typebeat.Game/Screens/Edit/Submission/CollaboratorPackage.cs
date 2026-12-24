// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Utils;

namespace typebeat.Game.Screens.Edit.Submission
{
    /// <summary>
    /// What a collaborator sends of their local copy: the charts of their own difficulties and the images only those use, which is all the server
    /// takes from them. Everything else stays as it is online.
    /// </summary>
    /// <param name="Changed">The files to add or replace, by name.</param>
    /// <param name="Deleted">The files to remove.</param>
    /// <param name="NotSent">What the player changed and is not in here, for them to read.</param>
    internal sealed record CollaboratorPackage(IReadOnlyDictionary<string, byte[]> Changed, IReadOnlyList<string> Deleted, IReadOnlyList<string> NotSent)
    {
        /// <summary>
        /// Reads <paramref name="local"/> before it returns. Throws an <see cref="InvalidOperationException"/> with a message for the player.
        /// <paramref name="given"/> are the difficulties of anyone but the owner, <paramref name="own"/> the player's among them.
        /// <paramref name="details"/> is what the website shows, where a BN's corrections are.
        /// </summary>
        public static async Task<CollaboratorPackage> BuildAsync(BeatmapSetInfo local, APIBeatmapSetVersion latest, IReadOnlySet<int> own, IReadOnlySet<int> given, VersionFiles files,
                                                                 Ruleset ruleset, CancellationToken cancellationToken, APIBeatmapSet? details = null)
        {
            int setId = local.OnlineID;
            // in a copy from another version, or from an unknown one, a difference can be somebody else's change.
            bool knowsEdits = local.OnlineVersionNo == latest.VersionNo;
            var localFiles = local.Files.Select(f => (f.Filename, f.File.Hash)).ToArray();

            var merge = await LatestMerge.PlanAsync(local, files, [latest], given, ruleset, cancellationToken).ConfigureAwait(false);

            var online = merge.Difficulties.Where(d => d.Theirs != null).ToArray();
            var mine = online.Where(d => own.Contains(d.Theirs!.OnlineId)).ToArray();
            var others = online.Except(mine).ToArray();

            var namesAfter = online.ToDictionary(d => d.Theirs!.OnlineId, d => (mine.Contains(d) && d.Mine != null ? d.Mine : d.Theirs!).Chart.DifficultyName);

            // a name a BN corrected is only on the website, and in a copy the game showed it in.
            foreach (var difficulty in online)
            {
                if (difficulty.Mine is { } here && here.Chart.DifficultyName == correctedName(here.OnlineId))
                    difficulty.Theirs!.Chart.DifficultyName = here.Chart.DifficultyName;
            }

            foreach (var difficulty in mine)
            {
                string name = namesAfter[difficulty.Theirs!.OnlineId];

                if (isSameName(name, difficulty.Theirs.Chart.DifficultyName))
                    continue;

                if (namesAfter.FirstOrDefault(n => n.Key != difficulty.Theirs.OnlineId && isSameName(n.Value, name)).Value is string taken)
                    throw new InvalidOperationException(BeatmapSubmissionStrings.DifficultyNameTaken(taken).ToString());
            }

            var usedElsewhere = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in latest.Files.Where(f => isStoryboard(f.Filename) || others.Any(d => d.Theirs!.File.Name == f.Filename.ToStandardisedPath())))
                usedElsewhere.UnionWith(imagesNamed(Encoding.UTF8.GetString(await files.ReadAsync(latest.VersionNo, file, cancellationToken).ConfigureAwait(false))));

            var changed = new Dictionary<string, byte[]>();
            var backgrounds = new Dictionary<int, string>();

            // the images online that stay, and the new ones, by content.
            var ownImages = new Dictionary<string, string>();

            foreach (var difficulty in mine.Where(d => d.Mine == null || d.Mine.Background.Key == d.Theirs!.Background.Key))
                ownImages[difficulty.Theirs!.Background.Key] = difficulty.Theirs.Background.Name;

            foreach (var difficulty in mine)
                backgrounds[difficulty.Theirs!.OnlineId] = await backgroundOf(difficulty.Mine ?? difficulty.Theirs, difficulty.Theirs).ConfigureAwait(false);

            var sent = mine.Where(d => d.Mine != null && (!LatestMerge.SameContent(d.Mine, d.Theirs!) || backgrounds[d.Theirs!.OnlineId] != d.Theirs!.Background.Name)).ToArray();
            var renamed = sent.Where(d => d.Mine!.Chart.DifficultyName != d.Theirs!.Chart.DifficultyName).ToArray();
            var chartNames = latest.Files.Select(f => f.Filename).Except(renamed.Select(d => d.Theirs!.File.Name)).ToList();

            foreach (var difficulty in sent)
            {
                var chart = difficulty.Mine!.Chart;

                chart.Fields = difficulty.Theirs!.Fields;
                chart.BackgroundFile = backgrounds[difficulty.Theirs.OnlineId];
                chart.OnlineId = difficulty.Theirs.OnlineId;
                chart.OnlineSetId = setId;
                chart.RemoveReviewEdits();

                string name = difficulty.Theirs.File.Name;

                if (renamed.Contains(difficulty))
                    chartNames.Add(name = NamingUtils.GetNextBestFilename(chartNames, chart.Filename));

                changed.Add(name, chart.Write());
            }

            var unused = mine.Select(d => d.Theirs!.Background.File?.Name).OfType<string>()
                             .Where(f => isImage(f) && !usedElsewhere.Contains(f) && !backgrounds.Values.Any(b => isSameFile(b, f)));

            string[] deleted = renamed.Select(d => d.Theirs!.File.Name).Concat(unused).Distinct().Where(f => !changed.ContainsKey(f)).ToArray();

            return new CollaboratorPackage(changed, deleted, knowsEdits ? notSent().Select(s => s.ToString()).ToArray() : []);

            string? correctedName(int onlineId) => details?.Beatmaps.FirstOrDefault(b => b.OnlineID == onlineId)?.DifficultyName;

            // the name online of what the difficulty shows here, after adding it if need be.
            async Task<string> backgroundOf(LatestMerge.Difficulty here, LatestMerge.Difficulty there)
            {
                var image = here.Background;
                var shared = merge.LatestSharedBackground;

                if (image.Key == there.Background.Key)
                    return there.Background.Name;

                // the owner's, also where the player changed it for the whole map.
                if (image.Key == shared.Key
                    || others.Any(d => d.Mine is { HasOwnBackground: false } other && other.Background.Key == image.Key && image.Key != d.Theirs!.Background.Key)
                    || (image.Name.Length == 0 && others.Any(d => !d.Theirs!.HasOwnBackground)))
                    return shared.Name;

                if (image.Name.Length == 0)
                    return string.Empty;

                // missing here, or of a kind only the owner can send.
                if (image.File is not { } file || !isImage(file.Name))
                    return there.Background.Name;

                if (ownImages.TryGetValue(image.Key, out string? name))
                    return name;

                byte[] content = await files.ReadAsync(latest.VersionNo, new APIMapReviewCopyFile { Filename = file.Name, Sha256 = file.Sha256 }, cancellationToken).ConfigureAwait(false);

                if (there.Background.File is { } old && isSameFile(old.Name, file.Name) && !usedElsewhere.Contains(old.Name) && !ownImages.Values.Any(n => isSameFile(n, old.Name)))
                {
                    changed.Add(old.Name, content);
                    return ownImages[image.Key] = there.Background.Name;
                }

                // under a name another file has here, the merge after the upload would have to ask which of the two to keep.
                var taken = latest.Files.Select(f => f.Filename).Concat(usedElsewhere).Concat(ownImages.Values)
                                  .Concat(localFiles.Where(f => f.Hash != file.Sha256).Select(f => f.Filename));

                name = NamingUtils.GetNextBestFilename(taken, $@"bg{Path.GetExtension(file.Name).ToLowerInvariant()}");
                changed.Add(name, content);
                return ownImages[image.Key] = name;
            }

            IEnumerable<LocalisableString> notSent()
            {
                foreach (var difficulty in merge.Difficulties)
                {
                    var known = (difficulty.Theirs ?? difficulty.Mine)!;
                    string name = correctedName(known.OnlineId) ?? known.Chart.DifficultyName;

                    if (difficulty.Mine == null)
                        yield return BeatmapSubmissionStrings.DeletionNotSent(name);
                    else if (difficulty.Theirs == null)
                        yield return BeatmapSubmissionStrings.NewDifficultyNotSent(name);
                    else if (others.Contains(difficulty) && !LatestMerge.SameDifficulty(difficulty.Mine, difficulty.Theirs))
                        yield return BeatmapSubmissionStrings.ChangesNotSent(name);
                }

                var pairs = online.Where(d => d.Mine != null).Select(d => (Here: d.Mine!.Details, There: d.Theirs!.Details)).ToArray();

                if (pairs.Any(p => !sameAudio(p.Here, p.There)))
                    yield return BeatmapSubmissionStrings.AudioNotSent;

                if (pairs.Any(p => !sameVideo(p.Here, p.There)))
                    yield return BeatmapSubmissionStrings.VideoNotSent;

                if (pairs.Any(p => changedSongDetails(p.Here, p.There)))
                    yield return BeatmapSubmissionStrings.SongDetailsNotSent;

                // where all are given away, most of them having a new image makes that the shared one. It only is where another's shows it too.
                if (merge.ChangedSharedBackground
                    && others.Any(d => d.Mine is { HasOwnBackground: false } here && !d.Theirs!.HasOwnBackground && here.Background.Key != d.Theirs.Background.Key))
                    yield return BeatmapSubmissionStrings.SharedBackgroundNotSent;

                // a stem is made by the game, a video left out of a download, and an image nobody uses is a leftover.
                if (merge.ChangedOtherFiles.Any(f => !VocalsStem.IsStemFileName(f) && !SetFileManifest.IsVideo(f) && !isImage(f)))
                    yield return BeatmapSubmissionStrings.OtherFilesNotSent;
            }

            bool changedSongDetails(LatestMerge.Details here, LatestMerge.Details there)
            {
                var (a, b) = (here.Fields, there.Fields);

                return (sameAudio(here, there) && BeatmapMetadata.EncodeAudioGain(a.AudioGain) != BeatmapMetadata.EncodeAudioGain(b.AudioGain))
                       || (sameVideo(here, there) && a.VideoOffset != b.VideoOffset)
                       || (details != null && (isEdit(a.LanguageIDs, b.LanguageIDs, BeatmapMetadata.ToLanguageIDs(details.SongLanguageList))
                                               || isEdit(a.Title, b.Title, details.Title)
                                               || isEdit(a.TitleUnicode, b.TitleUnicode, string.IsNullOrEmpty(details.TitleUnicode) ? details.Title : details.TitleUnicode)
                                               || isEdit(a.Artist, b.Artist, details.Artist)
                                               || isEdit(a.ArtistUnicode, b.ArtistUnicode, string.IsNullOrEmpty(details.ArtistUnicode) ? details.Artist : details.ArtistUnicode)
                                               || isEdit(a.Source, b.Source, details.Source)
                                               || isEdit(a.Tags, b.Tags, details.Tags)));

                static bool isEdit(string here, string there, string shown) => here != there && here != shown;
            }
        }

        private static bool sameAudio(LatestMerge.Details a, LatestMerge.Details b) => a.Audio.Key == b.Audio.Key;

        private static bool sameVideo(LatestMerge.Details a, LatestMerge.Details b) => a.Video.Key == b.Video.Key;

        /// <summary>Whether the files of two difficulties would be called the same, which neither the editor nor the server allows.</summary>
        private static bool isSameName(string a, string b) => string.Equals(a.GetValidFilename(), b.GetValidFilename(), StringComparison.OrdinalIgnoreCase);

        private static bool isSameFile(string a, string b) => string.Equals(a.ToStandardisedPath(), b.ToStandardisedPath(), StringComparison.OrdinalIgnoreCase);

        private static bool isImage(string filename) => SupportedExtensions.IMAGE_EXTENSIONS.Contains(Path.GetExtension(filename), StringComparer.OrdinalIgnoreCase);

        private static bool isStoryboard(string filename) => Path.GetExtension(filename).Equals(@".osb", StringComparison.OrdinalIgnoreCase);

        /// <summary>Every image a chart or storyboard names, in whatever way. The server looks for them in the same way.</summary>
        private static IEnumerable<string> imagesNamed(string text) => text.Split([',', ':', '"', '\r', '\n']).Select(part => part.Trim().ToStandardisedPath()).Where(isImage);
    }
}
