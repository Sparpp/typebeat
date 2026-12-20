// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Rulesets.Mods;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// Facts about a difficulty that live in its FILE but are stored on its realm row
    /// (<see cref="BeatmapInfo.TargetWpm"/> and <see cref="BeatmapInfo.HasIntroBeatdrop"/>, realm schema 59,
    /// <see cref="BeatmapInfo.AverageWpm"/>, schema 69, and <see cref="BeatmapInfo.FreestylePercentage"/>, schema 70), so
    /// song select can group and filter the whole library by them without decoding a single map.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WRITTEN wherever the map is decoded anyway: at import and on every editor save (both go through
    /// <see cref="BeatmapUpdater.Process"/>, beside the star rating), and by the background pass that fills missing
    /// star ratings (<c>BackgroundDataStoreProcessor</c>), which is also what backfills a library that predates
    /// schema 59, 69 or 70.
    /// </para>
    /// <para>
    /// THE UNPROCESSED MARKER is <see cref="BeatmapInfo.TargetWpm"/> &lt; 0 (<see cref="UNPROCESSED"/>), and it gates
    /// it and the beatdrop: a bool has no sentinel, so <see cref="BeatmapInfo.HasIntroBeatdrop"/> is only trusted on a row
    /// whose WPM is non-negative. <see cref="BeatmapInfo.AverageWpm"/> and <see cref="BeatmapInfo.FreestylePercentage"/> are
    /// their own markers, so a row from before schema 69 or 70
    /// keeps the others while it waits for them. All are always written together, and a processed map with nothing typeable
    /// stores 0 rather than -1, so a genuinely paceless map is not re-queued on every startup. A map whose pace
    /// cannot be computed at all (its conversion throws) keeps -1 and is retried, exactly like a star rating that
    /// failed to calculate. Readers that can afford a decode (the context menu toggle, the intro) fall back to one
    /// for an unprocessed row; song select's grouping cannot, so it reads an unprocessed row as "no beatdrop" and
    /// its WPM as unknown until the background pass reaches it.
    /// </para>
    /// <para>
    /// THE FILE'S OWN METADATA rides the same two write points (<see cref="StampFileMetadata"/>): type!beat's
    /// additions to the .osu metadata (<see cref="BeatmapMetadata.Language"/>, <see cref="BeatmapMetadata.AudioGain"/>,
    /// <see cref="BeatmapMetadata.LyricFont"/>, <see cref="BeatmapMetadata.LyricFontFile"/>) were for a while never
    /// copied onto the realm row at import, so every library installed before realm schema 60 holds the defaults
    /// for maps whose files state otherwise. Schema 60 marks every row unprocessed, and the pass that re-derives the
    /// facts above heals the metadata from the same decode.
    /// </para>
    /// </remarks>
    public static class StoredBeatmapFacts
    {
        /// <summary>
        /// <see cref="BeatmapInfo.TargetWpm"/> for a row whose facts have not been computed (the <see cref="BeatmapInfo.StarRating"/> sentinel).
        /// </summary>
        public const double UNPROCESSED = -1;

        /// <summary>
        /// Whether a row's stored facts can be trusted. See the class remarks.
        /// </summary>
        public static bool IsProcessed(BeatmapInfo beatmap) => beatmap.TargetWpm >= 0;

        /// <summary>
        /// Computes the facts from a decoded map: the target and average WPM at rate 1.0 with no mods, how much of it is
        /// freestyle, and whether it declares an intro beatdrop. Throws if the map cannot be converted; the caller decides what
        /// a failure means.
        /// </summary>
        public static (double TargetWpm, double AverageWpm, double FreestylePercentage, bool HasIntroBeatdrop) Compute(IWorkingBeatmap working)
        {
            bool hasIntroBeatdrop = working.Beatmap.IntroBeatdropTime != null;

            var playable = working.GetPlayableBeatmap(working.BeatmapInfo.Ruleset, Array.Empty<Mod>()) as IHasTypingPace;
            var pace = playable?.GetTypingPace();

            return (storable(pace?.TargetWpm), storable(pace?.AverageWpm), storable(playable?.GetFreestylePercentage()), hasIntroBeatdrop);

            // Never let a degenerate figure read as the unprocessed marker (or poison a bucket).
            static double storable(double? figure) => figure is double value && double.IsFinite(value) && value > 0 ? value : 0;
        }

        /// <summary>
        /// Marks <paramref name="beatmap"/>'s facts as not computed, for the background pass to fill in.
        /// </summary>
        public static void MarkUnprocessed(BeatmapInfo beatmap)
        {
            beatmap.TargetWpm = UNPROCESSED;
            beatmap.AverageWpm = UNPROCESSED;
            beatmap.FreestylePercentage = UNPROCESSED;
            beatmap.HasIntroBeatdrop = false;
        }

        /// <summary>
        /// Writes the facts onto <paramref name="beatmap"/> (a live realm row inside a write, or a detached copy),
        /// after stamping the file's own metadata onto it (<see cref="StampFileMetadata"/>). The stamp goes first so
        /// that a map whose facts fail to compute still gets its declared language.
        /// </summary>
        public static void Apply(BeatmapInfo beatmap, IWorkingBeatmap working)
        {
            StampFileMetadata(beatmap.Metadata, working.Beatmap.Metadata);

            (beatmap.TargetWpm, beatmap.AverageWpm, beatmap.FreestylePercentage, beatmap.HasIntroBeatdrop) = Compute(working);
        }

        /// <summary>
        /// Copies what the FILE (<paramref name="decoded"/>, a freshly decoded map's metadata) states of type!beat's
        /// metadata additions onto a realm row's <paramref name="stored"/> metadata: every field the file sets to
        /// something other than its default
        /// replaces the stored value, and a field the file leaves at its default leaves the stored value alone.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A default in the file is "the file does not say", not "the file says default", because the encoders
        /// write no line at all for a default. That asymmetry is what keeps two other writers intact: the online
        /// lookup (<see cref="BeatmapUpdaterMetadataLookup"/>) fills <see cref="BeatmapMetadata.Language"/> from
        /// the server for the oldest sets, uploaded before the Language line existed, and the next decode of that
        /// line-less file must not wipe it back to unspecified; and an editor save that returns a field to its
        /// default already wrote the default onto the row itself.
        /// </para>
        /// <para>
        /// A value the file DOES state wins over whatever the row holds, including a language the lookup filled
        /// from the server: the mapper's own declaration is the authority, and it makes the result independent
        /// of whether the lookup or this stamp runs first.
        /// </para>
        /// </remarks>
        /// <returns>Whether anything on <paramref name="stored"/> changed.</returns>
        public static bool StampFileMetadata(BeatmapMetadata stored, BeatmapMetadata decoded)
        {
            bool changed = false;

            // The whole language list (backlog 472), compared as its stored text: a file that adds a second language to
            // a map keeps the same primary, so comparing Language would miss the change. Empty is "the file does not say".
            if (decoded.LanguageIDs.Length > 0 && stored.LanguageIDs != decoded.LanguageIDs)
            {
                stored.LanguageIDs = decoded.LanguageIDs;
                changed = true;
            }

            // Exact comparison on purpose: the decoder hands back exactly DEFAULT_AUDIO_GAIN when the line is
            // absent, and any value that differs by any amount was written by a mapper.
            if (decoded.AudioGain != BeatmapMetadata.DEFAULT_AUDIO_GAIN && stored.AudioGain != decoded.AudioGain)
            {
                stored.AudioGain = decoded.AudioGain;
                changed = true;
            }

            if (!string.IsNullOrEmpty(decoded.LyricFont) && stored.LyricFont != decoded.LyricFont)
            {
                stored.LyricFont = decoded.LyricFont;
                changed = true;
            }

            if (!string.IsNullOrEmpty(decoded.LyricFontFile) && stored.LyricFontFile != decoded.LyricFontFile)
            {
                stored.LyricFontFile = decoded.LyricFontFile;
                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// Whether any of a set's difficulties declares an intro beatdrop, as far as the STORED facts can say:
        /// <c>true</c> as soon as one processed difficulty does, <c>false</c> when every difficulty is processed and
        /// none does, and <c>null</c> when no processed difficulty does but at least one is unprocessed (the caller
        /// must decode, or, if it cannot, treat that as <c>false</c>).
        /// </summary>
        public static bool? AnyIntroBeatdrop(IEnumerable<BeatmapInfo> difficulties)
        {
            bool anyUnprocessed = false;

            foreach (var beatmap in difficulties)
            {
                if (!IsProcessed(beatmap))
                {
                    anyUnprocessed = true;
                    continue;
                }

                if (beatmap.HasIntroBeatdrop)
                    return true;
            }

            return anyUnprocessed ? null : false;
        }
    }
}
