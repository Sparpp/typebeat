// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Utils;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>Something both the player and others changed, or deleted.</summary>
    /// <param name="OnlineId">The difficulty, or null for the song details and files of the whole map.</param>
    /// <param name="Name">The difficulty's name, empty for the whole map.</param>
    /// <param name="DeletedOnline">Whether the difficulty is not in the latest version any more.</param>
    /// <param name="TheirVersion">The newest version that changed it since the one the copy came from.</param>
    public sealed record LatestQuestion(int? OnlineId, string Name, bool DeletedOnline, APIBeatmapSetVersion? TheirVersion);

    /// <summary>
    /// Brings a local copy of a set up to the latest version online without losing an edit: what only one side changed since the version
    /// the copy came from is taken from that side, and what both changed is asked. Writes nothing.
    /// </summary>
    internal sealed class LatestMerge
    {
        // What only the owner may change, each taken from the side that changed it. A gain or an offset belongs to its file.
        private static readonly (Func<Difficulty, string> Value, Func<Details, Details, Details> Copy)[] details_groups =
        {
            (d => $"{d.Fields.Title}\n{d.Fields.TitleUnicode}", (from, to) => to with { Fields = to.Fields with { Title = from.Fields.Title, TitleUnicode = from.Fields.TitleUnicode } }),
            (d => $"{d.Fields.Artist}\n{d.Fields.ArtistUnicode}", (from, to) => to with { Fields = to.Fields with { Artist = from.Fields.Artist, ArtistUnicode = from.Fields.ArtistUnicode } }),
            (d => d.Fields.Source, (from, to) => to with { Fields = to.Fields with { Source = from.Fields.Source } }),
            (d => d.Fields.Tags, (from, to) => to with { Fields = to.Fields with { Tags = from.Fields.Tags } }),
            (d => d.Fields.Creator, (from, to) => to with { Fields = to.Fields with { Creator = from.Fields.Creator } }),
            (d => d.Fields.LanguageIDs, (from, to) => to with { Fields = to.Fields with { LanguageIDs = from.Fields.LanguageIDs } }),
            (d => $"{d.Details.Audio.Key}\n{BeatmapMetadata.EncodeAudioGain(d.Fields.AudioGain)}",
                (from, to) => to with { Audio = from.Audio, Fields = to.Fields with { AudioGain = from.Fields.AudioGain } }),
            (d => $"{d.Details.Video.Key}\n{d.Fields.VideoOffset}",
                (from, to) => to with { Video = from.Video, Fields = to.Fields with { VideoOffset = from.Fields.VideoOffset } }),
        };

        private readonly VersionFiles files;
        private readonly IReadOnlyList<APIBeatmapSetVersion> versions; // newest first
        private readonly IReadOnlySet<int> given;
        private readonly Ruleset ruleset;
        private readonly int onlineSetId;

        private readonly Dictionary<string, ChartFile> charts = new Dictionary<string, ChartFile>(); // by hash
        private readonly Dictionary<int, Side> sides = new Dictionary<int, Side>(); // by version

        // only without an origin: what of the local copy was not edited, the versions it can be from, and whether all that were read say which difficulty is which.
        private HashSet<SetFile> unedited = [];
        private APIBeatmapSetVersion[] possible = [];
        private bool allRead = true;

        private readonly List<Outcome> difficulties = new List<Outcome>();
        private readonly List<(string Name, Take Take)> otherFiles = new List<(string, Take)>();
        private readonly List<LatestQuestion> questions = new List<LatestQuestion>();
        private Take sharedBackground;
        private LatestQuestion? setQuestion;

        private int? originNo;
        private Side? origin;
        private Side mine = null!;
        private Side theirs = null!;

        private LatestMerge(VersionFiles files, IReadOnlyList<APIBeatmapSetVersion> versions, IReadOnlySet<int> given, Ruleset ruleset, int onlineSetId)
        {
            this.files = files;
            this.versions = versions;
            this.given = given;
            this.ruleset = ruleset;
            this.onlineSetId = onlineSetId;
        }

        /// <summary>The latest version.</summary>
        public int VersionNo => versions[0].VersionNo;

        /// <summary>Whether the local copy is what is online. One downloaded without its video is.</summary>
        public bool SameAsLatest { get; private set; }

        /// <summary>The IDs of the latest version's difficulties.</summary>
        public IReadOnlyCollection<int> OnlineIds => theirs.Difficulties.Select(d => d.OnlineId).ToArray();

        public IReadOnlyList<LatestQuestion> Questions => questions;

        /// <summary>Every difficulty of either side, those of the latest version first.</summary>
        public IReadOnlyList<Outcome> Difficulties => difficulties;

        /// <summary>A difficulty as the copy came, or as it is here when that is not known.</summary>
        public Difficulty? Before(int onlineId) => (origin ?? mine).Find(onlineId);

        /// <summary>The background the latest version shares.</summary>
        public FileRef LatestSharedBackground => theirs.SharedBackground;

        /// <summary>Whether only the player changed the background the map shares.</summary>
        public bool ChangedSharedBackground => sharedBackground == Take.Mine;

        /// <summary>The files only the player changed, of those no chart names as its audio, video or background.</summary>
        public IEnumerable<string> ChangedOtherFiles => otherFiles.Where(f => f.Take == Take.Mine).Select(f => f.Name);

        /// <summary>
        /// Reads <paramref name="local"/> before it returns, and needs its files, which a set detached by itself has lost. <paramref name="given"/> are
        /// the online IDs of the difficulties of anyone but the owner, the player's own included.
        /// </summary>
        public static Task<LatestMerge> PlanAsync(BeatmapSetInfo local, VersionFiles files, IReadOnlyList<APIBeatmapSetVersion> versions, IReadOnlySet<int> given, Ruleset ruleset,
                                                  CancellationToken cancellationToken)
        {
            var localFiles = local.Files.Select(f => new SetFile(f.Filename.ToStandardisedPath(), f.File.Hash)).ToArray();
            int? versionNo = local.OnlineVersionNo;
            var databaseIds = new Dictionary<string, int>();

            foreach (var beatmap in local.Beatmaps)
                databaseIds.TryAdd(beatmap.Hash, beatmap.OnlineID);

            if (!localFiles.Any(f => ReviewCopySource.IsChart(f.Name)))
                throw new ArgumentException(@"The set has no charts, or lost its files when it was detached.", nameof(local));

            if (versions.Count == 0)
                throw new ArgumentException(@"There is no version to get.", nameof(versions));

            var merge = new LatestMerge(files, versions.OrderByDescending(v => v.VersionNo).ToArray(), given, ruleset, local.OnlineID);

            return Task.Run(async () =>
            {
                await merge.plan(localFiles, databaseIds, versionNo, cancellationToken).ConfigureAwait(false);
                return merge;
            }, cancellationToken);
        }

        /// <summary>
        /// Every file of the merged set, with the player's side of each question in <paramref name="keepMine"/> and the latest version's of the others.
        /// </summary>
        public Task<IReadOnlyList<(string Name, byte[] Content)>> BuildAsync(IReadOnlySet<LatestQuestion> keepMine, CancellationToken cancellationToken)
            => Task.Run(() => build(keepMine, cancellationToken), cancellationToken);

        #region Deciding

        private async Task plan(SetFile[] localFiles, IReadOnlyDictionary<string, int> databaseIds, int? versionNo, CancellationToken cancellationToken)
        {
            // a version no longer listed leaves nothing to compare with, like none.
            if (versions.FirstOrDefault(v => v.VersionNo == versionNo) is APIBeatmapSetVersion from)
            {
                origin = await sideOf(from, cancellationToken).ConfigureAwait(false);
                originNo = versionNo;
            }

            theirs = await sideOf(versions[0], cancellationToken).ConfigureAwait(false);

            if (theirs.Difficulties.Count == 0 || theirs.Difficulties.Any(d => d.OnlineId <= 0) || theirs.Difficulties.DistinctBy(d => d.OnlineId).Count() < theirs.Difficulties.Count)
                throw new InvalidDataException($@"Version {VersionNo} has a difficulty without an online ID of its own.");

            // a file a chart names is missing in a download without video or a damaged copy, not deleted.
            mine = await load(localFiles, read => localIds(read, databaseIds), name => origin?.Find(name) ?? theirs.Find(name) ?? listed(name), cancellationToken).ConfigureAwait(false);

            if (origin == null)
                await findUnedited(localFiles, cancellationToken).ConfigureAwait(false);

            SameAsLatest = mine.Difficulties.Select(d => d.File.Sha256).Order().SequenceEqual(theirs.Difficulties.Select(d => d.File.Sha256).Order())
                           && mine.Files.Values.All(f => theirs.Find(f.Name)?.Sha256 == f.Sha256)
                           && theirs.Files.Values.All(f => mine.Find(f.Name) != null || SetFileManifest.IsVideo(f.Name));

            foreach (var difficulty in theirs.Difficulties)
                await planDifficulty(mine.Find(difficulty.OnlineId), difficulty, cancellationToken).ConfigureAwait(false);

            foreach (var difficulty in mine.Difficulties.Where(d => theirs.Find(d.OnlineId) == null))
                await planDifficulty(difficulty, null, cancellationToken).ConfigureAwait(false);

            await planSet(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Without an origin, nothing is known of a difficulty but that it is unedited, see <see cref="findUnedited"/>.</summary>
        private async Task planDifficulty(Difficulty? here, Difficulty? there, CancellationToken cancellationToken)
        {
            int onlineId = (here ?? there)!.OnlineId;
            var old = origin?.Find(onlineId);
            bool ownBackground = here?.HasOwnBackground == true || there?.HasOwnBackground == true;

            var take = decide(SameDifficulty(here, there),
                origin != null ? SameDifficulty(here, old) : here == null || (unedited.Contains(here.File) && (!ownBackground || isUnedited(here.Background))),
                origin != null ? SameDifficulty(there, old) : there == null && onlineId <= 0);

            LatestQuestion? question = null;

            if (take == Take.Ask)
            {
                var version = await newestChange((a, b) => SameDifficulty(a.Find(onlineId), b.Find(onlineId)), cancellationToken).ConfigureAwait(false);
                questions.Add(question = new LatestQuestion(onlineId, (here ?? there)!.Chart.DifficultyName, there == null, version));
            }

            var details = here == null || there == null
                ? []
                : details_groups.Select(g => decide(g.Value(here) == g.Value(there),
                    origin != null ? old != null && g.Value(here) == g.Value(old) : unedited.Contains(here.File) && isUnedited(here.Details.Audio) && isUnedited(here.Details.Video),
                    old != null && g.Value(there) == g.Value(old))).ToArray();

            difficulties.Add(new Outcome(here, there, take, question, details));
        }

        /// <summary>The shared background and the files no chart names. All conflicts in these and in the difficulties' details are one question.</summary>
        private async Task planSet(CancellationToken cancellationToken)
        {
            var conflicts = new List<Func<Side, Side, bool>>();

            foreach (var difficulty in difficulties)
            {
                for (int i = 0; i < difficulty.Details.Length; i++)
                {
                    if (difficulty.Details[i] != Take.Ask)
                        continue;

                    var value = details_groups[i].Value;
                    int onlineId = difficulty.Theirs!.OnlineId;
                    conflicts.Add((a, b) => valueIn(a) == valueIn(b));

                    string? valueIn(Side side) => side.Find(onlineId) is Difficulty d ? value(d) : null;
                }
            }

            sharedBackground = decide(mine.SharedBackground.Key == theirs.SharedBackground.Key,
                origin != null ? mine.SharedBackground.Key == origin.SharedBackground.Key : sharedIsUnedited(),
                origin != null && theirs.SharedBackground.Key == origin.SharedBackground.Key);

            if (sharedBackground == Take.Ask)
                conflicts.Add((a, b) => a.SharedBackground.Key == b.SharedBackground.Key);

            foreach (string name in mine.OtherFiles.Concat(theirs.OtherFiles).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string? here = mine.Find(name)?.Sha256;
                string? there = theirs.Find(name)?.Sha256;
                string? old = origin?.Find(name)?.Sha256;

                var take = decide(here == there,
                    (here == null && mine.Names(name)) || (origin != null ? here == old : mine.Find(name) is not SetFile file || unedited.Contains(file)),
                    origin != null ? there == old : there == null && listed(name) == null);

                if (take == Take.Ask)
                    conflicts.Add((a, b) => a.Find(name)?.Sha256 == b.Find(name)?.Sha256);

                otherFiles.Add((name, take));
            }

            if (conflicts.Count > 0)
            {
                var version = await newestChange((a, b) => conflicts.All(same => same(a, b)), cancellationToken).ConfigureAwait(false);
                questions.Add(setQuestion = new LatestQuestion(null, string.Empty, false, version));
            }
        }

        private static Take decide(bool same, bool unchangedHere, bool unchangedThere)
            => same || unchangedHere ? Take.Theirs : unchangedThere ? Take.Mine : Take.Ask;

        /// <summary>
        /// Whether two states of a difficulty (null: it is not there) are the same in all that is its own. The background is only while it is
        /// not the shared one.
        /// </summary>
        public static bool SameDifficulty(Difficulty? a, Difficulty? b)
        {
            if (a == null || b == null)
                return a == b;

            return ((!a.HasOwnBackground && !b.HasOwnBackground) || a.Background.Key == b.Background.Key) && SameContent(a, b);
        }

        public static bool SameContent(Difficulty a, Difficulty b) => a.File.Sha256 == b.File.Sha256 || a.Chart.Content() == b.Chart.Content();

        /// <summary>The newest version since the origin for which <paramref name="same"/> does not hold between it and the one before.</summary>
        private async Task<APIBeatmapSetVersion?> newestChange(Func<Side, Side, bool> same, CancellationToken cancellationToken)
        {
            var (version, newer) = (versions[0], theirs);

            foreach (var next in versions.Skip(1))
            {
                if (version.VersionNo == originNo)
                    break;

                if (await tryRead(next, cancellationToken).ConfigureAwait(false) is not Side older)
                    continue;

                if (!same(older, newer))
                    return version;

                (version, newer) = (next, older);
            }

            if (version.VersionNo != originNo && !same(Side.EMPTY, newer))
                return version;

            // which image is the shared one can move, so that a change only shows over several versions.
            return origin != null ? versions[0] : null;
        }

        /// <summary>
        /// Without an origin, a file counts as unedited if it is in the history and one version has all such files.
        /// </summary>
        private async Task findUnedited(SetFile[] localFiles, CancellationToken cancellationToken)
        {
            var online = localFiles.Where(f => versions.Any(v => holds(v, f))).ToHashSet();

            // what is online is the latest already, whichever version it came with, so the charts of the others need no download.
            if (mine.SharedBackground.Key == theirs.SharedBackground.Key && online.All(f => holds(versions[0], f)))
            {
                unedited = online;
                return;
            }

            // one with more difficulties would mean that some were deleted here, and nothing tells that from a version that never had them.
            possible = versions.Where(v => v.Files.Count(f => ReviewCopySource.IsChart(f.Filename)) <= mine.Difficulties.Count
                                           && online.All(f => holds(v, f))).ToArray();

            var edited = mine.Difficulties.Where(d => !online.Contains(d.File)).ToArray();

            if (edited.Length > 0 && possible.Length > 0)
            {
                await files.PreloadChartsAsync(versions, cancellationToken).ConfigureAwait(false);

                var read = new Dictionary<APIBeatmapSetVersion, Side?>();

                foreach (var version in versions)
                    read.Add(version, await tryRead(version, cancellationToken).ConfigureAwait(false));

                allRead = read.Values.All(s => s?.Difficulties.All(d => d.OnlineId > 0) == true);

                // the lyrics of an edited chart can still be those of a version.
                foreach (var difficulty in edited.Where(d => read.Values.Any(s => hasLyrics(s, d))))
                    possible = possible.Where(v => hasLyrics(read[v], difficulty)).ToArray();
            }

            if (possible.Length > 0)
                unedited = online;
        }

        private static bool hasLyrics(Side? side, Difficulty here) => side?.Find(here.OnlineId) is Difficulty there && SameContent(there, here);

        /// <summary>True for a file missing in the local copy, which is no edit.</summary>
        private bool isUnedited(FileRef named) => mine.Find(named.Name.ToStandardisedPath()) is not SetFile file || unedited.Contains(file);

        /// <summary>
        /// Whether the shared background is, as far as can be told without an origin, the one the copy came with. An edited chart can show an older image.
        /// </summary>
        private bool sharedIsUnedited()
        {
            var shown = mine.Difficulties.Where(d => !d.HasOwnBackground).ToArray();

            if (!allRead || !shown.All(d => isUnedited(d.Background)))
                return false;

            if (shown.All(d => unedited.Contains(d.File)))
                return true;

            // then every version the copy can be from must have shared it, and an unedited chart must tell which those are.
            return mine.Difficulties.Any(d => unedited.Contains(d.File)) && possible.Select(v => sides[v.VersionNo]).All(side =>
                side.SharedBackground.Key == mine.SharedBackground.Key
                // a chart with the same lyrics and another image there had its image changed here.
                && shown.All(d => !hasLyrics(side, d) || side.Find(d.OnlineId)!.Background.Key == d.Background.Key));
        }

        /// <summary>The newest file any version has by this name.</summary>
        private SetFile? listed(string name)
            => versions.SelectMany(v => v.Files).Select(fileOf).Cast<SetFile?>().FirstOrDefault(f => string.Equals(f!.Value.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>By name too, but for a chart, which has its own in it.</summary>
        private static bool holds(APIBeatmapSetVersion version, SetFile file)
            => version.Files.Any(f => sameHash(f, file.Sha256) && (ReviewCopySource.IsChart(file.Name) || string.Equals(fileOf(f).Name, file.Name, StringComparison.OrdinalIgnoreCase)));

        private static bool sameHash(APIMapReviewCopyFile file, string sha256) => string.Equals(file.Sha256, sha256, StringComparison.OrdinalIgnoreCase);

        private static SetFile fileOf(APIMapReviewCopyFile file) => new SetFile(file.Filename.ToStandardisedPath(), file.Sha256.ToLowerInvariant());

        #endregion

        #region Reading

        private async Task<Side> sideOf(APIBeatmapSetVersion version, CancellationToken cancellationToken)
        {
            if (!sides.TryGetValue(version.VersionNo, out var side))
            {
                sides[version.VersionNo] = side = await load(version.Files.Select(fileOf).ToArray(), read => read.Select(c => c.Chart.OnlineId).ToArray(), _ => null, cancellationToken)
                    .ConfigureAwait(false);
            }

            return side;
        }

        /// <summary>Null for a version whose charts this game cannot read. A failed download still fails.</summary>
        private async Task<Side?> tryRead(APIBeatmapSetVersion version, CancellationToken cancellationToken)
        {
            foreach (var file in version.Files.Select(fileOf).Where(f => ReviewCopySource.IsChart(f.Name)))
                await readFile(file, cancellationToken).ConfigureAwait(false);

            try
            {
                return await sideOf(version, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return null;
            }
        }

        private async Task<Side> load(SetFile[] all, Func<IReadOnlyList<(SetFile File, ChartFile Chart)>, int[]> idsOf, Func<string, SetFile?> findMissing, CancellationToken cancellationToken)
        {
            // the importer does not tell names apart by case either.
            if (all.DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Count() < all.Length)
                throw new InvalidDataException(@"Two files of a set have the same name.");

            var held = all.Where(f => !ReviewCopySource.IsChart(f.Name)).ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
            var read = new List<(SetFile File, ChartFile Chart)>();

            foreach (var file in all.Where(f => ReviewCopySource.IsChart(f.Name)))
            {
                if (!charts.TryGetValue(file.Sha256, out var chart))
                    charts[file.Sha256] = chart = ChartFile.Read(await readFile(file, cancellationToken).ConfigureAwait(false), ruleset);

                read.Add((file, chart));
            }

            int[] ids = idsOf(read);

            var loaded = read.Select((c, i) =>
            {
                var fields = c.Chart.Fields;
                return new Difficulty(ids[i], c.File, c.Chart, new Details(fields, refer(fields.AudioFile), refer(fields.VideoFile)), refer(c.Chart.BackgroundFile), refer(c.Chart.LyricFontFile));
            }).ToArray();

            // without a majority the first one's image is the shared one: better the one that was.
            var ordered = loaded.OrderByDescending(d => d.Background.Key == origin?.SharedBackground.Key).ThenBy(d => d.OnlineId > 0 ? d.OnlineId : int.MaxValue).ToArray();
            string shared = SharedBackground.Of(ordered.Select(d => ((string?)d.Background.Name, given.Contains(d.OnlineId))).ToArray());

            return new Side(held, loaded, ordered.FirstOrDefault(d => string.Equals(d.Background.Name, shared, StringComparison.OrdinalIgnoreCase))?.Background ?? new FileRef(string.Empty, null));

            FileRef refer(string name)
                => new FileRef(name, name.Length == 0 ? null : held.TryGetValue(name.ToStandardisedPath(), out var file) ? file : findMissing(name.ToStandardisedPath()));
        }

        /// <summary>
        /// The chart's own ID first, as in <see cref="BeatmapManager.KeepOnlineIds"/>, then the database's, then that of the latest difficulty by the same name.
        /// </summary>
        private int[] localIds(IReadOnlyList<(SetFile File, ChartFile Chart)> read, IReadOnlyDictionary<string, int> databaseIds)
        {
            int[] ids = new int[read.Count];

            claim(c => read.Count(other => other.Chart.OnlineId == c.Chart.OnlineId) == 1 ? c.Chart.OnlineId : 0);
            claim(c => databaseIds.GetValueOrDefault(c.File.Sha256));
            claim(c => theirs.Difficulties.FirstOrDefault(d => d.Chart.DifficultyName == c.Chart.DifficultyName)?.OnlineId ?? 0);

            return ids;

            void claim(Func<(SetFile File, ChartFile Chart), int> idOf)
            {
                for (int i = 0; i < ids.Length; i++)
                {
                    if (ids[i] == 0 && idOf(read[i]) is > 0 and int id && !ids.Contains(id))
                        ids[i] = id;
                }
            }
        }

        private Task<byte[]> readFile(SetFile file, CancellationToken cancellationToken)
            => files.ReadAsync((versions.FirstOrDefault(v => v.Files.Any(f => sameHash(f, file.Sha256))) ?? versions[0]).VersionNo,
                new APIMapReviewCopyFile { Filename = file.Name, Sha256 = file.Sha256 }, cancellationToken);

        #endregion

        #region Building

        private async Task<IReadOnlyList<(string Name, byte[] Content)>> build(IReadOnlySet<LatestQuestion> keepMine, CancellationToken cancellationToken)
        {
            var merged = difficulties.Select(merge).OfType<Merged>().ToArray();

            // each side deleted what the other kept, and a set needs a difficulty.
            if (merged.Length == 0)
                merged = theirs.Difficulties.Select(d => new Merged(d, null, d, d.Details, d.Background)).ToArray();

            // by name, the hash of every file but the charts. What a chart named and none does any more is left out.
            // shortcut: so is an image that only an .osb still uses, read those here once maps come with them.
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (name, take) in otherFiles)
            {
                if ((takesMine(take, setQuestion) ? mine : theirs).Find(name) is SetFile file)
                    result.Add(file.Name, file.Sha256);
            }

            foreach (var difficulty in merged)
            {
                if (difficulty.From.Font.File is SetFile font)
                    result.TryAdd(font.Name, font.Sha256);
            }

            // two files by one name are both kept, the latest version's under it.
            var names = new Dictionary<SetFile, string>();

            foreach (var file in merged.SelectMany(d => new[] { d.Details.Audio.File, d.Details.Video.File, d.Background.File }).OfType<SetFile>().Distinct()
                                       .OrderByDescending(f => theirs.Find(f.Name) == f))
            {
                string name = result.GetValueOrDefault(file.Name, file.Sha256) == file.Sha256
                    ? file.Name
                    : NamingUtils.GetNextBestFilename(result.Keys, Path.GetFileName(file.Name));

                result[name] = file.Sha256;
                names[file] = name;
            }

            var mergedCharts = new List<(string Name, byte[] Content, bool IsTheirs)>();

            foreach (var difficulty in merged)
            {
                var fields = difficulty.Details.Fields with { AudioFile = nameOf(difficulty.Details.Audio), VideoFile = nameOf(difficulty.Details.Video) };
                string background = nameOf(difficulty.Background);

                // a chart that needs nothing from the other side stays as it is, so that its hash is still the one online.
                var whole = new[] { difficulty.Theirs, difficulty.Mine }.OfType<Difficulty>().FirstOrDefault(d => d.Fields == fields && d.Chart.BackgroundFile == background
                                                                                                                   && d.Chart.OnlineId == d.OnlineId && SameContent(d, difficulty.From));

                if (whole != null)
                {
                    mergedCharts.Add((whole.File.Name, await readFile(whole.File, cancellationToken).ConfigureAwait(false), whole == difficulty.Theirs));
                    continue;
                }

                var chart = ChartFile.Read(await readFile(difficulty.From.File, cancellationToken).ConfigureAwait(false), ruleset);
                chart.Fields = fields;
                chart.BackgroundFile = background;
                chart.OnlineId = difficulty.From.OnlineId;
                chart.OnlineSetId = onlineSetId;
                mergedCharts.Add((chart.Filename, chart.Write(), false));
            }

            var set = new List<(string Name, byte[] Content)>();

            foreach (var (name, content, _) in mergedCharts.OrderByDescending(c => c.IsTheirs))
                set.Add((NamingUtils.GetNextBestFilename(result.Keys.Concat(set.Select(f => f.Name)), name), content));

            foreach (var (name, sha256) in result)
                set.Add((name, await readFile(new SetFile(name, sha256), cancellationToken).ConfigureAwait(false)));

            return set;

            bool takesMine(Take take, LatestQuestion? question) => take == Take.Mine || (take == Take.Ask && keepMine.Contains(question!));

            Merged? merge(Outcome outcome)
            {
                var from = takesMine(outcome.Take, outcome.Question) ? outcome.Mine : outcome.Theirs;

                if (from == null)
                    return null;

                var details = from.Details;

                for (int i = 0; i < outcome.Details.Length; i++)
                    details = details_groups[i].Copy((takesMine(outcome.Details[i], setQuestion) ? outcome.Mine : outcome.Theirs)!.Details, details);

                FileRef background;

                if (outcome.Theirs != null && outcome.Mine?.Background.Key == outcome.Theirs.Background.Key)
                    background = outcome.Theirs.Background;
                else if (from.HasOwnBackground || (from.Background.Name.Length == 0 && (outcome.Mine == null || outcome.Theirs == null)))
                    background = from.Background;
                else
                    background = (takesMine(sharedBackground, setQuestion) ? mine : theirs).SharedBackground;

                return new Merged(from, outcome.Mine, outcome.Theirs, details, background);
            }

            string nameOf(FileRef file) => file.File is SetFile f && !string.Equals(names[f], f.Name, StringComparison.OrdinalIgnoreCase) ? names[f] : file.Name;
        }

        #endregion

        public enum Take
        {
            Theirs,
            Mine,
            Ask,
        }

        /// <summary>What becomes of a difficulty. A side without it is null, and taking that side leaves it out.</summary>
        public sealed record Outcome(Difficulty? Mine, Difficulty? Theirs, Take Take, LatestQuestion? Question, Take[] Details);

        private sealed record Merged(Difficulty From, Difficulty? Mine, Difficulty? Theirs, Details Details, FileRef Background);

        private sealed class Side(IReadOnlyDictionary<string, SetFile> files, IReadOnlyList<Difficulty> difficulties, FileRef sharedBackground)
        {
            public static readonly Side EMPTY = new Side(new Dictionary<string, SetFile>(), [], new FileRef(string.Empty, null));

            /// <summary>Every file but the charts.</summary>
            public IReadOnlyDictionary<string, SetFile> Files => files;

            public FileRef SharedBackground => sharedBackground;

            public IReadOnlyList<Difficulty> Difficulties { get; } = difficulties.Select(d => d with
            {
                HasOwnBackground = d.Background.Name.Length > 0 && d.Background.Key != sharedBackground.Key
            }).ToArray();

            /// <summary>The files no chart names as its audio, video or background.</summary>
            public IEnumerable<string> OtherFiles
                => files.Keys.Where(f => !Difficulties.Any(d => d.Details.Audio.IsNamed(f) || d.Details.Video.IsNamed(f) || d.Background.IsNamed(f)));

            public bool Names(string file) => Difficulties.Any(d => d.Details.Audio.IsNamed(file) || d.Details.Video.IsNamed(file) || d.Background.IsNamed(file) || d.Font.IsNamed(file));

            public SetFile? Find(string name) => files.TryGetValue(name, out var file) ? file : null;

            public Difficulty? Find(int onlineId) => onlineId <= 0 ? null : Difficulties.FirstOrDefault(d => d.OnlineId == onlineId);
        }

        public sealed record Difficulty(int OnlineId, SetFile File, ChartFile Chart, Details Details, FileRef Background, FileRef Font)
        {
            public bool HasOwnBackground { get; init; }

            public OwnerFields Fields => Details.Fields;
        }

        /// <summary>The fields of a chart, whose two files count by what is in them.</summary>
        public sealed record Details(OwnerFields Fields, FileRef Audio, FileRef Video);

        public readonly record struct SetFile(string Name, string Sha256);

        /// <summary>A file as a chart names it, null if no version has it either.</summary>
        public sealed record FileRef(string Name, SetFile? File)
        {
            /// <summary>Tells two apart by content. One nobody has counts by its name.</summary>
            public string Key => File?.Sha256 ?? Name.ToLowerInvariant();

            public bool IsNamed(string file) => string.Equals(Name.ToStandardisedPath(), file, StringComparison.OrdinalIgnoreCase);
        }
    }
}
