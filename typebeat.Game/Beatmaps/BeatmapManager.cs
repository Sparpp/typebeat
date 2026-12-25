// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Extensions;
using osu.Framework.IO.Stores;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.IO.Archives;
using typebeat.Game.IO;
using typebeat.Game.Localisation;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Select;
using typebeat.Game.Skinning;
using typebeat.Game.Storyboards;
using typebeat.Game.Utils;
using Realms;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// Handles general operations related to global beatmap management.
    /// </summary>
    public class BeatmapManager : ModelManager<BeatmapSetInfo>, IModelImporter<BeatmapSetInfo>, IWorkingBeatmapCache
    {
        public ITrackStore BeatmapTrackStore { get; }

        private readonly BeatmapImporter beatmapImporter;

        // Central beatmap file store, used to read a difficulty's previously-saved .osu back during
        // save() so a cosmetic-only edit can be detected (see the substantive check there).
        private readonly RealmFileStore beatmapFiles;

        private readonly WorkingBeatmapCache workingBeatmapCache;

        private readonly BeatmapExporter beatmapExporter;

        private readonly LegacyBeatmapExporter legacyBeatmapExporter;

        public ProcessBeatmapDelegate? ProcessBeatmap { private get; set; }

        /// <inheritdoc cref="BeatmapImporter.LookUpMetadata"/>
        public ProcessBeatmapDelegate? LookUpMetadata { private get; set; }

        /// <summary>
        /// Processes a set after a save, given the difficulties whose files are not the ones they were last processed with.
        /// Without it <see cref="ProcessBeatmap"/> processes the whole set.
        /// </summary>
        public Action<BeatmapSetInfo, IReadOnlySet<Guid>>? ProcessSavedBeatmaps { private get; set; }

        public override bool PauseImports
        {
            get => base.PauseImports;
            set
            {
                base.PauseImports = value;
                beatmapImporter.PauseImports = value;
            }
        }

        public BeatmapManager(Storage storage, RealmAccess realm, IAPIProvider? api, AudioManager audioManager, IResourceStore<byte[]> gameResources, GameHost? host = null,
                              WorkingBeatmap? defaultBeatmap = null, BeatmapDifficultyCache? difficultyCache = null, bool performOnlineLookups = false)
            : base(storage, realm)
        {
            if (performOnlineLookups)
            {
                if (api == null)
                    throw new ArgumentNullException(nameof(api), "API must be provided if online lookups are required.");

                if (difficultyCache == null)
                    throw new ArgumentNullException(nameof(difficultyCache), "Difficulty cache must be provided if online lookups are required.");
            }

            beatmapFiles = new RealmFileStore(realm, storage);
            var userResources = beatmapFiles.Store;

            BeatmapTrackStore = audioManager.GetTrackStore(new ScaledAudioStore(userResources));

            beatmapImporter = CreateBeatmapImporter(storage, realm);
            beatmapImporter.ProcessBeatmap = (beatmapSet, scope) => ProcessBeatmap?.Invoke(beatmapSet, scope);
            beatmapImporter.LookUpMetadata = (beatmapSet, scope) => LookUpMetadata?.Invoke(beatmapSet, scope);
            beatmapImporter.PostNotification = obj => PostNotification?.Invoke(obj);

            workingBeatmapCache = CreateWorkingBeatmapCache(audioManager, gameResources, userResources, defaultBeatmap, host);

            beatmapExporter = new BeatmapExporter(storage)
            {
                PostNotification = obj => PostNotification?.Invoke(obj)
            };

            legacyBeatmapExporter = new LegacyBeatmapExporter(storage)
            {
                PostNotification = obj => PostNotification?.Invoke(obj)
            };
        }

        protected virtual WorkingBeatmapCache CreateWorkingBeatmapCache(AudioManager audioManager, IResourceStore<byte[]> resources, IResourceStore<byte[]> storage, WorkingBeatmap? defaultBeatmap,
                                                                        GameHost? host)
        {
            return new WorkingBeatmapCache(BeatmapTrackStore, audioManager, resources, storage, defaultBeatmap, host, Realm);
        }

        protected virtual BeatmapImporter CreateBeatmapImporter(Storage storage, RealmAccess realm) => new BeatmapImporter(storage, realm);

        /// <summary>
        /// Create a new beatmap set, backed by a <see cref="BeatmapSetInfo"/> model,
        /// with a single difficulty which is backed by a <see cref="BeatmapInfo"/> model
        /// and represented by the returned usable <see cref="WorkingBeatmap"/>.
        /// </summary>
        public WorkingBeatmap CreateNew(RulesetInfo ruleset, APIUser user)
        {
            var metadata = new BeatmapMetadata
            {
                Author = new RealmUser
                {
                    OnlineID = user.OnlineID,
                    Username = user.Username,
                }
            };

            var beatmapSet = new BeatmapSetInfo
            {
                DateAdded = DateTimeOffset.UtcNow,
                Beatmaps =
                {
                    new BeatmapInfo(ruleset, new BeatmapDifficulty(), metadata)
                }
            };

            foreach (BeatmapInfo b in beatmapSet.Beatmaps)
                b.BeatmapSet = beatmapSet;

            var imported = beatmapImporter.ImportModel(beatmapSet);

            if (imported == null)
                throw new InvalidOperationException("Failed to import new beatmap");

            return imported.PerformRead(s => GetWorkingBeatmap(s.Beatmaps.First()));
        }

        /// <summary>
        /// Add a new difficulty to the provided <paramref name="targetBeatmapSet"/> based on the provided <paramref name="referenceWorkingBeatmap"/>.
        /// The new difficulty will be backed by a <see cref="BeatmapInfo"/> model
        /// and represented by the returned <see cref="WorkingBeatmap"/>.
        /// </summary>
        /// <remarks>
        /// Contrary to <see cref="CopyExistingDifficulty"/>, this method does not preserve hitobjects and beatmap-level settings from <paramref name="referenceWorkingBeatmap"/>.
        /// The created beatmap will have zero hitobjects and will have default settings (including difficulty settings), but will preserve metadata, the freestyle colour and existing timing points.
        /// </remarks>
        /// <param name="targetBeatmapSet">The <see cref="BeatmapSetInfo"/> to add the new difficulty to.</param>
        /// <param name="referenceWorkingBeatmap">The <see cref="WorkingBeatmap"/> to use as a baseline reference when creating the new difficulty.</param>
        /// <param name="rulesetInfo">The ruleset with which the new difficulty should be created.</param>
        public virtual WorkingBeatmap CreateNewDifficulty(BeatmapSetInfo targetBeatmapSet, WorkingBeatmap referenceWorkingBeatmap, RulesetInfo rulesetInfo)
        {
            var newBeatmapInfo = new BeatmapInfo(rulesetInfo, new BeatmapDifficulty(), referenceWorkingBeatmap.Metadata.DeepClone())
            {
                DifficultyName = NamingUtils.GetNextBestName(targetBeatmapSet.Beatmaps.Select(b => b.DifficultyName), "New Difficulty")
            };
            var newBeatmap = new Beatmap
            {
                BeatmapInfo = newBeatmapInfo,
                Bookmarks = referenceWorkingBeatmap.Beatmap.Bookmarks.ToArray(),
                FreestyleColour = referenceWorkingBeatmap.Beatmap.FreestyleColour,
            };

            foreach (var timingPoint in referenceWorkingBeatmap.Beatmap.ControlPointInfo.TimingPoints)
                newBeatmap.ControlPointInfo.Add(timingPoint.Time, timingPoint.DeepClone());

            foreach (var effectPoint in referenceWorkingBeatmap.Beatmap.ControlPointInfo.EffectPoints)
            {
                var clonedEffectPoint = (EffectControlPoint)effectPoint.DeepClone();

                if (!rulesetInfo.Equals(referenceWorkingBeatmap.BeatmapInfo.Ruleset))
                    clonedEffectPoint.ScrollSpeedBindable.SetDefault();

                newBeatmap.ControlPointInfo.Add(clonedEffectPoint.Time, clonedEffectPoint);
            }

            return addDifficultyToSet(targetBeatmapSet, newBeatmap, referenceWorkingBeatmap);
        }

        /// <summary>
        /// Add a copy of the provided <paramref name="referenceWorkingBeatmap"/> to the provided <paramref name="targetBeatmapSet"/>.
        /// The new difficulty will be backed by a <see cref="BeatmapInfo"/> model
        /// and represented by the returned <see cref="WorkingBeatmap"/>.
        /// </summary>
        /// <remarks>
        /// Contrary to <see cref="CreateNewDifficulty"/>, this method creates a nearly-exact copy of <paramref name="referenceWorkingBeatmap"/>
        /// (with the exception of a few key properties that cannot be copied under any circumstance, like difficulty name, beatmap hash, or online status).
        /// </remarks>
        /// <param name="targetBeatmapSet">The <see cref="BeatmapSetInfo"/> to add the copy to.</param>
        /// <param name="referenceWorkingBeatmap">The <see cref="WorkingBeatmap"/> to be copied.</param>
        public virtual WorkingBeatmap CopyExistingDifficulty(BeatmapSetInfo targetBeatmapSet, WorkingBeatmap referenceWorkingBeatmap)
        {
            var newBeatmap = referenceWorkingBeatmap.GetPlayableBeatmap(referenceWorkingBeatmap.BeatmapInfo.Ruleset).Clone();
            BeatmapInfo newBeatmapInfo;

            newBeatmap.BeatmapInfo = newBeatmapInfo = referenceWorkingBeatmap.BeatmapInfo.Clone();
            // assign a new ID to the clone.
            newBeatmapInfo.ID = Guid.NewGuid();
            // add "(copy)" suffix to difficulty name, and additionally ensure that it doesn't conflict with any other potentially pre-existing copies.
            newBeatmapInfo.DifficultyName = NamingUtils.GetNextBestName(
                targetBeatmapSet.Beatmaps.Select(b => b.DifficultyName),
                $"{newBeatmapInfo.DifficultyName} (copy)");
            // clear the hash, as that's what is used to match .osu files with their corresponding realm beatmaps.
            newBeatmapInfo.Hash = string.Empty;
            // clear online properties.
            newBeatmapInfo.ResetOnlineInfo();

            return addDifficultyToSet(targetBeatmapSet, newBeatmap, referenceWorkingBeatmap);
        }

        private WorkingBeatmap addDifficultyToSet(BeatmapSetInfo targetBeatmapSet, IBeatmap newBeatmap, WorkingBeatmap referenceWorkingBeatmap)
        {
            // populate circular beatmap set info <-> beatmap info references manually.
            // several places like `Save()` or `GetWorkingBeatmap()`
            // rely on them being freely traversable in both directions for correct operation.
            targetBeatmapSet.Beatmaps.Add(newBeatmap.BeatmapInfo);
            newBeatmap.BeatmapInfo.BeatmapSet = targetBeatmapSet;

            // Background videos belong to the set, and so does the image unless the reference was given
            // its own (the setup screen's per-difficulty tick), in which case the new difficulty starts
            // on the reference's image. It inherits both, including the video's sync, without sharing
            // mutable storyboard state.
            newBeatmap.Metadata.BackgroundFile = referenceWorkingBeatmap.BackgroundFile;
            var storyboard = new Storyboard();
            if (referenceWorkingBeatmap.Storyboard.PrimaryVideo is StoryboardVideo video)
                storyboard.GetLayer("Video").Elements.Add(new StoryboardVideo(StoryboardElementSource.Beatmap, video.Path, video.StartTime));

            save(newBeatmap.BeatmapInfo, newBeatmap, referenceWorkingBeatmap.Skin, storyboard, transferCollections: false);

            workingBeatmapCache.Invalidate(targetBeatmapSet);
            return GetWorkingBeatmap(newBeatmap.BeatmapInfo);
        }

        /// <summary>
        /// Hide a beatmap difficulty.
        /// Will fail if all difficulties are about to be hidden.
        /// </summary>
        /// <param name="beatmapInfo">The beatmap difficulty to hide.</param>
        public bool Hide(BeatmapInfo beatmapInfo)
        {
            return Realm.Run(r =>
            {
                using (var transaction = r.BeginWrite())
                {
                    if (!beatmapInfo.IsManaged)
                        beatmapInfo = r.Find<BeatmapInfo>(beatmapInfo.ID)!;

                    if (!CanHide(beatmapInfo))
                        return false;

                    beatmapInfo.Hidden = true;
                    transaction.Commit();
                    return true;
                }
            });
        }

        public bool CanHide(BeatmapInfo beatmapInfo) => Realm.Run(r =>
        {
            if (!beatmapInfo.IsManaged)
                beatmapInfo = r.Find<BeatmapInfo>(beatmapInfo.ID)!;

            return beatmapInfo.BeatmapSet!.Beatmaps.Count(b => !b.Hidden) > 1;
        });

        /// <summary>
        /// Restore a beatmap difficulty.
        /// </summary>
        /// <param name="beatmapInfo">The beatmap difficulty to restore.</param>
        public void Restore(BeatmapInfo beatmapInfo)
        {
            Realm.Run(r =>
            {
                using (var transaction = r.BeginWrite())
                {
                    if (!beatmapInfo.IsManaged)
                        beatmapInfo = r.Find<BeatmapInfo>(beatmapInfo.ID)!;

                    beatmapInfo.Hidden = false;
                    transaction.Commit();
                }
            });
        }

        /// <summary>
        /// Restore a beatmap set.
        /// </summary>
        /// <param name="beatmapSetInfo">The beatmap set to restore.</param>
        public void Restore(BeatmapSetInfo beatmapSetInfo)
        {
            Realm.Run(r =>
            {
                using (var transaction = r.BeginWrite())
                {
                    if (!beatmapSetInfo.IsManaged)
                        beatmapSetInfo = r.Find<BeatmapSetInfo>(beatmapSetInfo.ID)!;

                    foreach (var beatmapInfo in beatmapSetInfo.Beatmaps.Where(b => b.Hidden))
                        beatmapInfo.Hidden = false;

                    transaction.Commit();
                }
            });
        }

        public void RestoreAll()
        {
            Realm.Run(r =>
            {
                using (var transaction = r.BeginWrite())
                {
                    foreach (var beatmap in r.All<BeatmapInfo>().Where(b => b.Hidden))
                        beatmap.Hidden = false;

                    transaction.Commit();
                }
            });
        }

        /// <summary>
        /// Returns a list of all usable <see cref="BeatmapSetInfo"/>s.
        /// IMPORTANT: This should not be used outside of tests. Consider using <see cref="RealmDetachedBeatmapStore"/> instead.
        /// </summary>
        /// <returns>A list of available <see cref="BeatmapSetInfo"/>.</returns>
        public List<BeatmapSetInfo> GetAllUsableBeatmapSets()
        {
            return Realm.Run(r =>
            {
                r.Refresh();
                return r.All<BeatmapSetInfo>().Where(b => !b.DeletePending).AsEnumerable().Detach();
            });
        }

        /// <summary>
        /// Perform a lookup query on available <see cref="BeatmapSetInfo"/>s.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <returns>The first result for the provided query, or null if no results were found.</returns>
        public Live<BeatmapSetInfo>? QueryBeatmapSet(Expression<Func<BeatmapSetInfo, bool>> query)
        {
            return Realm.Run(r => r.All<BeatmapSetInfo>().FirstOrDefault(query)?.ToLive(Realm));
        }

        /// <summary>
        /// Perform a lookup query on available <see cref="BeatmapInfo"/>s.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <returns>The first result for the provided query, or null if no results were found.</returns>
        public BeatmapInfo? QueryBeatmap(Expression<Func<BeatmapInfo, bool>> query) => Realm.Run(r =>
            r.All<BeatmapInfo>().Filter($@"{nameof(BeatmapInfo.BeatmapSet)}.{nameof(BeatmapSetInfo.DeletePending)} == false").FirstOrDefault(query)?.Detach());

        /// <summary>
        /// Perform a lookup query on available <see cref="BeatmapInfo"/>s.
        /// Use this overload instead of <see cref="QueryBeatmap(System.Linq.Expressions.Expression{System.Func{typebeat.Game.Beatmaps.BeatmapInfo,bool}})"/>
        /// when Realm is unable to transform an expression to the internal Realm query syntax.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="arguments">The arguments for the query.</param>
        /// <returns>The first result for the provided query, or null if no results were found.</returns>
        public BeatmapInfo? QueryBeatmap(string query, params QueryArgument[] arguments) => Realm.Run(r =>
            r.All<BeatmapInfo>()
             .Filter($@"{nameof(BeatmapInfo.BeatmapSet)}.{nameof(BeatmapSetInfo.DeletePending)} == false")
             .Filter(query, arguments)
             .FirstOrDefault()?.Detach());

        /// <summary>
        /// Perform a lookup query on available <see cref="BeatmapInfo"/>s for a specific online ID.
        /// </summary>
        /// <returns>A matching local beatmap info if existing and in a valid state.</returns>
        public BeatmapInfo? QueryOnlineBeatmapId(int id) => Realm.Run(r =>
            r.All<BeatmapInfo>()
             .ForOnlineId(id)
             // See https://github.com/ppy/osu/issues/36234 for why this isn't a SingleOrDefault().
             .FirstOrDefault()
             ?.Detach()
        );

        /// <summary>
        /// A default representation of a WorkingBeatmap to use when no beatmap is available.
        /// </summary>
        public IWorkingBeatmap DefaultBeatmap => workingBeatmapCache.DefaultBeatmap;

        /// <summary>
        /// Saves an existing <see cref="IBeatmap"/> file against a given <see cref="BeatmapInfo"/>.
        /// </summary>
        /// <remarks>
        /// This method will also update any user beatmap collection hash references to the new post-saved hash.
        /// </remarks>
        /// <param name="beatmapInfo">The <see cref="BeatmapInfo"/> to save the content against. The file referenced by <see cref="BeatmapInfo.Path"/> will be replaced.</param>
        /// <param name="beatmapContent">The <see cref="IBeatmap"/> content to write.</param>
        /// <param name="beatmapSkin">The beatmap <see cref="ISkin"/> content to write, null if to be omitted.</param>
        /// <param name="storyboard">The storyboard content to write, null if to be omitted.</param>
        public virtual void Save(BeatmapInfo beatmapInfo, IBeatmap beatmapContent, ISkin? beatmapSkin = null, Storyboard? storyboard = null) =>
            save(beatmapInfo, beatmapContent, beatmapSkin, storyboard, transferCollections: true);

        public void DeleteAllVideos()
        {
            Realm.Write(r =>
            {
                var items = r.All<BeatmapSetInfo>().Where(s => !s.DeletePending && !s.Protected);
                DeleteVideos(items.ToList());
            });
        }

        public void ResetAllOffsets()
        {
            Realm.Write(r =>
            {
                var items = r.All<BeatmapInfo>();

                foreach (var beatmap in items)
                {
                    if (beatmap.UserSettings.Offset != 0)
                        beatmap.UserSettings.Offset = 0;
                }

                PostNotification?.Invoke(new ProgressCompletionNotification { Text = MaintenanceSettingsStrings.AllOffsetsReset });
            });
        }

        public void Delete(Expression<Func<BeatmapSetInfo, bool>>? filter = null, bool silent = false)
        {
            Realm.Run(r =>
            {
                var items = r.All<BeatmapSetInfo>().Where(s => !s.DeletePending && !s.Protected);

                if (filter != null)
                    items = items.Where(filter);

                Delete(items.ToList(), silent);
            });
        }

        /// <summary>
        /// Delete a beatmap difficulty immediately.
        /// </summary>
        /// <remarks>
        /// There's no undoing this operation, as we don't have a soft-deletion flag on <see cref="BeatmapInfo"/>.
        /// This may be a future consideration if there's a user requirement for undeleting support.
        /// </remarks>
        public void DeleteDifficultyImmediately(BeatmapInfo beatmapInfo)
        {
            Realm.Write(r =>
            {
                if (!beatmapInfo.IsManaged)
                    beatmapInfo = r.Find<BeatmapInfo>(beatmapInfo.ID)!;

                Debug.Assert(beatmapInfo.BeatmapSet != null);
                Debug.Assert(beatmapInfo.File != null);

                var setInfo = beatmapInfo.BeatmapSet;
                string[] ownFiles = { beatmapInfo.Metadata.AudioFile, beatmapInfo.Metadata.BackgroundFile };

                DeleteFile(setInfo, beatmapInfo.File);
                setInfo.Beatmaps.Remove(beatmapInfo);
                r.Remove(beatmapInfo.Metadata);
                r.Remove(beatmapInfo);

                // Nothing in the editor shows a file that no difficulty uses, and it counts towards the upload limit.
                foreach (string filename in ownFiles)
                {
                    if (setInfo.GetFile(filename) is RealmNamedFileUsage file && !isUsedByAnyDifficulty(setInfo, filename))
                        DeleteFile(setInfo, file);
                }

                updateHashAndMarkDirty(setInfo);
                workingBeatmapCache.Invalidate(setInfo);
            });
        }

        private bool isUsedByAnyDifficulty(BeatmapSetInfo setInfo, string filename)
        {
            return setInfo.Beatmaps.Any(b => isFile(b.Metadata.AudioFile) || isFile(b.Metadata.BackgroundFile))
                   || setInfo.Beatmaps.AsEnumerable().Any(b => GetWorkingBeatmap(b).Storyboard.Layers.Any(l => l.Elements.Any(e => isFile(e.Path))));

            bool isFile(string name) => string.Equals(name, filename, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Delete videos from a list of beatmaps.
        /// This will post notifications tracking progress.
        /// </summary>
        public void DeleteVideos(List<BeatmapSetInfo> items, bool silent = false)
        {
            if (items.Count == 0)
            {
                if (!silent)
                    PostNotification?.Invoke(new ProgressCompletionNotification { Text = MaintenanceSettingsStrings.NoVideosFoundToDelete });
                return;
            }

            var notification = new ProgressNotification
            {
                Progress = 0,
                Text = $"Preparing to delete all {HumanisedModelName} videos...",
                CompletionText = MaintenanceSettingsStrings.NoVideosFoundToDelete,
                State = ProgressNotificationState.Active,
            };

            if (!silent)
                PostNotification?.Invoke(notification);

            int i = 0;
            int deleted = 0;

            foreach (var b in items)
            {
                if (notification.State == ProgressNotificationState.Cancelled)
                    // user requested abort
                    return;

                var video = b.Files.FirstOrDefault(f => SupportedExtensions.VIDEO_EXTENSIONS.Any(ex => f.Filename.EndsWith(ex, StringComparison.OrdinalIgnoreCase)));

                if (video != null)
                {
                    DeleteFile(b, video);
                    deleted++;
                    notification.CompletionText = $"Deleted {deleted} {HumanisedModelName} video(s)!";
                }

                notification.Text = $"Deleting videos from {HumanisedModelName}s ({deleted} deleted)";

                notification.Progress = (float)++i / items.Count;
            }

            notification.State = ProgressNotificationState.Completed;
        }

        public void UndeleteAll()
        {
            Realm.Run(r => Undelete(r.All<BeatmapSetInfo>().Where(s => s.DeletePending).ToList()));
        }

        public Task<Live<BeatmapSetInfo>?> ImportAsUpdate(ProgressNotification notification, ImportTask importTask, BeatmapSetInfo original) =>
            beatmapImporter.ImportAsUpdate(notification, importTask, original);

        public Task<ExternalEditOperation<BeatmapSetInfo>> BeginExternalEditing(BeatmapSetInfo model) =>
            beatmapImporter.BeginExternalEditing(model);

        public Task Export(BeatmapSetInfo beatmapSet) => beatmapExporter.ExportAsync(beatmapSet.ToLive(Realm));

        public Task ExportLegacy(BeatmapSetInfo beatmapSet) => legacyBeatmapExporter.ExportAsync(beatmapSet.ToLive(Realm));

        public Task ExportLegacy(BeatmapInfo beatmap) => legacyBeatmapExporter.ExportAsync(beatmap.ToLive(Realm));

        private void updateHashAndMarkDirty(BeatmapSetInfo setInfo)
        {
            setInfo.Hash = beatmapImporter.ComputeHash(setInfo);
            setInfo.Status = BeatmapOnlineStatus.LocallyModified;
        }

        /// <summary>Decodes UTF-8 bytes to text, stripping a leading byte-order mark if present, so a
        /// stored .osu and a freshly-encoded one compare consistently regardless of BOM.</summary>
        private static string decodeUtf8(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        private void save(BeatmapInfo beatmapInfo, IBeatmap beatmapContent, ISkin? beatmapSkin, Storyboard? storyboard, bool transferCollections)
        {
            var setInfo = beatmapInfo.BeatmapSet;
            Debug.Assert(setInfo != null);

            // A failed save rolls the database back, not the detached copies. Left as the save changed them, the difficulty no longer
            // finds its file, and every later save takes the file's name for another difficulty's.
            var files = setInfo.Files.ToArray();
            var (setHash, setStatus) = (setInfo.Hash, setInfo.Status);
            var (hash, md5Hash, status, lastLocalUpdate) = (beatmapInfo.Hash, beatmapInfo.MD5Hash, beatmapInfo.Status, beatmapInfo.LastLocalUpdate);

            try
            {
                writeSave(beatmapInfo, beatmapContent, beatmapSkin, storyboard, transferCollections);
            }
            catch
            {
                if (!setInfo.IsManaged)
                {
                    setInfo.Files.Clear();
                    setInfo.Files.AddRange(files);
                    (setInfo.Hash, setInfo.Status) = (setHash, setStatus);
                }

                if (!beatmapInfo.IsManaged)
                    (beatmapInfo.Hash, beatmapInfo.MD5Hash, beatmapInfo.Status, beatmapInfo.LastLocalUpdate) = (hash, md5Hash, status, lastLocalUpdate);

                throw;
            }
        }

        private void writeSave(BeatmapInfo beatmapInfo, IBeatmap beatmapContent, ISkin? beatmapSkin, Storyboard? storyboard, bool transferCollections)
        {
            var setInfo = beatmapInfo.BeatmapSet;
            Debug.Assert(setInfo != null);

            // Difficulty settings must be copied first due to the clone in `Beatmap<>.BeatmapInfo_Set`.
            // This should hopefully be temporary, assuming said clone is eventually removed.

            // Warning: The directionality here is important. Changes have to be copied *from* beatmapContent (which comes from editor and is being saved)
            // *to* the beatmapInfo (which is a database model and needs to receive values without the taiko slider velocity multiplier for correct operation).
            // CopyTo() will undo such adjustments, while CopyFrom() will not.
            beatmapContent.Difficulty.CopyTo(beatmapInfo.Difficulty);

            // All changes to metadata are made in the provided beatmapInfo, so this should be copied to the `IBeatmap` before encoding.
            beatmapContent.BeatmapInfo = beatmapInfo;

            beatmapInfo.LastLocalUpdate = DateTimeOffset.Now;

            // A save normally demotes the map to LocallyModified. But a native-format ruleset can carry
            // menu/cosmetic-only fields (type!beat's intro beatdrop) whose edit must NOT un-rank the map.
            // The demotion is therefore deferred until we've compared the new encoding against the stored
            // one inside the write (see the `substantive` check); capture the pre-save status to restore.
            var previousBeatmapStatus = beatmapInfo.Status;
            var previousSetStatus = setInfo.Status;

            Realm.Write(r =>
            {
                using var stream = new MemoryStream();

                var rulesetInstance = beatmapInfo.Ruleset.CreateInstance();

                using (var sw = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                {
                    // Rulesets with a native on-disk text format (e.g. type!beat's [Lyrics]) encode
                    // themselves; everything else uses the legacy .osu encoder.
                    if (rulesetInstance.CanEncodeToNativeFormat)
                        rulesetInstance.EncodeToNativeFormat(beatmapContent, storyboard, sw);
                    else
                        new LegacyBeatmapEncoder(beatmapContent, beatmapSkin, storyboard).Encode(sw);
                }

                stream.Seek(0, SeekOrigin.Begin);

                // AddFile generally handles updating/replacing files, but this is a case where the filename may have also changed so let's delete for simplicity.
                var existingFileInfo = beatmapInfo.Path != null ? setInfo.GetFile(beatmapInfo.Path) : null;
                string targetFilename = createBeatmapFilenameFromMetadata(beatmapInfo);

                // Whether this save substantively changes the map for ONLINE-STATUS purposes. For a
                // native-format ruleset we ask it to compare the new encoding against the stored one
                // ignoring cosmetic-only fields (type!beat's beatdrop); anything else, or a first save
                // with no stored file, is substantive and demotes as usual. Read the previously-stored
                // file now, before it's deleted just below.
                bool substantive = true;

                if (rulesetInstance.CanEncodeToNativeFormat && existingFileInfo != null)
                {
                    string? oldText = null;

                    try
                    {
                        using var oldStream = beatmapFiles.Storage.GetStream(existingFileInfo.File.GetStoragePath());

                        if (oldStream != null)
                        {
                            using var reader = new StreamReader(oldStream, Encoding.UTF8);
                            oldText = reader.ReadToEnd();
                        }
                    }
                    catch
                    {
                        // Unreadable previous file → treat as substantive (demote, the safe default).
                        oldText = null;
                    }

                    if (oldText != null)
                        substantive = !rulesetInstance.NativeEncodingsEquivalentForStatus(oldText, decodeUtf8(stream.ToArray()));
                }

                beatmapInfo.Status = substantive ? BeatmapOnlineStatus.LocallyModified : previousBeatmapStatus;

                // ensure that two difficulties from the set don't point at the same beatmap file.
                // Checked on the stored files too: a difficulty that lost track of its file opens empty, and saving it under the
                // name that file still has would replace the map with nothing.
                var occupied = r.Find<BeatmapSetInfo>(setInfo.ID)?.GetFile(targetFilename);

                if (setInfo.Beatmaps.Any(b => b.ID != beatmapInfo.ID && string.Equals(b.Path, targetFilename, StringComparison.OrdinalIgnoreCase))
                    || (occupied != null && occupied.Filename != existingFileInfo?.Filename))
                    throw new InvalidOperationException($"{setInfo.GetDisplayString()} already has a difficulty with the name of '{beatmapInfo.DifficultyName}'.");

                if (existingFileInfo != null)
                    inSaveTransaction(r, setInfo, managed => DeleteFile(managed, managed.Files.First(f => f.Filename == existingFileInfo.Filename), r));

                string oldMd5Hash = beatmapInfo.MD5Hash;

                beatmapInfo.MD5Hash = stream.ComputeMD5Hash();
                beatmapInfo.Hash = stream.ComputeSHA2Hash();

                inSaveTransaction(r, setInfo, managed => AddFile(managed, stream, createBeatmapFilenameFromMetadata(beatmapInfo), r));

                // Recompute the set hash; demote the set to LocallyModified only for substantive changes
                // (a beatdrop-only edit keeps the set's prior online status, e.g. Ranked).
                setInfo.Hash = beatmapImporter.ComputeHash(setInfo);
                setInfo.Status = substantive ? BeatmapOnlineStatus.LocallyModified : previousSetStatus;

                var liveBeatmapSet = r.Find<BeatmapSetInfo>(setInfo.ID)!;

                // Working out a difficulty's figures takes as long for every other difficulty as for the saved one, and autosave does it
                // while the mapper works. The detached copies may hold older figures, or still name a file that a background save has replaced,
                // so what is stored is kept.
                var toProcess = setInfo.Beatmaps.Concat(liveBeatmapSet.Beatmaps).Select(b => b.ID).ToHashSet();
                var keepFigures = new List<Action>();

                foreach (var other in liveBeatmapSet.Beatmaps.AsEnumerable().Where(b => b.ID != beatmapInfo.ID))
                {
                    if (other.File == null)
                        continue;

                    keepFigures.Add(rememberFigures(other));

                    // No objects: either there is nothing to work out, or its file was missing when it was processed.
                    if (other.StarRating >= 0 && StoredBeatmapFacts.IsProcessed(other) && other.TotalObjectCount > 0)
                        toProcess.Remove(other.ID);
                }

                setInfo.CopyChangesToRealm(liveBeatmapSet);

                foreach (var keep in keepFigures)
                    keep();

                if (transferCollections)
                    beatmapInfo.TransferCollectionReferences(r, oldMd5Hash);

                liveBeatmapSet.Beatmaps.Single(b => b.ID == beatmapInfo.ID)
                              .UpdateLocalScores(r);

                // do not look up metadata.
                // this is a locally-modified set now, so looking up metadata is busy work at best and harmful at worst.
                if (ProcessSavedBeatmaps != null)
                    ProcessSavedBeatmaps(liveBeatmapSet, toProcess);
                else
                    ProcessBeatmap?.Invoke(liveBeatmapSet, MetadataLookupScope.None);
            });

            Debug.Assert(beatmapInfo.BeatmapSet != null);

            static string createBeatmapFilenameFromMetadata(BeatmapInfo beatmapInfo)
            {
                var metadata = beatmapInfo.Metadata;
                return $"{metadata.Artist} - {metadata.Title} ({metadata.Author.Username}) [{beatmapInfo.DifficultyName}]{TypeBeatFileExtensions.DIFFICULTY_WRITTEN}".GetValidFilename();
            }

            // The file and everything BeatmapUpdater derives from it. Of the metadata only what the copy has no value for: the copy may hold a new
            // one that is not in the file yet (the audio gain).
            static Action rememberFigures(BeatmapInfo b)
            {
                var file = (b.Hash, b.MD5Hash);
                var figures = (b.StarRating, b.Length, b.BPM, b.EndTimeObjectCount, b.TotalObjectCount, b.TargetWpm, b.AverageWpm, b.FreestylePercentage, b.HasIntroBeatdrop);
                var metadata = new BeatmapMetadata
                {
                    LanguageIDs = b.Metadata.LanguageIDs,
                    AudioGain = b.Metadata.AudioGain,
                    LyricFont = b.Metadata.LyricFont,
                    LyricFontFile = b.Metadata.LyricFontFile,
                };

                return () =>
                {
                    (b.Hash, b.MD5Hash) = file;
                    (b.StarRating, b.Length, b.BPM, b.EndTimeObjectCount, b.TotalObjectCount, b.TargetWpm, b.AverageWpm, b.FreestylePercentage, b.HasIntroBeatdrop) = figures;

                    if (b.Metadata.LanguageIDs.Length == 0)
                        b.Metadata.LanguageIDs = metadata.LanguageIDs;
                    if (b.Metadata.AudioGain == BeatmapMetadata.DEFAULT_AUDIO_GAIN)
                        b.Metadata.AudioGain = metadata.AudioGain;
                    if (string.IsNullOrEmpty(b.Metadata.LyricFont))
                        b.Metadata.LyricFont = metadata.LyricFont;
                    if (string.IsNullOrEmpty(b.Metadata.LyricFontFile))
                        b.Metadata.LyricFontFile = metadata.LyricFontFile;
                };
            }
        }

        /// <summary>
        /// A file operation on the set being saved, inside the save's own write transaction. The base
        /// <see cref="ModelManager{TModel}.AddFile(TModel, Stream, string)"/> and
        /// <see cref="ModelManager{TModel}.DeleteFile(TModel, RealmNamedFileUsage)"/> reach a detached set
        /// through the update thread's realm, which confined every save to the update thread; going through
        /// <paramref name="realm"/> does the same work (re-fetch, operate, refresh the detached file list)
        /// on whichever thread the save runs on, which is what lets the editor save sibling difficulties in
        /// the background.
        /// </summary>
        private static void inSaveTransaction(Realm realm, BeatmapSetInfo setInfo, Action<BeatmapSetInfo> operation)
        {
            if (setInfo.IsManaged)
            {
                operation(setInfo);
                return;
            }

            var managed = realm.FindWithRefresh<BeatmapSetInfo>(setInfo.ID);
            Debug.Assert(managed != null);

            operation(managed);

            setInfo.Files.Clear();
            setInfo.Files.AddRange(managed.Files.Detach());
        }

        public void MarkPlayed(BeatmapInfo beatmapSetInfo) => Realm.Run(r =>
        {
            using var transaction = r.BeginWrite();

            var beatmap = r.Find<BeatmapInfo>(beatmapSetInfo.ID)!;
            beatmap.LastPlayed = DateTimeOffset.Now;

            transaction.Commit();
        });

        public void MarkNotPlayed(BeatmapInfo beatmapSetInfo) => Realm.Run(r =>
        {
            using var transaction = r.BeginWrite();

            var beatmap = r.Find<BeatmapInfo>(beatmapSetInfo.ID)!;
            beatmap.LastPlayed = null;

            transaction.Commit();
        });

        /// <summary>
        /// The stored intro pool override for a beatmap set (see <see cref="BeatmapSetInfo.IntroPoolInclusion"/>).
        /// Read through realm rather than off the passed instance, which is usually a detached copy that may
        /// predate a toggle made earlier in this session.
        /// </summary>
        public bool? GetIntroPoolInclusion(BeatmapSetInfo beatmapSetInfo) => Realm.Run(r => r.Find<BeatmapSetInfo>(beatmapSetInfo.ID)?.IntroPoolInclusion);

        /// <summary>
        /// Stores the intro pool override for a beatmap set. <c>null</c> clears it (membership then follows the
        /// set's intro beatdrops again). Never touches any beatdrop timestamp itself.
        /// </summary>
        public void SetIntroPoolInclusion(BeatmapSetInfo beatmapSetInfo, bool? inclusion) => Realm.Run(r =>
        {
            var beatmapSet = r.Find<BeatmapSetInfo>(beatmapSetInfo.ID);

            if (beatmapSet == null)
                return;

            using var transaction = r.BeginWrite();

            beatmapSet.IntroPoolInclusion = inclusion;

            transaction.Commit();
        });

        /// <summary>
        /// The stored aligner vocal mode of a beatmap set (see <see cref="BeatmapSetInfo.AlignerVocalMode"/>),
        /// read through realm for the same reason as <see cref="GetIntroPoolInclusion"/>. A set realm does not
        /// hold (a new map not yet saved) reads as <see cref="AlignerVocalMode.Aligned"/>.
        /// </summary>
        public AlignerVocalMode GetAlignerVocalMode(BeatmapSetInfo beatmapSetInfo)
            => Realm.Run(r => r.Find<BeatmapSetInfo>(beatmapSetInfo.ID)?.AlignerVocalMode ?? AlignerVocalMode.Aligned);

        /// <summary>
        /// Stores the aligner vocal mode of a beatmap set. Writes realm only, never a beatmap file, so the
        /// choice re-encodes nothing. A set realm does not hold is left alone.
        /// </summary>
        public void SetAlignerVocalMode(BeatmapSetInfo beatmapSetInfo, AlignerVocalMode mode) => SetAlignerVocalMode(beatmapSetInfo.ID, mode);

        /// <inheritdoc cref="SetAlignerVocalMode(BeatmapSetInfo, AlignerVocalMode)"/>
        public void SetAlignerVocalMode(Guid beatmapSetId, AlignerVocalMode mode) => Realm.Run(r =>
        {
            var beatmapSet = r.Find<BeatmapSetInfo>(beatmapSetId);

            if (beatmapSet == null)
                return;

            using var transaction = r.BeginWrite();

            beatmapSet.AlignerVocalMode = mode;

            transaction.Commit();
        });

        /// <summary>
        /// Gives every difficulty the online ID in its own chart, and keeps metadata lookups away until the set is submitted
        /// (<see cref="BeatmapSetInfo.KeepsOnlineIds"/>). A chart without an ID of its own keeps what the lookup found. One ID in several
        /// charts goes to the file that had it in <paramref name="before"/>. Changes nothing if a chart cannot be read.
        /// </summary>
        public void KeepOnlineIds(Live<BeatmapSetInfo> set, int onlineSetId, IReadOnlyCollection<(int OnlineID, string? Filename)>? before = null)
        {
            applyOnlineIds(set, onlineSetId, readOnlineIds(set, before), keep: true);
        }

        /// <summary>
        /// Gives the difficulties back the online IDs of <paramref name="before"/> that their charts still name, if the import of the edited
        /// files lost any: the site finds an edited chart by its filename, which a rename changes. Later metadata lookups go on as usual.
        /// </summary>
        public void RestoreOnlineIds(Live<BeatmapSetInfo> set, int onlineSetId, IReadOnlyCollection<(int OnlineID, string? Filename)> before)
        {
            var onlineIds = readOnlineIds(set, before);

            foreach (Guid id in onlineIds.Where(i => before.All(b => b.OnlineID != i.Value)).Select(i => i.Key).ToArray())
                onlineIds[id] = 0;

            if (set.PerformRead(s => s.Beatmaps.All(b => onlineIds[b.ID] <= 0 || onlineIds[b.ID] == b.OnlineID)))
                return;

            applyOnlineIds(set, onlineSetId, onlineIds, keep: false);
        }

        private Dictionary<Guid, int> readOnlineIds(Live<BeatmapSetInfo> set, IReadOnlyCollection<(int OnlineID, string? Filename)>? before)
        {
            return set.PerformRead(s =>
            {
                var ids = s.Beatmaps.ToDictionary(b => b.ID, readOnlineId);

                // a copied file has the ID of the original.
                foreach (var original in s.Beatmaps.Where(b => before?.Contains((ids[b.ID], b.Path)) == true))
                {
                    foreach (var copy in s.Beatmaps.Where(b => b.ID != original.ID && ids[b.ID] == ids[original.ID]))
                        ids[copy.ID] = 0;
                }

                return ids;
            });

            // from the file: a working beatmap has the database's ID.
            int readOnlineId(BeatmapInfo beatmap) => ReadInfo(beatmapFiles.Storage.GetStream(beatmap.File!.File.GetStoragePath())).OnlineID;
        }

        private void applyOnlineIds(Live<BeatmapSetInfo> set, int onlineSetId, IReadOnlyDictionary<Guid, int> onlineIds, bool keep)
        {
            var namedOnce = onlineIds.Values.GroupBy(i => i).Where(g => g.Key > 0 && g.Count() == 1).Select(g => g.Key).ToHashSet();

            set.PerformWrite(s =>
            {
                var taken = namedOnce.ToHashSet();

                foreach (var beatmap in s.Beatmaps)
                {
                    int onlineId = onlineIds[beatmap.ID];

                    if (!namedOnce.Contains(onlineId))
                    {
                        // submitting fails if two difficulties have one ID.
                        if (!taken.Add(beatmap.OnlineID))
                            beatmap.ResetOnlineInfo();
                    }
                    else if (beatmap.OnlineID != onlineId)
                    {
                        // what else the lookup stored is another difficulty's.
                        beatmap.ResetOnlineInfo();
                        beatmap.OnlineID = onlineId;
                    }

                    // not MatchesOnlineVersion, which is true when there is no online hash.
                    if (beatmap.MD5Hash != beatmap.OnlineMD5Hash)
                        beatmap.Status = BeatmapOnlineStatus.LocallyModified;
                }

                s.OnlineID = onlineSetId;
                s.Status = BeatmapOnlineStatus.LocallyModified;
                s.KeepsOnlineIds |= keep;
            });

            // a working beatmap made since the import has the old IDs, and the editor would save them back.
            set.PerformRead(s => workingBeatmapCache.Invalidate(s));
        }

        /// <summary>What a chart says of itself. It has no online ID unless that is above zero.</summary>
        public static BeatmapInfo ReadInfo(Stream chart)
        {
            using var reader = new LineBufferedReader(chart);
            return Decoder.GetDecoder<Beatmap>(reader).Decode(reader).BeatmapInfo;
        }

        #region Implementation of ICanAcceptFiles

        /// <summary>
        /// Asks before a package opened from outside the game replaces a copy with local edits, as the downloader does before a
        /// download. Without it such a package is imported like any other.
        /// </summary>
        public Action<PopupDialog>? PresentDialog { private get; set; }

        public Task Import(params string[] paths) => Import(paths.Select(p => new ImportTask(p)).ToArray());

        public Task Import(ImportTask[] tasks, ImportParameters parameters = default)
            => PresentDialog == null ? beatmapImporter.Import(tasks, parameters) : importAskingFirst(tasks, parameters, PresentDialog);

        /// <summary>Imports what replaces no local edits, and each of the others once the player says so. Does not wait for the answers.</summary>
        private async Task importAskingFirst(ImportTask[] tasks, ImportParameters parameters, Action<PopupDialog> presentDialog)
        {
            var overEdits = await Task.Run(() => tasks.Where(replacesLocalEdits).ToArray()).ConfigureAwait(false);

            ask(0);

            if (overEdits.Length == 0 || overEdits.Length < tasks.Length)
                await beatmapImporter.Import(tasks.Except(overEdits).ToArray(), parameters).ConfigureAwait(false);

            void ask(int index)
            {
                if (index == overEdits.Length)
                    return;

                presentDialog(new UpdateLocalConfirmationDialog(() =>
                {
                    Task.Run(() => beatmapImporter.Import(new[] { overEdits[index] }, parameters));
                    ask(index + 1);
                }, () => ask(index + 1)));
            }
        }

        /// <summary>Whether the package is another version of a set that is here with local edits. One that holds the edited difficulties replaces nothing.</summary>
        private bool replacesLocalEdits(ImportTask task)
        {
            try
            {
                // The importer reads (and closes) the stream of a task itself.
                using var reader = (task.Stream is MemoryStream stream ? new ImportTask(new MemoryStream(stream.ToArray()), task.Path) : new ImportTask(task.Path)).GetReader();

                string[] charts = reader.Filenames.Where(TypeBeatFileExtensions.IsDifficulty).ToArray();

                if (charts.Length == 0)
                    return false;

                int onlineId = ReadInfo(reader.GetStream(charts[0])).BeatmapSet?.OnlineID ?? -1;

                if (onlineId <= 0)
                    return false;

                var hashes = charts.Select(c => reader.GetStream(c).ComputeMD5Hash()).ToHashSet();

                return QueryBeatmapSet(s => s.OnlineID == onlineId && !s.DeletePending)?.PerformRead(s => s.HasLocalEdits && !s.Beatmaps.All(b => hashes.Contains(b.MD5Hash))) == true;
            }
            catch (Exception e)
            {
                // The import says what is wrong with the package.
                Logger.Log($"{task} could not be read ahead of its import: {e.Message}", LoggingTarget.Database);
                return false;
            }
        }

        public Task<IEnumerable<Live<BeatmapSetInfo>>> Import(ProgressNotification notification, ImportTask[] tasks, ImportParameters parameters = default) =>
            beatmapImporter.Import(notification, tasks, parameters);

        /// <summary>
        /// Imports archives exactly as <see cref="Import(ImportTask[], ImportParameters)"/> does (one posted
        /// progress notification), but hands back the imported sets, for a caller that stores user data on
        /// them afterwards (the song importer's aligner vocal mode).
        /// </summary>
        public Task<IEnumerable<Live<BeatmapSetInfo>>> ImportReturningSets(params string[] paths)
        {
            var notification = new ProgressNotification { State = ProgressNotificationState.Active };
            PostNotification?.Invoke(notification);
            return Import(notification, paths.Select(p => new ImportTask(p)).ToArray());
        }

        public Task<Live<BeatmapSetInfo>?> Import(ImportTask task, ImportParameters parameters = default, CancellationToken cancellationToken = default) =>
            beatmapImporter.Import(task, parameters, cancellationToken);

        public Live<BeatmapSetInfo>? Import(BeatmapSetInfo item, ArchiveReader? archive = null, CancellationToken cancellationToken = default) =>
            beatmapImporter.ImportModel(item, archive, default, cancellationToken);

        public IEnumerable<string> HandledExtensions => beatmapImporter.HandledExtensions;

        #endregion

        #region Implementation of IWorkingBeatmapCache

        /// <summary>
        /// Retrieve a <see cref="WorkingBeatmap"/> instance for the provided <see cref="BeatmapInfo"/>
        /// </summary>
        /// <param name="beatmapInfo">The beatmap to lookup.</param>
        /// <param name="refetch">Whether to force a refetch from the database to ensure <see cref="BeatmapInfo"/> is up-to-date.</param>
        /// <returns>A <see cref="WorkingBeatmap"/> instance correlating to the provided <see cref="BeatmapInfo"/>.</returns>
        public WorkingBeatmap GetWorkingBeatmap(BeatmapInfo? beatmapInfo, bool refetch = false)
        {
            if (beatmapInfo != null)
            {
                if (refetch)
                    workingBeatmapCache.Invalidate(beatmapInfo);

                // Detached beatmapsets don't come with files as an optimisation (see `RealmObjectExtensions.beatmap_set_mapper`).
                // If we seem to be missing files, now is a good time to re-fetch.
                bool missingFiles = beatmapInfo.BeatmapSet?.Files.Count == 0;

                if (beatmapInfo.IsManaged)
                {
                    beatmapInfo = beatmapInfo.Detach();
                }
                else if (refetch || missingFiles)
                {
                    Guid id = beatmapInfo.ID;
                    beatmapInfo = Realm.Run(r => r.Find<BeatmapInfo>(id)?.Detach()) ?? beatmapInfo;
                }

                Debug.Assert(beatmapInfo.IsManaged != true);
            }

            return workingBeatmapCache.GetWorkingBeatmap(beatmapInfo);
        }

        WorkingBeatmap IWorkingBeatmapCache.GetWorkingBeatmap(BeatmapInfo beatmapInfo) => GetWorkingBeatmap(beatmapInfo);
        void IWorkingBeatmapCache.Invalidate(BeatmapSetInfo beatmapSetInfo) => workingBeatmapCache.Invalidate(beatmapSetInfo);
        void IWorkingBeatmapCache.Invalidate(BeatmapInfo beatmapInfo) => workingBeatmapCache.Invalidate(beatmapInfo);

        public event Action<WorkingBeatmap>? OnInvalidated
        {
            add => workingBeatmapCache.OnInvalidated += value;
            remove => workingBeatmapCache.OnInvalidated -= value;
        }

        public override bool IsAvailableLocally(BeatmapSetInfo model)
        {
            throw new InvalidOperationException($"Use overload with {nameof(IBeatmapInfo)} parameter instead.");
        }

        public bool IsAvailableLocally(IBeatmapInfo model)
        {
            return Realm.Run(r => r.All<BeatmapInfo>()
                                   .Filter($@"{nameof(BeatmapInfo.BeatmapSet)}.{nameof(BeatmapSetInfo.DeletePending)} == false")
                                   .Filter($@"{nameof(BeatmapInfo.OnlineID)} == $0 AND {nameof(BeatmapInfo.MD5Hash)} == {nameof(BeatmapInfo.OnlineMD5Hash)}", model.OnlineID)
                                   .Any());
        }

        #endregion

        #region Implementation of IPostImports<out BeatmapSetInfo>

        public Action<IEnumerable<Live<BeatmapSetInfo>>>? PresentImport
        {
            set => beatmapImporter.PresentImport = value;
        }

        #endregion

        public override string HumanisedModelName => "beatmap";
    }

    /// <summary>
    /// Delegate type for beatmap processing callbacks.
    /// </summary>
    /// <param name="beatmapSet">The beatmap set to be processed.</param>
    /// <param name="lookupScope">The scope to use when looking up metadata.</param>
    public delegate void ProcessBeatmapDelegate(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope);
}
