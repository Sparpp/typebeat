// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.Collections;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.IO;
using typebeat.Game.IO.Archives;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Objects.Types;
using Realms;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// Handles the storage and retrieval of Beatmaps/WorkingBeatmaps.
    /// </summary>
    public class BeatmapImporter : RealmArchiveModelImporter<BeatmapSetInfo>
    {
        public override IEnumerable<string> HandledExtensions => new[] { ".osz", ".typb" };

        protected override string[] HashableFileTypes => TypeBeatFileExtensions.DIFFICULTIES;

        /// <summary>Asks the server about a set that is about to be imported, so that <see cref="ProcessBeatmap"/> does not wait for it inside the import's write.</summary>
        public ProcessBeatmapDelegate? LookUpMetadata { private get; set; }

        public ProcessBeatmapDelegate? ProcessBeatmap { private get; set; }

        public BeatmapImporter(Storage storage, RealmAccess realm)
            : base(storage, realm)
        {
        }

        public override async Task<Live<BeatmapSetInfo>?> ImportAsUpdate(ProgressNotification notification, ImportTask importTask, BeatmapSetInfo original)
        {
            var originalDateAdded = original.DateAdded;

            Guid originalId = original.ID;

            var imported = await Import(notification, new[] { importTask }).ConfigureAwait(false);

            if (!imported.Any())
                return null;

            Debug.Assert(imported.Count() == 1);

            var first = imported.First();

            // If there were no changes, ensure we don't accidentally nuke ourselves.
            if (first.ID == originalId)
            {
                first.PerformWrite(s =>
                {
                    // Transfer local values which should be persisted across a beatmap update.
                    s.DateAdded = originalDateAdded;

                    // A submission with nothing changed lands here, and has to be looked up again.
                    s.KeepsOnlineIds = false;

                    // The record can be from before vocals were added in the editor.
                    s.RecordLocalFileManifest();

                    // Re-run processing even in this case. We might have outdated metadata.
                    ProcessBeatmap?.Invoke(s, MetadataLookupScope.OnlineFirst);
                });
                return first;
            }

            first.PerformWrite(updated =>
            {
                try
                {
                    var realm = updated.Realm;

                    // Re-fetch as we are likely on a different thread.
                    original = realm!.Find<BeatmapSetInfo>(originalId)!;

                    // Generally the import process will do this for us if the OnlineIDs match,
                    // but that isn't a guarantee (ie. if the .osu file doesn't have OnlineIDs populated).
                    original.DeletePending = true;

                    // Transfer local values which should be persisted across a beatmap update.
                    updated.DateAdded = originalDateAdded;
                    updated.IntroPoolInclusion = original.IntroPoolInclusion;
                    updated.AlignerVocalMode = original.AlignerVocalMode;

                    transferCollectionReferences(realm, original, updated);
                    transferUserData(original, updated);

                    // The files the update just downloaded are in this set's file list; record their
                    // manifest so the (detached) set the carousel holds reads the offer as cleared (see
                    // BeatmapSetInfo.LocalFileManifest). The changed branch builds a NEW set object, so
                    // the old set's value does not carry over here.
                    updated.RecordLocalFileManifest();

                    // The importer can hand back an earlier copy, without a lookup. One that kept its online IDs needs it.
                    if (updated.KeepsOnlineIds)
                    {
                        updated.KeepsOnlineIds = false;
                        ProcessBeatmap?.Invoke(updated, MetadataLookupScope.OnlineFirst);
                    }

                    foreach (var beatmap in original.Beatmaps.ToArray())
                    {
                        var updatedBeatmap = updated.Beatmaps.FirstOrDefault(b => b.Hash == beatmap.Hash);

                        if (updatedBeatmap != null)
                        {
                            // If the updated beatmap matches an existing one, transfer any user data across..
                            if (beatmap.Scores.Any())
                            {
                                Logger.Log($"Transferring {beatmap.Scores.Count()} scores for unchanged difficulty \"{beatmap}\"", LoggingTarget.Database);

                                foreach (var score in beatmap.Scores)
                                    score.BeatmapInfo = updatedBeatmap;
                            }

                            // ..then nuke the old beatmap completely.
                            // this is done instead of a soft deletion to avoid a user potentially creating weird
                            // interactions, like restoring the outdated beatmap then updating a second time
                            // (causing user data to be wiped).
                            original.Beatmaps.Remove(beatmap);

                            realm.Remove(beatmap.Metadata);
                            realm.Remove(beatmap);
                        }
                        else
                        {
                            // If the beatmap differs in the original, leave it in a soft-deleted state but reset online info.
                            // This caters to the case where a user has made modifications they potentially want to restore,
                            // but after restoring we want to ensure it can't be used to trigger an update of the beatmap.
                            beatmap.ResetOnlineInfo();
                        }
                    }

                    // If the original has no beatmaps left, delete the set as well.
                    if (!original.Beatmaps.Any())
                        realm.Remove(original);

                    Logger.Log($"Beatmap \"{updated}\" update completed successfully", LoggingTarget.Database);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"Failed to update beatmap \"{updated}\"", LoggingTarget.Database);
                    throw;
                }
            });

            return first;
        }

        /// <summary>
        /// Carries over what the user did with each difficulty. One whose file the update changed is found by its name, as in
        /// <see cref="transferCollectionReferences"/>, and starts without the offset: the update may have moved its timing.
        /// </summary>
        private static void transferUserData(BeatmapSetInfo original, BeatmapSetInfo updated)
        {
            foreach (var beatmap in original.Beatmaps)
            {
                var unchanged = updated.Beatmaps.FirstOrDefault(b => b.Hash == beatmap.Hash);
                var target = unchanged ?? updated.Beatmaps.FirstOrDefault(b => b.DifficultyName == beatmap.DifficultyName);

                if (target == null)
                    continue;

                target.Hidden = beatmap.Hidden;
                target.LastPlayed = beatmap.LastPlayed;
                target.EditorTimestamp = beatmap.EditorTimestamp;

                if (unchanged != null)
                    target.UserSettings.Offset = beatmap.UserSettings.Offset;
            }

            // The update may have removed the only difficulty that was still shown.
            if (updated.Beatmaps.All(b => b.Hidden))
                updated.Beatmaps.ForEach(b => b.Hidden = false);
        }

        private static void transferCollectionReferences(Realm realm, BeatmapSetInfo original, BeatmapSetInfo updated)
        {
            // First check if every beatmap in the original set is in any collections.
            // In this case, we will assume they also want any newly added difficulties added to the collection.
            foreach (var c in realm.All<BeatmapCollection>())
            {
                if (original.Beatmaps.Select(b => b.MD5Hash).All(c.BeatmapMD5Hashes.Contains))
                {
                    foreach (var b in original.Beatmaps)
                        c.BeatmapMD5Hashes.Remove(b.MD5Hash);

                    foreach (var b in updated.Beatmaps)
                        c.BeatmapMD5Hashes.Add(b.MD5Hash);
                }
            }

            // Handle collections using permissive difficulty name to track difficulties.
            foreach (var originalBeatmap in original.Beatmaps)
            {
                updated.Beatmaps
                       .FirstOrDefault(b => b.DifficultyName == originalBeatmap.DifficultyName)?
                       .TransferCollectionReferences(realm, originalBeatmap.MD5Hash);
            }
        }

        protected override bool ShouldDeleteArchive(string path) => HandledExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        protected override void Prepare(BeatmapSetInfo beatmapSet, ArchiveReader? archive, Realm realm, ImportParameters parameters)
        {
            base.Prepare(beatmapSet, archive, realm, parameters);

            if (archive != null)
                beatmapSet.Beatmaps.AddRange(createBeatmapDifficulties(beatmapSet, realm));

            // A copy that is here already is most likely kept, and then nothing has to be asked.
            if (LookUpMetadata == null || CheckForExisting(beatmapSet, realm) != null)
                return;

            // The question names each difficulty's file, and its online ID unless another set has it.
            foreach (BeatmapInfo b in beatmapSet.Beatmaps)
                b.BeatmapSet = beatmapSet;

            validateOnlineIds(beatmapSet, realm);
            LookUpMetadata.Invoke(beatmapSet, lookupScopeFor(parameters));
        }

        private static MetadataLookupScope lookupScopeFor(ImportParameters parameters) => parameters.Batch ? MetadataLookupScope.LocalCacheFirst : MetadataLookupScope.OnlineFirst;

        protected override void Populate(BeatmapSetInfo beatmapSet, ArchiveReader? archive, Realm realm, CancellationToken cancellationToken = default)
        {
            beatmapSet.DateAdded = getDateAdded(archive);

            foreach (BeatmapInfo b in beatmapSet.Beatmaps)
            {
                b.BeatmapSet = beatmapSet;

                // ensure we aren't trying to add a new ruleset to the database
                // this can happen in tests, mostly
                if (!b.Ruleset.IsManaged)
                    b.Ruleset = realm.Find<RulesetInfo>(b.Ruleset.ShortName) ?? throw new ArgumentNullException(nameof(b.Ruleset));
            }

            validateOnlineIds(beatmapSet, realm);

            bool hadOnlineIDs = beatmapSet.Beatmaps.Any(b => b.OnlineID > 0);

            // TODO: this may no longer be valid as we aren't doing an online population at this point.
            // ensure at least one beatmap was able to retrieve or keep an online ID, else drop the set ID.
            if (hadOnlineIDs && !beatmapSet.Beatmaps.Any(b => b.OnlineID > 0))
            {
                if (beatmapSet.OnlineID > 0)
                {
                    beatmapSet.OnlineID = -1;
                    LogForModel(beatmapSet, "Disassociating beatmap set ID due to loss of all beatmap IDs");
                }
            }
        }

        protected override void PreImport(BeatmapSetInfo beatmapSet, Realm realm)
        {
            // We are about to import a new beatmap. Before doing so, ensure that no other set shares the online IDs used by the new one.
            // Note that this means if the previous beatmap is restored by the user, it will no longer be linked to its online IDs.
            // If this is ever an issue, we can consider marking as pending delete but not resetting the IDs (but care will be required for
            // beatmaps, which don't have their own `DeletePending` state).

            if (beatmapSet.OnlineID > 0)
            {
                // Required local for iOS. Will cause runtime crash if inlined.
                int onlineId = beatmapSet.OnlineID;

                // OnlineID should really be unique, but to avoid catastrophic failure let's iterate just to be sure.
                foreach (var existingSetWithSameOnlineID in realm.All<BeatmapSetInfo>().Where(b => b.OnlineID == onlineId))
                {
                    existingSetWithSameOnlineID.DeletePending = true;
                    existingSetWithSameOnlineID.OnlineID = -1;

                    foreach (var b in existingSetWithSameOnlineID.Beatmaps)
                        b.ResetOnlineInfo();

                    LogForModel(beatmapSet, $"Found existing beatmap set with same OnlineID ({beatmapSet.OnlineID}). It will be disassociated and marked for deletion.");
                }
            }
        }

        protected override void PostImport(BeatmapSetInfo model, Realm realm, ImportParameters parameters)
        {
            base.PostImport(model, realm, parameters);

            // Scores are stored separately from beatmaps, and persist even when a beatmap is modified or deleted.
            // Let's reattach any matching scores that exist in the database, based on hash.
            foreach (BeatmapInfo beatmap in model.Beatmaps)
            {
                beatmap.UpdateLocalScores(realm);
            }

            // Record the local file manifest while the MANAGED set is in hand (its file list is
            // populated here; it is stripped on detach, which is what the carousel/predicate sees).
            // Covers a fresh import; both branches of ImportAsUpdate record it themselves.
            model.RecordLocalFileManifest();

            ProcessBeatmap?.Invoke(model, lookupScopeFor(parameters));
        }

        private void validateOnlineIds(BeatmapSetInfo beatmapSet, Realm realm)
        {
            var beatmapIds = beatmapSet.Beatmaps.Where(b => b.OnlineID > 0).Select(b => b.OnlineID).ToList();

            // ensure all IDs are unique
            if (beatmapIds.GroupBy(b => b).Any(g => g.Count() > 1))
            {
                LogForModel(beatmapSet, "Found non-unique IDs, resetting...");
                resetIds();
                return;
            }

            // find any existing beatmaps in the database that have matching online ids
            List<BeatmapInfo> existingBeatmaps = new List<BeatmapInfo>();

            foreach (int id in beatmapIds)
                existingBeatmaps.AddRange(realm.All<BeatmapInfo>().Where(b => b.OnlineID == id));

            // an earlier copy of this same set gives its IDs up in PreImport. the new copy keeps the ones in its files, so it stays linked
            // when the lookup gets no answer, and the reprocess pass looks it up again.
            if (beatmapSet.OnlineID > 0)
                existingBeatmaps.RemoveAll(b => b.BeatmapSet?.OnlineID == beatmapSet.OnlineID);

            if (existingBeatmaps.Any())
            {
                // reset the import ids (to force a re-fetch) *unless* they match the candidate CheckForExisting set.
                // we can ignore the case where the new ids are contained by the CheckForExisting set as it will either be used (import skipped) or deleted.

                var existing = CheckForExisting(beatmapSet, realm);

                if (existing == null || existingBeatmaps.Any(b => !existing.Beatmaps.Contains(b)))
                {
                    LogForModel(beatmapSet, "Found existing import with online IDs already, resetting...");
                    resetIds();
                }
            }

            void resetIds() => beatmapSet.Beatmaps.ForEach(b => b.ResetOnlineInfo());
        }

        protected override bool CanSkipImport(BeatmapSetInfo existing, BeatmapSetInfo import)
        {
            if (!base.CanSkipImport(existing, import))
                return false;

            return existing.Beatmaps.Any(b => b.OnlineID > 0);
        }

        protected override bool CanReuseExisting(BeatmapSetInfo existing, BeatmapSetInfo import)
        {
            if (!base.CanReuseExisting(existing, import))
                return false;

            var existingIds = existing.Beatmaps.Select(b => b.OnlineID).Order();
            var importIds = import.Beatmaps.Select(b => b.OnlineID).Order();

            // force re-import if we are not in a sane state.
            return existing.OnlineID == import.OnlineID && existingIds.SequenceEqual(importIds);
        }

        protected override void UndeleteForReuse(BeatmapSetInfo existing)
        {
            if (!existing.DeletePending)
                return;

            base.UndeleteForReuse(existing);
            existing.DateAdded = DateTimeOffset.UtcNow;
        }

        public override string HumanisedModelName => "beatmap";

        protected override BeatmapSetInfo? CreateModel(ArchiveReader reader, ImportParameters parameters)
        {
            // let's make sure there are actually .osu files to import.
            string? mapName = reader.Filenames.FirstOrDefault(TypeBeatFileExtensions.IsDifficulty);

            if (string.IsNullOrEmpty(mapName))
            {
                Logger.Log($"No beatmap files found in the beatmap archive ({reader.Name}).", LoggingTarget.Database);
                return null;
            }

            Beatmap beatmap;

            using (var stream = new LineBufferedReader(reader.GetStream(mapName)))
            {
                if (stream.PeekLine() == null)
                {
                    Logger.Log($"No content found in first difficulty file of beatmap archive ({reader.Name} / {mapName})", LoggingTarget.Database);
                    return null;
                }

                beatmap = Decoder.GetDecoder<Beatmap>(stream).Decode(stream);
            }

            return new BeatmapSetInfo
            {
                OnlineID = beatmap.BeatmapInfo.BeatmapSet?.OnlineID ?? -1,
            };
        }

        /// <summary>
        /// Determine the date a given beatmapset has been added to the game.
        /// For legacy imports, we can use the oldest file write time for any `.osu` file in the directory.
        /// For any other import types, use "now".
        /// </summary>
        private DateTimeOffset getDateAdded(ArchiveReader? reader)
        {
            DateTimeOffset dateAdded = DateTimeOffset.UtcNow;

            if (reader is DirectoryArchiveReader legacyReader)
            {
                var beatmaps = reader.Filenames.Where(TypeBeatFileExtensions.IsDifficulty);

                dateAdded = File.GetLastWriteTimeUtc(legacyReader.GetFullPath(beatmaps.First()));

                foreach (string beatmapName in beatmaps)
                {
                    var currentDateAdded = File.GetLastWriteTimeUtc(legacyReader.GetFullPath(beatmapName));

                    if (currentDateAdded < dateAdded)
                        dateAdded = currentDateAdded;
                }
            }

            return dateAdded;
        }

        /// <summary>
        /// Create all required <see cref="BeatmapInfo"/>s for the provided archive.
        /// </summary>
        private List<BeatmapInfo> createBeatmapDifficulties(BeatmapSetInfo beatmapSet, Realm realm)
        {
            var beatmaps = new List<BeatmapInfo>();

            // stable appears to ignore `.osu` files which are not placed at the top level of the beatmap archive.
            // the logic that achieves this is very difficult to make sense of, but appears to be located somewhere around
            // https://github.com/peppy/osu-stable-reference/blob/67795dba3c308e7d0493b296149dcb073ca47ecb/type!beat/GameplayElements/Beatmaps/BeatmapManager.cs#L207-L208
            // only testing the `/` path separator character is sufficient as `RealmNamedFileUsage`s are normalised to use the front slash unix path separator convention
            foreach (var file in beatmapSet.Files.Where(f => !f.Filename.Contains('/') && TypeBeatFileExtensions.IsDifficulty(f.Filename)))
            {
                using (var memoryStream = new MemoryStream(Files.Store.Get(file.File.GetStoragePath()))) // we need a memory stream so we can seek
                {
                    var decoded = DecodeBeatmapFile(memoryStream, file.Filename,
                        id => realm.All<RulesetInfo>().FirstOrDefault(r => r.OnlineID == id),
                        reason => LogForModel(beatmapSet, reason));

                    if (decoded == null)
                        continue;

                    if (beatmaps.Any(b => b.Hash == decoded.BeatmapInfo.Hash))
                    {
                        LogForModel(beatmapSet, $"Skipping import of {file.Filename} due to duplicate file content.");
                        continue;
                    }

                    beatmaps.Add(decoded.BeatmapInfo);
                }
            }

            if (!beatmaps.Any())
                throw new ArgumentException("No valid beatmap files found in the beatmap archive.");

            return beatmaps;
        }

        /// <summary>
        /// One <c>.osu</c> file decoded into a new, unmanaged <see cref="BeatmapInfo"/>, beside the map it was decoded from.
        /// </summary>
        public sealed record DecodedBeatmapFile(BeatmapInfo BeatmapInfo, IBeatmap Beatmap);

        /// <summary>
        /// Decodes one <c>.osu</c> file into a new, unmanaged <see cref="BeatmapInfo"/> holding what the file states: the
        /// ruleset, the difficulty settings, the metadata, the difficulty name, the online id, the beat divisor, the object
        /// counts, and the file's SHA-256 (<see cref="BeatmapInfo.Hash"/>) and MD5. The importer builds every difficulty
        /// through this, and so does anything that makes a difficulty from a file without importing it (the editor's
        /// review copy), so the two cannot read a file differently.
        /// </summary>
        /// <param name="file">The whole file. It is read from the start and left open.</param>
        /// <param name="filename">The file's name, for the reason a file is skipped.</param>
        /// <param name="rulesetByOnlineId">The local ruleset with the file's ruleset id. A file whose ruleset is missing or
        /// unavailable is skipped.</param>
        /// <param name="skipped">Told why a file was skipped.</param>
        /// <returns>Null when the file is empty or its ruleset is not available locally.</returns>
        public static DecodedBeatmapFile? DecodeBeatmapFile(MemoryStream file, string filename, Func<int, RulesetInfo?> rulesetByOnlineId, Action<string>? skipped = null)
        {
            IBeatmap decoded;

            file.Seek(0, SeekOrigin.Begin);

            using (var lineReader = new LineBufferedReader(file, true))
            {
                if (lineReader.PeekLine() == null)
                {
                    skipped?.Invoke($"No content found in beatmap file {filename}.");
                    return null;
                }

                decoded = Decoder.GetDecoder<Beatmap>(lineReader).Decode(lineReader);
            }

            string hash = file.ComputeSHA2Hash();

            var decodedInfo = decoded.BeatmapInfo;
            var decodedDifficulty = decodedInfo.Difficulty;

            var ruleset = rulesetByOnlineId(decodedInfo.Ruleset.OnlineID);

            if (ruleset?.Available != true)
            {
                skipped?.Invoke($"Skipping import of {filename} due to missing local ruleset {decodedInfo.Ruleset.OnlineID}.");
                return null;
            }

            var difficulty = new BeatmapDifficulty
            {
                DrainRate = decodedDifficulty.DrainRate,
                CircleSize = decodedDifficulty.CircleSize,
                OverallDifficulty = decodedDifficulty.OverallDifficulty,
                ApproachRate = decodedDifficulty.ApproachRate,
                SliderMultiplier = decodedDifficulty.SliderMultiplier,
                SliderTickRate = decodedDifficulty.SliderTickRate
            };

            var metadata = new BeatmapMetadata
            {
                Title = decoded.Metadata.Title,
                TitleUnicode = decoded.Metadata.TitleUnicode,
                Artist = decoded.Metadata.Artist,
                ArtistUnicode = decoded.Metadata.ArtistUnicode,
                Author =
                {
                    OnlineID = decoded.Metadata.Author.OnlineID,
                    Username = decoded.Metadata.Author.Username
                },
                Source = decoded.Metadata.Source,
                Tags = decoded.Metadata.Tags,
                PreviewTime = decoded.Metadata.PreviewTime,
                AudioFile = decoded.Metadata.AudioFile,
                BackgroundFile = decoded.Metadata.BackgroundFile,
                // type!beat's own [Metadata]/[General] additions. This copy is field by field, so a
                // field missing here is not merely late: every imported row reads its default for
                // good, and song select's language grouping, the set overlay and anything else that
                // reads realm metadata sees "not chosen" for a map whose file says otherwise.
                // UserTags is the one decoder-free field (filled from online lookups).
                // The whole language list (backlog 472), through its stored text so nothing is re-derived:
                // copying Language would keep only the primary of a multi-language map.
                LanguageIDs = decoded.Metadata.LanguageIDs,
                AudioGain = decoded.Metadata.AudioGain,
                LyricFont = decoded.Metadata.LyricFont,
                LyricFontFile = decoded.Metadata.LyricFontFile,
            };

            var beatmap = new BeatmapInfo(ruleset, difficulty, metadata)
            {
                Hash = hash,
                DifficultyName = decodedInfo.DifficultyName,
                OnlineID = decodedInfo.OnlineID,
                BeatDivisor = decodedInfo.BeatDivisor,
                MD5Hash = file.ComputeMD5Hash(),
                EndTimeObjectCount = decoded.HitObjects.Count(h => h is IHasDuration),
                TotalObjectCount = decoded.HitObjects.Count
            };

            return new DecodedBeatmapFile(beatmap, decoded);
        }
    }
}
