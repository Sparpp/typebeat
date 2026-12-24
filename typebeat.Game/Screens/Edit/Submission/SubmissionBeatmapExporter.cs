// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.Database;
using typebeat.Game.IO;
using typebeat.Game.Models;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Storyboards;
using typebeat.Game.Utils;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Screens.Edit.Submission
{
    /// <summary>
    /// Exports a beatmap set for submission, stamping the server-allocated online IDs into each
    /// difficulty. Unlike lazer's submission exporter this re-encodes each <c>.osu</c> through the
    /// ruleset's NATIVE format encoder (the "type!beat file format" with its [Lyrics] section),
    /// the legacy encoder cannot represent [Lyrics] and would destroy the map. All other files
    /// (audio, background, video) are copied byte-for-byte by the base exporter, except a video no
    /// difficulty uses, which is left out: nothing in the editor shows the mapper it is there, and it
    /// counts towards the upload limit. A difficulty still under the lyric import's placeholder creator
    /// is credited to the uploader, the only creator the server takes.
    /// </summary>
    public class SubmissionBeatmapExporter : BeatmapExporter
    {
        private readonly uint beatmapSetId;
        private readonly HashSet<int> allocatedBeatmapIds;
        private readonly Dictionary<Guid, int> assignedBeatmapIds = new Dictionary<Guid, int>();
        private readonly string? uploader;

        public SubmissionBeatmapExporter(Storage storage, PutBeatmapSetResponse putBeatmapSetResponse, string? uploader = null)
            : base(storage)
        {
            this.uploader = uploader;
            beatmapSetId = putBeatmapSetResponse.BeatmapSetId;
            allocatedBeatmapIds = putBeatmapSetResponse.BeatmapIds.Select(id => (int)id).ToHashSet();
        }

        protected override IEnumerable<INamedFileUsage> GetFiles(BeatmapSetInfo model)
        {
            var files = base.GetFiles(model).ToList();

            if (!files.Any(isVideo))
                return files;

            var used = FilesInUse(model);
            return files.Where(f => !isVideo(f) || used.Contains(f.Filename));
        }

        /// <summary>
        /// Which online files the package lacks because this copy of the set never had them, rather than
        /// because the mapper removed them: one the difficulties still name (a set downloaded without its
        /// video names it all the same), and the isolated vocals, which the server may have added since,
        /// as long as the audio they were made from has not changed.
        /// </summary>
        /// <param name="onlineOnly">The online files the package has no file of the same name for.</param>
        /// <param name="packaged">Every file of the package.</param>
        /// <param name="changed">The files of the package that are new or differ from the online ones.</param>
        /// <param name="inUse"><see cref="FilesInUse"/>.</param>
        public static string[] MissingLocally(IReadOnlyCollection<string> onlineOnly, IEnumerable<string> packaged, IReadOnlyCollection<string> changed, IReadOnlySet<string> inUse)
        {
            // A file renamed only by case is packaged under its new name, and the old one goes.
            var local = new HashSet<string>(packaged, StringComparer.OrdinalIgnoreCase);

            bool keepsVocals = !local.Any(VocalsStem.IsStemFileName)
                               && !changed.Concat(onlineOnly).Any(f => isAudio(f) && !VocalsStem.IsStemFileName(f));

            return onlineOnly.Where(f => !local.Contains(f) && (inUse.Contains(f) || (keepsVocals && VocalsStem.IsStemFileName(f)))).ToArray();
        }

        private static bool isAudio(string filename) => SupportedExtensions.AUDIO_EXTENSIONS.Contains(Path.GetExtension(filename).ToLowerInvariant());

        private static bool isVideo(INamedFileUsage file) => SupportedExtensions.VIDEO_EXTENSIONS.Contains(Path.GetExtension(file.Filename).ToLowerInvariant());

        /// <summary>Every file the set's difficulties and storyboards name.</summary>
        public HashSet<string> FilesInUse(BeatmapSetInfo model)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var beatmap in model.Beatmaps)
            {
                used.Add(beatmap.Metadata.AudioFile);
                used.Add(beatmap.Metadata.BackgroundFile);

                if (beatmap.File != null)
                    addStoryboard(beatmap.File);
            }

            foreach (var file in model.Files.Where(f => f.Filename.EndsWith(".osb", StringComparison.OrdinalIgnoreCase)))
                addStoryboard(file);

            return used;

            void addStoryboard(INamedFileUsage file)
            {
                using var stream = base.GetFileContents(model, file);

                if (stream == null)
                    return;

                using var reader = new LineBufferedReader(stream);

                // A standalone .osb has no format header for the decoder to be picked by.
                var storyboard = file.Filename.EndsWith(".osb", StringComparison.OrdinalIgnoreCase)
                    ? new LegacyStoryboardDecoder().Decode(reader)
                    : Decoder.GetDecoder<Storyboard>(reader).Decode(reader);

                foreach (var element in storyboard.Layers.SelectMany(l => l.Elements))
                    used.Add(element.Path);
            }
        }

        protected override Stream? GetFileContents(BeatmapSetInfo model, INamedFileUsage file)
        {
            var beatmapInfo = model.Beatmaps.SingleOrDefault(o => o.Hash == file.File.Hash);

            if (beatmapInfo == null)
                return base.GetFileContents(model, file);

            using var contentStream = base.GetFileContents(model, file);

            if (contentStream == null)
                return null;

            Beatmap beatmap;

            using (var reader = new LineBufferedReader(contentStream))
                beatmap = Decoder.GetDecoder<Beatmap>(reader).Decode(reader);

            // The native format carries the video reference as a storyboard element of the same
            // file; it must be decoded and passed to the encoder or it would be dropped.
            using var storyboardStream = base.GetFileContents(model, file);

            if (storyboardStream == null)
                return null;

            Storyboard storyboard;

            using (var reader = new LineBufferedReader(storyboardStream))
                storyboard = Decoder.GetDecoder<Storyboard>(reader).Decode(reader);

            // The database model is the ID authority: files saved before online submission
            // existed carry no embedded IDs, but the realm-side OnlineID always reflects the
            // last submission.
            beatmap.BeatmapInfo.OnlineID = resolveOnlineId(beatmapInfo);
            beatmap.BeatmapInfo.BeatmapSet = new BeatmapSetInfo { OnlineID = (int)beatmapSetId };

            if (uploader != null && beatmap.Metadata.Author.Username == LyricImportExtensions.PLACEHOLDER_CREATOR)
                beatmap.Metadata.Author = new RealmUser { Username = uploader };

            // Notes for a review of an earlier upload; this is the next one.
            beatmap.ReviewEdits = null;

            var rulesetInstance = beatmapInfo.Ruleset.CreateInstance();

            if (!rulesetInstance.CanEncodeToNativeFormat)
                throw new InvalidOperationException($@"Difficulty ""{beatmapInfo.DifficultyName}"" has no native format encoder to stamp online IDs with.");

            var stream = new MemoryStream();

            using (var sw = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                rulesetInstance.EncodeToNativeFormat(beatmap, storyboard, sw);

            stream.Seek(0, SeekOrigin.Begin);

            return stream;
        }

        /// <summary>
        /// Mirrors lazer's <c>SubmissionBeatmapExporter.MutateBeatmap</c> ID assignment: an ID the
        /// server allocated is kept, an unrecognised positive ID is an error, and IDs minted for
        /// new difficulties are consumed in file order.
        /// </summary>
        private int resolveOnlineId(BeatmapInfo beatmapInfo)
        {
            if (allocatedBeatmapIds.Remove(beatmapInfo.OnlineID))
                return beatmapInfo.OnlineID;

            if (beatmapInfo.OnlineID > 0)
                throw new InvalidOperationException($@"Difficulty ""{beatmapInfo.DifficultyName}"" has BeatmapID {beatmapInfo.OnlineID} that has not been assigned to it by the server!");

            if (allocatedBeatmapIds.Count == 0)
                throw new InvalidOperationException(@"Ran out of new beatmap IDs to assign to unsubmitted beatmaps!");

            int newId = allocatedBeatmapIds.First();
            allocatedBeatmapIds.Remove(newId);
            assignedBeatmapIds[beatmapInfo.ID] = newId;
            return newId;
        }

        /// <summary>
        /// Stores the online IDs the export gave to new difficulties, for an uploaded set whose local copy could not be updated
        /// from the package. Without them the next submission would replace the difficulties online with new ones.
        /// </summary>
        public void StoreAssignedOnlineIds(RealmAccess realm) => realm.Write(r =>
        {
            foreach ((Guid id, int onlineId) in assignedBeatmapIds)
            {
                var beatmap = r.Find<BeatmapInfo>(id);

                if (beatmap?.BeatmapSet?.DeletePending == false && beatmap.OnlineID <= 0)
                    beatmap.OnlineID = onlineId;
            }
        });
    }
}
