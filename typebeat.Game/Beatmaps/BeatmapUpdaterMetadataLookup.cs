// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Platform;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// A component which handles population of online IDs for beatmaps using a two part lookup procedure.
    /// </summary>
    public class BeatmapUpdaterMetadataLookup : IDisposable
    {
        private readonly IOnlineBeatmapMetadataSource apiMetadataSource;
        private readonly IOnlineBeatmapMetadataSource localCachedMetadataSource;

        public BeatmapUpdaterMetadataLookup(IAPIProvider api, Storage storage)
            : this(new APIBeatmapMetadataSource(api), new LocalCachedBeatmapMetadataSource(storage))
        {
        }

        internal BeatmapUpdaterMetadataLookup(IOnlineBeatmapMetadataSource apiMetadataSource, IOnlineBeatmapMetadataSource localCachedMetadataSource)
        {
            this.apiMetadataSource = apiMetadataSource;
            this.localCachedMetadataSource = localCachedMetadataSource;
        }

        /// <summary>
        /// Queue an update for a beatmap set.
        /// </summary>
        /// <remarks>
        /// This may happen during initial import, or at a later stage in response to a user action or server event.
        /// </remarks>
        /// <param name="beatmapSet">The beatmap set to update. Updates will be applied directly (so a transaction should be started if this instance is managed).</param>
        /// <param name="preferOnlineFetch">Whether metadata from an online source should be preferred. If <c>true</c>, the local cache will be skipped to ensure the freshest data state possible.</param>
        public void Update(BeatmapSetInfo beatmapSet, bool preferOnlineFetch) => Apply(beatmapSet, LookUp(beatmapSet, preferOnlineFetch));

        /// <summary>
        /// The first half of <see cref="Update"/>: asks the sources about every difficulty of a set and changes nothing. Each question can
        /// wait seconds for a server, so where there is a choice this runs outside of a database write.
        /// </summary>
        /// <returns>The answers for <see cref="Apply"/>, by difficulty. One that no source answered for is absent; null is a map that is not online.</returns>
        public IReadOnlyDictionary<(Guid id, string md5), OnlineBeatmapMetadata?> LookUp(BeatmapSetInfo beatmapSet, bool preferOnlineFetch)
        {
            var results = new Dictionary<(Guid, string), OnlineBeatmapMetadata?>();

            if (beatmapSet.KeepsOnlineIds)
                return results;

            if (beatmapSet.OnlineAnswers is { } ahead)
            {
                beatmapSet.OnlineAnswers = null;
                return ahead;
            }

            foreach (var beatmapInfo in beatmapSet.Beatmaps)
            {
                // note that these lookups DO NOT ACTUALLY FULLY GUARANTEE that the beatmap is what it claims it is,
                // i.e. the correctness of this lookup should be treated as APPROXIMATE AT WORST.
                // this is because the beatmap filename is used as a fallback in some scenarios where the MD5 of the beatmap may mismatch.
                // this is considered to be an acceptable casualty so that things can continue to work as expected for users in some rare scenarios
                // (stale beatmap files in beatmap packs, beatmap mirror desyncs).
                // however, all this means that other places such as score submission ARE EXPECTED TO VERIFY THE MD5 OF THE BEATMAP AGAINST THE ONLINE ONE EXPLICITLY AGAIN.
                //
                // additionally note that the online ID stored to the map is EXPLICITLY NOT USED because some users in a silly attempt to "fix" things for themselves on stable
                // would reuse online IDs of already submitted beatmaps, which means that information is pretty much expected to be bogus in a nonzero number of beatmapsets.
                // type!beat does send it (APIBeatmapMetadataSource), but its server reads it only after the MD5 and the filename have not
                // named one difficulty, as a tie-break between live difficulties that share a filename.
                if (tryLookup(beatmapInfo, preferOnlineFetch, out var res))
                    results[(beatmapInfo.ID, beatmapInfo.MD5Hash)] = res;
            }

            return results;
        }

        /// <summary>
        /// Asks about a set that is about to go into the database. The next <see cref="LookUp"/> of the same object, inside that write, has the answers already.
        /// </summary>
        public void LookUpAhead(BeatmapSetInfo beatmapSet, bool preferOnlineFetch) => beatmapSet.OnlineAnswers = LookUp(beatmapSet, preferOnlineFetch);

        /// <summary>
        /// The second half of <see cref="Update"/>: writes the answers <see cref="LookUp"/> got. A difficulty that changed since it was asked about is left alone.
        /// </summary>
        /// <param name="beatmapSet">The beatmap set to update. Updates will be applied directly (so a transaction should be started if this instance is managed).</param>
        /// <param name="results">The answers.</param>
        public void Apply(BeatmapSetInfo beatmapSet, IReadOnlyDictionary<(Guid id, string md5), OnlineBeatmapMetadata?> results)
        {
            if (beatmapSet.KeepsOnlineIds)
                return;

            var lookupResults = new List<OnlineBeatmapMetadata?>();
            var answers = new List<(BeatmapInfo Beatmap, OnlineBeatmapMetadata? Result)>();

            foreach (var beatmapInfo in beatmapSet.Beatmaps)
            {
                if (results.TryGetValue((beatmapInfo.ID, beatmapInfo.MD5Hash), out var res))
                    answers.Add((beatmapInfo, res));
            }

            var claimedByAnother = findClaimedByAnother(beatmapSet, answers);

            foreach (var (beatmapInfo, answer) in answers)
            {
                var res = answer;

                if (claimedByAnother.Contains(beatmapInfo.ID))
                {
                    // the answer is about another difficulty, so an ID of its own still holds.
                    if (beatmapInfo.OnlineID > 0 && beatmapInfo.OnlineID != res!.BeatmapID)
                    {
                        lookupResults.Add(null);
                        continue;
                    }

                    res = null;
                }

                if (res == null)
                {
                    beatmapInfo.ResetOnlineInfo();
                    lookupResults.Add(null); // mark lookup failure
                    continue;
                }

                lookupResults.Add(res);

                // the ID it had is lost.
                if (beatmapInfo.OnlineID > 0 && beatmapInfo.OnlineID != res.BeatmapID)
                    beatmapSet.OnlineVersionNo = null;

                beatmapInfo.OnlineID = res.BeatmapID;
                beatmapInfo.OnlineMD5Hash = res.MD5Hash;
                beatmapInfo.LastOnlineUpdate = res.LastUpdated;

                Debug.Assert(beatmapInfo.BeatmapSet != null);
                beatmapInfo.BeatmapSet.OnlineID = res.BeatmapSetID;

                // Some metadata should only be applied if there's no local changes.
                if (beatmapInfo.MatchesOnlineVersion)
                {
                    // Whatever was saved here is online now, so a later upload is an ordinary update (BeatmapSetInfo.HasLocalEdits).
                    beatmapInfo.LastLocalUpdate = null;

                    beatmapInfo.Status = res.BeatmapStatus;
                    beatmapInfo.Metadata.Author.OnlineID = res.AuthorID;
                    beatmapInfo.Metadata.UserTags.Clear();
                    beatmapInfo.Metadata.UserTags.AddRange(res.UserTags);

                    // The oldest server sets were uploaded before the [Metadata] Language: line existed, so their
                    // files decode to Unspecified while the server knows the language. Fill that gap only: a row
                    // that already holds a language got it from its own file (or an earlier lookup), and the file
                    // is the authority. The file stamp in BeatmapUpdater.Process runs after this and overwrites
                    // with whatever the file states, so the order of the two never lets the server win.
                    // The whole list (backlog 472), on the same gap-only terms.
                    if (beatmapInfo.Metadata.Language == BeatmapLanguage.Unspecified && res.Languages.Count > 0)
                        beatmapInfo.Metadata.Languages = res.Languages;
                }
            }

            // What files the online version offers (backlog 396), reported on every difficulty of the set.
            // Only recorded when a lookup actually reported a manifest: a failed or absent one (or a source
            // that does not carry it) must not blank a value that is holding the UPDATE offer open. A fresh
            // import (which runs this lookup) seeds it too, and a plain lookup of an already-installed set
            // refreshes it on first sight.
            if (SetFileManifest.Union(lookupResults.Select(r => r?.FileManifest)) is string onlineManifest)
                beatmapSet.RecordOnlineFileManifest(onlineManifest);

            // The same for the difficulties the online set has.
            if (lookupResults.FirstOrDefault(r => r?.SetBeatmapIDs != null && r.BeatmapSetID == beatmapSet.OnlineID) is { } reported)
                beatmapSet.RecordOnlineDifficulties(reported.SetBeatmapIDs!);

            // Only a copy that holds a version's very files came from it. A newer version merely announced must not move the number.
            // The digest cannot tell whose video a copy holds, so with one a known number stays.
            if ((beatmapSet.OnlineVersionNo == null || !beatmapSet.Files.Any(f => SetFileManifest.IsVideo(f.Filename)))
                && lookupResults.Select(r => (r?.VersionNo, r?.FilesDigest)).Distinct().ToArray() is [(int versionNo, string digest)]
                && digest == SetFileManifest.DigestOf(beatmapSet.Files.Select(f => (f.Filename, f.File.Hash)))
                // one whose lookup got no answer can have lost its ID before.
                && beatmapSet.Beatmaps.All(b => b.OnlineID > 0))
                beatmapSet.OnlineVersionNo = versionNo;

            // What is left of a set after a difficulty was deleted in the editor matches too, and is still not what is online.
            bool deletedHere = beatmapSet.Status == BeatmapOnlineStatus.LocallyModified && beatmapSet.LacksAnOnlineDifficulty;

            if (!deletedHere
                && beatmapSet.Beatmaps.All(b => b.MatchesOnlineVersion)
                && lookupResults.All(r => r != null)
                && lookupResults.Select(r => r!.BeatmapSetID).Distinct().Count() == 1)
            {
                var representative = lookupResults.First()!;

                beatmapSet.Status = representative.BeatmapSetStatus ?? BeatmapOnlineStatus.None;
                beatmapSet.DateRanked = representative.DateRanked;
                beatmapSet.DateSubmitted = representative.DateSubmitted;
            }
        }

        /// <summary>
        /// The difficulties whose answer names an online difficulty that is another one's in the set. A renamed difficulty is found by its
        /// ID and a new one under its old name by the filename, and a set with one ID twice cannot be submitted. The difficulty that
        /// already holds the ID keeps it, then one with the online version's checksum, then the first.
        /// </summary>
        private static HashSet<Guid> findClaimedByAnother(BeatmapSetInfo beatmapSet, IReadOnlyList<(BeatmapInfo Beatmap, OnlineBeatmapMetadata? Result)> answers)
        {
            var claimed = new HashSet<Guid>();

            foreach (var group in answers.Where(a => a.Result?.BeatmapID > 0).GroupBy(a => a.Result!.BeatmapID))
            {
                var unanswered = beatmapSet.Beatmaps.AsEnumerable().Where(b => b.OnlineID == group.Key && answers.All(a => a.Beatmap.ID != b.ID));

                Guid owner = group.OrderByDescending(a => a.Beatmap.OnlineID == group.Key)
                                  .ThenByDescending(a => a.Beatmap.MD5Hash == a.Result!.MD5Hash)
                                  .Select(a => (a.Beatmap.ID, Holds: a.Beatmap.OnlineID == group.Key))
                                  .Concat(unanswered.Select(b => (b.ID, Holds: true)))
                                  .OrderByDescending(a => a.Holds)
                                  .First().ID;

                claimed.UnionWith(group.Select(a => a.Beatmap.ID).Where(id => id != owner));
            }

            return claimed;
        }

        /// <summary>
        /// Attempts to retrieve the <see cref="OnlineBeatmapMetadata"/> for the given <paramref name="beatmapInfo"/>.
        /// </summary>
        /// <param name="beatmapInfo">The beatmap to perform the online lookup for.</param>
        /// <param name="preferOnlineFetch">Whether online sources should be preferred for the lookup.</param>
        /// <param name="result">The result of the lookup. Can be <see langword="null"/> if no matching beatmap was found (or the lookup failed).</param>
        /// <returns>
        /// <see langword="true"/> if any of the metadata sources were available and returned a valid <paramref name="result"/>.
        /// <see langword="false"/> if none of the metadata sources were available, or if there was insufficient data to return a valid <paramref name="result"/>.
        /// </returns>
        /// <remarks>
        /// There are two cases wherein this method will return <see langword="false"/>:
        /// <list type="bullet">
        /// <item>If neither the local cache or the API are available to query.</item>
        /// <item>If the API is not available to query, and a positive match was not made in the local cache.</item>
        /// </list>
        /// In either case, the online ID read from the .osu file will be preserved, which may not necessarily be what we want.
        /// TODO: reconsider this if/when a better flow for queueing online retrieval is implemented.
        /// </remarks>
        private bool tryLookup(BeatmapInfo beatmapInfo, bool preferOnlineFetch, out OnlineBeatmapMetadata? result)
        {
            bool useLocalCache = !apiMetadataSource.Available || !preferOnlineFetch;
            if (useLocalCache && localCachedMetadataSource.TryLookup(beatmapInfo, out result))
                return true;

            if (apiMetadataSource.TryLookup(beatmapInfo, out result))
                return true;

            result = null;
            return false;
        }

        public void Dispose()
        {
            apiMetadataSource.Dispose();
            localCachedMetadataSource.Dispose();
        }
    }
}
