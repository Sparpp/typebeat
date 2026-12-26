// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Threading;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets.Objects.Types;

namespace typebeat.Game.Beatmaps
{
    public class BeatmapUpdater : IBeatmapUpdater
    {
        private readonly IWorkingBeatmapCache workingBeatmapCache;

        private readonly BeatmapDifficultyCache difficultyCache;

        private readonly BeatmapUpdaterMetadataLookup metadataLookup;

        private const int update_queue_request_concurrency = 4;

        private readonly ThreadedTaskScheduler updateScheduler = new ThreadedTaskScheduler(update_queue_request_concurrency, nameof(BeatmapUpdaterMetadataLookup));

        public BeatmapUpdater(IWorkingBeatmapCache workingBeatmapCache, BeatmapDifficultyCache difficultyCache, IAPIProvider api, Storage storage)
        {
            this.workingBeatmapCache = workingBeatmapCache;
            this.difficultyCache = difficultyCache;

            metadataLookup = new BeatmapUpdaterMetadataLookup(api, storage);
        }

        public void Queue(Live<BeatmapSetInfo> beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst)
        {
            Logger.Log($"Queueing change for local beatmap {beatmapSet}");
            Task.Factory.StartNew(() => beatmapSet.PerformRead(b => Process(b, lookupScope)), CancellationToken.None, TaskCreationOptions.HideScheduler | TaskCreationOptions.RunContinuationsAsynchronously,
                updateScheduler);
        }

        public void Process(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst) => process(beatmapSet, lookupScope, null);

        public void LookUpAhead(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope)
        {
            if (lookupScope != MetadataLookupScope.None)
                metadataLookup.LookUpAhead(beatmapSet, lookupScope == MetadataLookupScope.OnlineFirst);
        }

        public void ProcessDifficulties(BeatmapSetInfo beatmapSet, IReadOnlySet<Guid> difficulties) => process(beatmapSet, MetadataLookupScope.None, difficulties);

        private void process(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope, IReadOnlySet<Guid>? difficulties)
        {
            // Outside of the write (unless the caller is in one already): every other write waits for that one, and this waits for the server.
            var onlineMetadata = lookupScope == MetadataLookupScope.None ? null : metadataLookup.LookUp(beatmapSet, lookupScope == MetadataLookupScope.OnlineFirst);

            beatmapSet.Realm!.Write(_ =>
            {
                // Deleted while the server was asked.
                if (!beatmapSet.IsValid)
                    return;

                // Before we use below, we want to invalidate.
                workingBeatmapCache.Invalidate(beatmapSet);

                if (onlineMetadata != null)
                    metadataLookup.Apply(beatmapSet, onlineMetadata);

                foreach (BeatmapInfo beatmap in beatmapSet.Beatmaps)
                {
                    if (difficulties?.Contains(beatmap.ID) == false)
                        continue;

                    var working = workingBeatmapCache.GetWorkingBeatmap(beatmap);

                    difficultyCache.Invalidate(beatmap, working.BeatmapInfo);

                    var ruleset = working.BeatmapInfo.Ruleset.CreateInstance();
                    var calculator = ruleset.CreateDifficultyCalculator(working);

                    try
                    {
                        beatmap.StarRating = calculator.Calculate().StarRating;
                    }
                    catch (InvalidOperationException e)
                    {
                        // Not a reason to refuse a save or an import: a map with over 30 minutes of lyrics has no rating but
                        // can be played.
                        beatmap.StarRating = -1;
                        Logger.Log($"Failed to calculate the star rating of {beatmap}: {e.Message}");
                    }

                    beatmap.UpdateStatisticsFromBeatmap(working.Beatmap);

                    // Typing pace and intro beatdrop, stored for song select (see StoredBeatmapFacts).
                    // Import and editor save both land here, so this is where a changed map re-derives them.
                    // Also stamps what the file states of its language, gain and lyric font onto the row, AFTER
                    // the metadata lookup above, so a language the file states wins over the server's.
                    try
                    {
                        StoredBeatmapFacts.Apply(beatmap, working);
                    }
                    catch (Exception e)
                    {
                        // Back to "unprocessed": readers that can decode fall back to it, and the background
                        // pass retries it, as it does a star rating that failed to calculate.
                        StoredBeatmapFacts.MarkUnprocessed(beatmap);
                        Logger.Log($"Failed to compute stored typing facts for {beatmap}: {e.Message}");
                    }
                }

                // And invalidate again afterwards as re-fetching the most up-to-date database metadata will be required.
                workingBeatmapCache.Invalidate(beatmapSet);
            });
        }

        public void ProcessObjectCounts(BeatmapInfo beatmapInfo, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst)
        {
            beatmapInfo.Realm!.Write(_ =>
            {
                // Before we use below, we want to invalidate.
                workingBeatmapCache.Invalidate(beatmapInfo);

                var working = workingBeatmapCache.GetWorkingBeatmap(beatmapInfo);
                var beatmap = working.Beatmap;

                beatmapInfo.EndTimeObjectCount = beatmap.HitObjects.Count(h => h is IHasDuration);
                beatmapInfo.TotalObjectCount = beatmap.HitObjects.Count;

                // And invalidate again afterwards as re-fetching the most up-to-date database metadata will be required.
                workingBeatmapCache.Invalidate(beatmapInfo);
            });
        }

        #region Implementation of IDisposable

        public void Dispose()
        {
            if (metadataLookup.IsNotNull())
                metadataLookup.Dispose();

            if (updateScheduler.IsNotNull())
                updateScheduler.Dispose();
        }

        #endregion
    }
}
