// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Database;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// Handles all processing required to ensure a local beatmap is in a consistent state with any changes.
    /// </summary>
    public interface IBeatmapUpdater : IDisposable
    {
        /// <summary>
        /// Queue a beatmap for background processing.
        /// </summary>
        /// <param name="beatmapSet">The managed beatmap set to update. A transaction will be opened to apply changes.</param>
        /// <param name="lookupScope">The preferred scope to use for metadata lookup.</param>
        void Queue(Live<BeatmapSetInfo> beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst);

        /// <summary>
        /// Asks the server about a set that is not in the database yet, so that the next <see cref="Process"/> of it does not have to.
        /// </summary>
        /// <param name="beatmapSet">The set that is about to be imported.</param>
        /// <param name="lookupScope">The preferred scope to use for metadata lookup.</param>
        void LookUpAhead(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope)
        {
        }

        /// <summary>
        /// Run all processing on a beatmap immediately.
        /// </summary>
        /// <param name="beatmapSet">The managed beatmap set to update. A transaction will be opened to apply changes.</param>
        /// <param name="lookupScope">The preferred scope to use for metadata lookup.</param>
        void Process(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst);

        /// <summary>
        /// Run all processing but the metadata lookup on some difficulties of a set immediately.
        /// </summary>
        /// <param name="beatmapSet">The managed beatmap set to update. A transaction will be opened to apply changes.</param>
        /// <param name="difficulties">The IDs of the difficulties to process.</param>
        void ProcessDifficulties(BeatmapSetInfo beatmapSet, IReadOnlySet<Guid> difficulties) => Process(beatmapSet, MetadataLookupScope.None);

        /// <summary>
        /// Runs a subset of processing focused on updating any cached beatmap object counts.
        /// </summary>
        /// <param name="beatmapInfo">The managed beatmap to update. A transaction will be opened to apply changes.</param>
        /// <param name="lookupScope">The preferred scope to use for metadata lookup.</param>
        void ProcessObjectCounts(BeatmapInfo beatmapInfo, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst);
    }
}
