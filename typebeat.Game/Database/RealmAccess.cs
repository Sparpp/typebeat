// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Development;
using osu.Framework.Extensions;
using osu.Framework.Input.Bindings;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Statistics;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Legacy;
using typebeat.Game.Configuration;
using typebeat.Game.Extensions;
using typebeat.Game.Input;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Scoring.Legacy;
using typebeat.Game.Skinning;
using typebeat.Game.Utils;
using osuTK.Input;
using Realms;
using Realms.Exceptions;

namespace typebeat.Game.Database
{
    /// <summary>
    /// A factory which provides safe access to the realm storage backend.
    /// </summary>
    public class RealmAccess : IDisposable
    {
        private readonly Storage storage;

        /// <summary>
        /// The filename of this realm.
        /// </summary>
        public readonly string Filename;

        private readonly SynchronizationContext? updateThreadSyncContext;

        /// <summary>
        /// Version history:
        /// 6    ~2021-10-18   First tracked version.
        /// 7    2021-10-18    Changed OnlineID fields to non-nullable to add indexing support.
        /// 8    2021-10-29    Rebind scroll adjust keys to not have control modifier.
        /// 9    2021-11-04    Converted BeatmapMetadata.Author from string to RealmUser.
        /// 10   2021-11-22    Use ShortName instead of RulesetID for ruleset settings.
        /// 11   2021-11-22    Use ShortName instead of RulesetID for ruleset key bindings.
        /// 12   2021-11-24    Add Status to RealmBeatmapSet.
        /// 13   2022-01-13    Final migration of beatmaps and scores to realm (multiple new storage fields).
        /// 14   2022-03-01    Added BeatmapUserSettings to BeatmapInfo.
        /// 15   2022-07-13    Added LastPlayed to BeatmapInfo.
        /// 16   2022-07-15    Removed HasReplay from ScoreInfo.
        /// 17   2022-07-16    Added CountryCode to RealmUser.
        /// 18   2022-07-19    Added OnlineMD5Hash and LastOnlineUpdate to BeatmapInfo.
        /// 19   2022-07-19    Added DateSubmitted and DateRanked to BeatmapSetInfo.
        /// 20   2022-07-21    Added LastAppliedDifficultyVersion to RulesetInfo, changed default value of BeatmapInfo.StarRating to -1.
        /// 21   2022-07-27    Migrate collections to realm (BeatmapCollection).
        /// 22   2022-07-31    Added ModPreset.
        /// 23   2022-08-01    Added LastLocalUpdate to BeatmapInfo.
        /// 24   2022-08-22    Added MaximumStatistics to ScoreInfo.
        /// 25   2022-09-18    Remove skins to add with new naming.
        /// 26   2023-02-05    Added BeatmapHash to ScoreInfo.
        /// 27   2023-06-06    Added EditorTimestamp to BeatmapInfo.
        /// 28   2023-06-08    Added IsLegacyScore to ScoreInfo, parsed from replay files.
        /// 29   2023-06-12    Run migration of old lazer scores to be best-effort in the new scoring number space. No actual realm changes.
        /// 30   2023-06-16    Run migration of old lazer scores again. This time with more correct rounding considerations.
        /// 31   2023-06-26    Add Version and LegacyTotalScore to ScoreInfo, set Version to 30000002 and copy TotalScore into LegacyTotalScore for legacy scores.
        /// 32   2023-07-09    Populate legacy scores with the ScoreV2 mod (and restore TotalScore to the legacy total for such scores) using replay files.
        /// 33   2023-08-16    Reset default chat toggle key binding to avoid conflict with newly added leaderboard toggle key binding.
        /// 34   2023-08-21    Add BackgroundReprocessingFailed flag to ScoreInfo to track upgrade failures.
        /// 35   2023-10-16    Clear key combinations of keybindings that are assigned to more than one action in a given settings section.
        /// 36   2023-10-26    Add LegacyOnlineID to ScoreInfo. Move osu_scores_*_high IDs stored in OnlineID to LegacyOnlineID. Reset anomalous OnlineIDs.
        /// 38   2023-12-10    Add EndTimeObjectCount and TotalObjectCount to BeatmapInfo.
        /// 39   2023-12-19    Migrate any EndTimeObjectCount and TotalObjectCount values of 0 to -1 to better identify non-calculated values.
        /// 40   2023-12-21    Add ScoreInfo.Version to keep track of which build scores were set on.
        /// 41   2024-04-17    Add ScoreInfo.TotalScoreWithoutMods for future mod multiplier rebalances.
        /// 42   2024-08-07    Update mania key bindings to reflect changes to ManiaAction
        /// 43   2024-10-14    Reset keybind for toggling FPS display to avoid conflict with "convert to stream" in the editor, if not already changed by user.
        /// 44   2024-11-22    Removed several properties from BeatmapInfo which did not need to be persisted to realm.
        /// 45   2024-12-23    Change beat snap divisor adjust defaults to be Ctrl+Scroll instead of Ctrl+Shift+Scroll, if not already changed by user.
        /// 46   2024-12-26    Change beat snap divisor bindings to match stable directionality ¯\_(ツ)_/¯.
        /// 47   2025-01-21    Remove right mouse button binding for absolute scroll. Never use mouse buttons (or scroll) for global actions.
        /// 48   2025-03-19    Clear online status for all qualified beatmaps (some were stuck in a qualified state due to local caching issues).
        /// 49   2025-06-10    Reset the LegacyOnlineID to -1 for all scores that have it set to 0 (which is semantically the same) for consistency of handling with OnlineID.
        /// 50   2025-07-11    Add UserTags to BeatmapMetadata.
        /// 51   2025-07-22    Add ScoreInfo.Pauses.
        /// 52   2026-07-15    type!beat ruleset claimed online ruleset ID 0 (ILegacyRuleset); update rows cached with OnlineID -1.
        /// 53   2026-07-27    Added IntroPoolInclusion to BeatmapUserSettings (song select's "Use on game intro" toggle).
        /// 54   2026-07-31    Added Language to BeatmapMetadata (mapper-declared song language, required for submission).
        /// 55   2026-09-18    Added AudioGain to BeatmapMetadata (the map's own track gain), filled in
        ///                    as "no gain change" on every existing row: the column's realm default
        ///                    (0) would otherwise read as silence for every map already installed.
        /// 56   2026-09-19    Chord type!beat's two recovery gestures with the platform's editing
        ///                    modifier by default (Command on macOS, Ctrl elsewhere); drop the old
        ///                    Ctrl rows on macOS, if not already changed by user, so the key store
        ///                    re-inserts the platform's own default.
        /// 57   2026-09-27    Added LyricFont and LyricFontFile to BeatmapMetadata (the mapper-chosen
        ///                    typing font and its optionally bundled file). No migration body: unlike
        ///                    AudioGain, realm's own default for a required string column (empty)
        ///                    already means "no font chosen" for every existing row.
        /// 58   2026-09-28    Added IntroPoolInclusion to BeatmapSetInfo: "Use on game intro" is a per-SET
        ///                    toggle now. Each set's value is derived from the old per-difficulty
        ///                    BeatmapUserSettings.IntroPoolInclusion (any true wins, all false stays out,
        ///                    anything else follows the beatdrops); the old field stays, unread.
        /// 59   2026-09-29    Added TargetWpm and HasIntroBeatdrop to BeatmapInfo (song select's "Group by WPM"
        ///                    and "Enabled on intro"), filled in as "not yet processed" (TargetWpm -1, the
        ///                    StarRating sentinel, which also gates HasIntroBeatdrop) on every existing row:
        ///                    the column's realm default (0) would otherwise read as a processed paceless map.
        ///                    BackgroundDataStoreProcessor backfills both. See StoredBeatmapFacts.
        /// 60   2026-09-30    No new columns. Mark every BeatmapInfo unprocessed again (TargetWpm -1) so the
        ///                    background pass re-decodes the whole library once: imports never copied the
        ///                    file's Language, AudioGain, LyricFont and LyricFontFile onto the realm row, and
        ///                    the pass now heals them from the decode it already makes.
        /// 61   2026-10-02    Added AlignerVocalMode to BeatmapSetInfo (the mapper's per-set choice of how the
        ///                    local auto-aligner times the words). No migration body: the column's realm
        ///                    default (0) is AlignerVocalMode.Aligned, what every existing set already means.
        /// 62   2026-10-03    Added OnlineVersionLastUpdated to BeatmapSetInfo (the online set version this local
        ///                    copy corresponds to, so UPDATE is offered for a version cut that changes no .osu
        ///                    bytes, e.g. a stem-only version). No migration body: the column's realm default
        ///                    (null) means "no version recorded yet", and the next lookup adopts the current
        ///                    online version (see BeatmapSetInfo.AdoptOnlineVersion).
        /// 63   2026-10-03    Added OnlineVersionHasVocalsStem to BeatmapSetInfo (whether the online version
        ///                    carries a vocals stem, so UPDATE is offered when the local copy lacks a file
        ///                    the online version has: a stem-only version cut leaves every .osu MD5
        ///                    unchanged, so the version baseline alone cannot see it once adopted). No
        ///                    migration body: the column's realm default (false) means "no stem known", and
        ///                    the next lookup records the real value (see
        ///                    BeatmapSetInfo.RecordOnlineVocalsStem).
        /// 64   2026-10-03    Added HasLocalVocalsStem to BeatmapSetInfo (whether the LOCAL copy carries a
        ///                    vocals stem). Backfills every existing set from its own file list in the
        ///                    migration body: the online stem arm compared against VocalsStem.FilenameIn(set),
        ///                    but the song-select carousel holds DETACHED sets whose Files the detach mapper
        ///                    strips, so a set that had the stem still read as missing it and the UPDATE
        ///                    offer never cleared. A scalar recorded at import/update and backfilled here is
        ///                    copied by the detach mapper, so the carousel sees the real value.
        /// 65   2026-10-04    Replaced BeatmapSetInfo's OnlineVersionHasVocalsStem and HasLocalVocalsStem with
        ///                    OnlineFileManifest and LocalFileManifest (one manifest string over every tracked
        ///                    set file kind, see SetFileManifest), so the next tracked kind needs no schema
        ///                    change. LocalFileManifest is backfilled from each set's own file list; the online
        ///                    value is carried over from the old stem flag where it was set, and left null
        ///                    ("not reported yet", which offers nothing) elsewhere for the next lookup to fill.
        ///                    Also dropped BeatmapUserSettings.IntroPoolInclusion, unread since schema 58 (whose
        ///                    migration now reads the old per-difficulty values off the old realm).
        /// 66   2026-10-05    Add RealmOnlineAsset (the online asset disk cache). Upstream osu!'s schema 52,
        ///                    renumbered: type!beat had already used 52-65. No migration body: a new
        ///                    table only needs the version bump.
        /// 67   2026-10-30    Removed OnlineVersionLastUpdated from BeatmapSetInfo (backlog 449: the UPDATE offer
        ///                    is lazer's per-difficulty MD5 plus the tracked-file manifest; a status or metadata
        ///                    change on the server no longer offers UPDATE). No migration body: realm drops the
        ///                    column.
        /// 68   2026-11-15    BeatmapMetadata's single int Language column became the Languages text column (backlog 472: a
        ///                    map may declare several song languages), holding the persisted ids comma separated. The
        ///                    migration body carries every existing single value over as a one-entry list; an
        ///                    unspecified map (id 0) stays empty, which is the new "not chosen".
        /// 69   2026-12-19    Added AverageWpm to BeatmapInfo (song select's "wpm" and "cpm" search filters), filled in
        ///                    as "not yet processed" (-1) on every existing row, as 59 did for TargetWpm.
        ///                    BackgroundDataStoreProcessor backfills it. TargetWpm is left alone, so grouping and
        ///                    sorting by WPM keep working meanwhile. See StoredBeatmapFacts.
        /// 70   2026-12-20    Added FreestylePercentage to BeatmapInfo (song select's "freestyle" search filter), filled in
        ///                    the same way.
        /// 71   2026-12-22    Added KeepsOnlineIds to BeatmapSetInfo (a set that went back to a version and is not
        ///                    submitted yet). No migration body: the column's realm default (false) is right for every
        ///                    existing set.
        /// 72   2026-12-24    The editor's paste, paste timings, clone and find moved from Ctrl to Command by default on
        ///                    macOS: rows still on the old default are dropped there, as 56 did for the typing gestures.
        /// 73   2026-12-25    Scores set by a client from before the 300000/700000 score weighting but stored with the version
        ///                    of today's (an imported replay always got the latest) go back to the version before it, so
        ///                    that BackgroundDataStoreProcessor converts their totals along with the other old ones.
        /// 74   2026-12-25    Added OnlineDifficulties to BeatmapSetInfo (the online set's difficulties, so UPDATE is offered when
        ///                    the local copy lacks one). No migration body: null means "not reported yet", which offers
        ///                    nothing, and the next lookup fills it in.
        /// 75   2026-12-25    Added OnlineVersionNo to BeatmapSetInfo (the online version a copy was made from). No migration
        ///                    body: null, "unknown", is right for every existing set.
        /// </summary>
        private const int schema_version = 75;

        /// <summary>
        /// The version of the database this build writes. A build with a lower one can't open it. The release scripts read it from the
        /// line above and publish it with every release (see <see cref="Updater.ReleaseStreams.DatabaseVersionOf"/>).
        /// </summary>
        public static int SchemaVersion => schema_version;

        /// <summary>
        /// Lock object which is held during <see cref="BlockAllOperations"/> sections, blocking realm retrieval during blocking periods.
        /// </summary>
        private readonly SemaphoreSlim realmRetrievalLock = new SemaphoreSlim(1);

        /// <summary>
        /// This <see cref="CancellationTokenSource"/> is cancelled on disposal
        /// so that all callers of <see cref="getRealmInstance"/> who are blocked on <see cref="realmRetrievalLock"/>
        /// can hard-fail the retrieval rather than spin on the semaphore forever.
        /// </summary>
        private readonly CancellationTokenSource realmRetrievalCancellation = new CancellationTokenSource();

        private readonly CountdownEvent pendingAsyncOperations = new CountdownEvent(0);

        /// <summary>
        /// <c>true</c> when the current thread has already entered the <see cref="realmRetrievalLock"/>.
        /// </summary>
        private readonly ThreadLocal<bool> currentThreadHasRealmRetrievalLock = new ThreadLocal<bool>();

        /// <summary>
        /// Holds a map of functions registered via <see cref="RegisterCustomSubscription"/> and <see cref="RegisterForNotifications{T}"/> and a coinciding action which when triggered,
        /// will unregister the subscription from realm.
        ///
        /// Put another way, the key is an action which registers the subscription with realm. The returned <see cref="IDisposable"/> from the action is stored as the value and only
        /// used internally.
        ///
        /// Entries in this dictionary are only removed when a consumer signals that the subscription should be permanently ceased (via their own <see cref="IDisposable"/>).
        /// </summary>
        private readonly Dictionary<Func<Realm, IDisposable?>, IDisposable?> customSubscriptionsResetMap = new Dictionary<Func<Realm, IDisposable?>, IDisposable?>();

        /// <summary>
        /// Holds a map of functions registered via <see cref="RegisterForNotifications{T}"/> and a coinciding action which when triggered,
        /// fires a change set event with an empty collection. This is used to inform subscribers when the main realm instance gets recycled, and ensure they don't use invalidated
        /// managed realm objects from a previous firing.
        /// </summary>
        private readonly Dictionary<Func<Realm, IDisposable?>, Action> notificationsResetMap = new Dictionary<Func<Realm, IDisposable?>, Action>();

        private static readonly GlobalStatistic<int> realm_instances_created = GlobalStatistics.Get<int>(@"Realm", @"Instances (Created)");

        private static readonly GlobalStatistic<int> total_subscriptions = GlobalStatistics.Get<int>(@"Realm", @"Subscriptions");

        private static readonly GlobalStatistic<int> total_reads_update = GlobalStatistics.Get<int>(@"Realm", @"Reads (Update)");

        private static readonly GlobalStatistic<int> total_reads_async = GlobalStatistics.Get<int>(@"Realm", @"Reads (Async)");

        private static readonly GlobalStatistic<int> total_writes_update = GlobalStatistics.Get<int>(@"Realm", @"Writes (Update)");

        private static readonly GlobalStatistic<int> total_writes_async = GlobalStatistics.Get<int>(@"Realm", @"Writes (Async)");

        private Realm? updateRealm;

        /// <summary>
        /// Tracks whether a realm was ever fetched from this instance.
        /// After a fetch occurs, blocking operations will be guaranteed to restore any subscriptions.
        /// </summary>
        private bool hasInitialisedOnce;

        private bool isSendingNotificationResetEvents;

        public Realm Realm => ensureUpdateRealm();

        private const string realm_extension = @".realm";

        private Realm ensureUpdateRealm()
        {
            if (isSendingNotificationResetEvents)
                throw new InvalidOperationException("Cannot retrieve a realm context from a notification callback during a blocking operation.");

            if (!ThreadSafety.IsUpdateThread)
                throw new InvalidOperationException(@$"Use {nameof(getRealmInstance)} when performing realm operations from a non-update thread");

            if (updateRealm == null)
            {
                updateRealm = getRealmInstance();
                hasInitialisedOnce = true;

                Logger.Log(@$"Opened realm ""{updateRealm.Config.DatabasePath}"" at version {updateRealm.Config.SchemaVersion}");

                // Resubscribe any subscriptions
                foreach (var action in customSubscriptionsResetMap.Keys.ToArray())
                    registerSubscription(action);
            }

            Debug.Assert(updateRealm != null);

            return updateRealm;
        }

        internal static bool CurrentThreadSubscriptionsAllowed => current_thread_subscriptions_allowed.Value;

        private static readonly ThreadLocal<bool> current_thread_subscriptions_allowed = new ThreadLocal<bool>();

        /// <summary>
        /// Construct a new instance.
        /// </summary>
        /// <param name="storage">The game storage which will be used to create the realm backing file.</param>
        /// <param name="filename">The filename to use for the realm backing file. A ".realm" extension will be added automatically if not specified.</param>
        /// <param name="updateThread">The game update thread, used to post realm operations into a thread-safe context.</param>
        public RealmAccess(Storage storage, string filename, GameThread? updateThread = null)
        {
            this.storage = storage;

            updateThreadSyncContext = updateThread?.SynchronizationContext ?? SynchronizationContext.Current;

            Filename = filename;

            if (!Filename.EndsWith(realm_extension, StringComparison.Ordinal))
                Filename += realm_extension;

#if DEBUG
            if (!DebugUtils.IsNUnitRunning)
                applyFilenameSchemaSuffix(ref Filename);
#endif

            // `prepareFirstRealmAccess()` triggers the first `getRealmInstance` call, which will implicitly run realm migrations and bring the schema up-to-date.
            using (var realm = prepareFirstRealmAccess())
                cleanupPendingDeletions(realm);
        }

        /// <summary>
        /// Some developers may be annoyed if a newer version migration (ie. caused by testing a pull request)
        /// cause their test database to be unusable with previous versions.
        /// To get around this, store development databases against their realm version.
        /// Note that this means changes made on newer realm versions will disappear.
        /// </summary>
        private void applyFilenameSchemaSuffix(ref string filename)
        {
            string originalFilename = filename;

            filename = getVersionedFilename(schema_version);

            // First check if the current realm version already exists...
            if (storage.Exists(filename))
                return;

            // Check for a previous version we can use as a base database to migrate from...
            for (int i = schema_version - 1; i >= 0; i--)
            {
                string previousFilename = getVersionedFilename(i);

                if (storage.Exists(previousFilename))
                {
                    copyPreviousVersion(previousFilename, filename);
                    return;
                }
            }

            // Finally, check for  a non-versioned file exists (aka before this method was added)...
            if (storage.Exists(originalFilename))
                copyPreviousVersion(originalFilename, filename);

            void copyPreviousVersion(string previousFilename, string newFilename)
            {
                using (var previous = storage.GetStream(previousFilename))
                using (var current = storage.CreateFileSafely(newFilename))
                {
                    Logger.Log(@$"Copying previous realm database {previousFilename} to {newFilename} for migration to schema version {schema_version}");
                    previous.CopyTo(current);
                }
            }

            string getVersionedFilename(int version) => originalFilename.Replace(realm_extension, $"_{version}{realm_extension}");
        }

        private void attemptRecoverFromFile(string recoveryFilename)
        {
            Logger.Log($@"Performing recovery from {recoveryFilename}", LoggingTarget.Database);

            // First check the user hasn't started to use the database that is in place..
            try
            {
                using (var realm = Realm.GetInstance(getConfiguration()))
                {
                    if (realm.All<ScoreInfo>().Any())
                    {
                        Logger.Log(@"Recovery aborted as the existing database has scores set already.", LoggingTarget.Database);
                        Logger.Log($@"To perform recovery, delete {OsuGameBase.CLIENT_DATABASE_FILENAME} while type!beat is not running.", LoggingTarget.Database);
                        return;
                    }
                }
            }
            catch
            {
                // Even if reading the in place database fails, still attempt to recover.
            }

            // Then check that the database we are about to attempt recovery can actually be recovered on this version..
            try
            {
                using (Realm.GetInstance(getConfiguration(recoveryFilename)))
                {
                    // Don't need to do anything, just check that opening the realm works correctly.
                }
            }
            catch
            {
                Logger.Log(@"Recovery aborted as the newer version could not be loaded by this type!beat version.", LoggingTarget.Database);
                return;
            }

            // For extra safety, also store the temporarily-used database which we are about to replace.
            createBackup($"{Filename.Replace(realm_extension, string.Empty)}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}_newer_version_before_recovery{realm_extension}");

            storage.Delete(Filename);

            using (var inputStream = storage.GetStream(recoveryFilename))
            using (var outputStream = storage.CreateFileSafely(Filename))
                inputStream.CopyTo(outputStream);

            storage.Delete(recoveryFilename);
            Logger.Log(@"Recovery complete!", LoggingTarget.Database);
        }

        private Realm prepareFirstRealmAccess()
        {
            string newerVersionFilename = $"{Filename.Replace(realm_extension, string.Empty)}_newer_version{realm_extension}";

            // Attempt to recover a newer database version if available.
            if (storage.Exists(newerVersionFilename))
            {
                Logger.Log(@"A newer realm database has been found, attempting recovery...", LoggingTarget.Database);
                attemptRecoverFromFile(newerVersionFilename);
            }

            try
            {
                // Some platforms' realm implementation (including windows) don't update modified time on open.
                // Let's do this explicitly as some users may depend on it roughly aligning to usage expectations.
                string fullPath = storage.GetFullPath(Filename);
                var fi = new FileInfo(fullPath);
                if (fi.Exists)
                    fi.LastWriteTime = DateTime.Now;
            }
            catch { }

            try
            {
                return getRealmInstance();
            }
            catch (Exception e)
            {
                // See https://github.com/realm/realm-core/blob/master/src%2Frealm%2Fobject-store%2Fobject_store.cpp#L1016-L1022
                // This is the best way we can detect a schema version downgrade.
                if (e.Message.StartsWith(@"Provided schema version", StringComparison.Ordinal))
                {
                    Logger.Error(e, "Your local database is too new to work with this version of type!beat. Please close type!beat and install the latest release to recover your data.");

                    // If a newer version database already exists, don't create another backup. We can presume that the first backup is the one we care about.
                    if (!storage.Exists(newerVersionFilename))
                        createBackup(newerVersionFilename);
                }
                else
                {
                    // This error can occur due to file handles still being open by a previous instance.
                    // If this is the case, rather than assuming the realm file is corrupt, block game startup.
                    if (e.Message.StartsWith("SetEndOfFile() failed", StringComparison.Ordinal))
                    {
                        // This will throw if the realm file is not available for write access after 5 seconds.
                        FileUtils.AttemptOperation(() =>
                        {
                            if (storage.Exists(Filename))
                            {
                                using (var _ = storage.GetStream(Filename, FileAccess.ReadWrite))
                                {
                                }
                            }
                        }, 20);

                        // If the above eventually succeeds, try and continue startup as per normal.
                        // This may throw again but let's allow it to, and block startup.
                        return getRealmInstance();
                    }

                    Logger.Error(e, "Realm startup failed with unrecoverable error; starting with a fresh database. A backup of your database has been made.");
                    createBackup($"{Filename.Replace(realm_extension, string.Empty)}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}_corrupt{realm_extension}");
                }

                storage.Delete(Filename);
                return getRealmInstance();
            }
        }

        private void cleanupPendingDeletions(Realm realm)
        {
            try
            {
                using (var transaction = realm.BeginWrite())
                {
                    var pendingDeleteScores = realm.All<ScoreInfo>().Where(s => s.DeletePending);

                    foreach (var score in pendingDeleteScores)
                        realm.Remove(score);

                    var pendingDeleteSets = realm.All<BeatmapSetInfo>().Where(s => s.DeletePending);

                    foreach (var beatmapSet in pendingDeleteSets)
                    {
                        foreach (var beatmap in beatmapSet.Beatmaps)
                        {
                            realm.Remove(beatmap.Metadata);
                            realm.Remove(beatmap);
                        }

                        realm.Remove(beatmapSet);
                    }

                    var pendingDeleteSkins = realm.All<SkinInfo>().Where(s => s.DeletePending);

                    foreach (var s in pendingDeleteSkins)
                        realm.Remove(s);

                    var pendingDeletePresets = realm.All<ModPreset>().Where(s => s.DeletePending);

                    foreach (var s in pendingDeletePresets)
                        realm.Remove(s);

                    var onlineAssetAccessCutoff = DateTimeOffset.Now.AddMonths(-1);
                    var pendingDeleteOnlineAssets = realm.All<RealmOnlineAsset>().Where(a => a.LastAccessed < onlineAssetAccessCutoff);

                    foreach (var a in pendingDeleteOnlineAssets)
                        realm.Remove(a);

                    transaction.Commit();
                }

                // clean up files after dropping any pending deletions.
                // in the future we may want to only do this when the game is idle, rather than on every startup.
                new RealmFileStore(this, storage).Cleanup();
            }
            catch (Exception e)
            {
                Logger.Error(e, "Failed to clean up unused files. This is not critical but please report if it happens regularly.");
            }
        }

        /// <summary>
        /// Compact this realm.
        /// </summary>
        /// <returns></returns>
        public bool Compact() => Realm.Compact(getConfiguration());

        /// <summary>
        /// Run work on realm with a return value.
        /// </summary>
        /// <param name="action">The work to run.</param>
        /// <typeparam name="T">The return type.</typeparam>
        public T Run<T>(Func<Realm, T> action)
        {
            if (ThreadSafety.IsUpdateThread)
            {
                total_reads_update.Value++;
                return action(Realm);
            }

            total_reads_async.Value++;
            using (var realm = getRealmInstance())
                return action(realm);
        }

        /// <summary>
        /// Run work on realm.
        /// </summary>
        /// <param name="action">The work to run.</param>
        public void Run(Action<Realm> action)
        {
            if (ThreadSafety.IsUpdateThread)
            {
                total_reads_update.Value++;
                action(Realm);
            }
            else
            {
                total_reads_async.Value++;
                using (var realm = getRealmInstance())
                    action(realm);
            }
        }

        /// <summary>
        /// Run work on realm on a TPL thread, in a way that ensures that the realm isn't disposed before the work is done.
        /// </summary>
        /// <param name="action">The work to run.</param>
        /// <param name="token">Cancels the work if it has not started.</param>
        /// <param name="after">A task to let finish first, whatever its outcome.</param>
        public Task<T> RunAsync<T>(Func<Realm, T> action, CancellationToken token = default, Task? after = null)
        {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            // Required to ensure the read is tracked and accounted for before disposal.
            // Can potentially be avoided if we have a need to do so in the future.
            if (!ThreadSafety.IsUpdateThread)
                throw new InvalidOperationException($@"{nameof(RunAsync)} must be called from the update thread.");

            // CountdownEvent will fail if already at zero.
            if (!pendingAsyncOperations.TryAddCount())
                pendingAsyncOperations.Reset(1);

            var task = after == null
                ? Task.Run(() => Run(action), token)
                : after.ContinueWith(_ => Run(action), token, TaskContinuationOptions.None, TaskScheduler.Default);

            // Signal regardless of outcome. A token cancelled before the task starts means the body never runs,
            // and a throwing action never reaches the end of it; either way an unsignalled count stalls Dispose for 10s.
            task.ContinueWith(_ => pendingAsyncOperations.Signal(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

            return task;
        }

        /// <summary>
        /// Write changes to realm.
        /// </summary>
        /// <param name="action">The work to run.</param>
        public T Write<T>(Func<Realm, T> action)
        {
            if (ThreadSafety.IsUpdateThread)
            {
                total_writes_update.Value++;
                return Realm.Write(action);
            }
            else
            {
                total_writes_async.Value++;

                using (var realm = getRealmInstance())
                    return realm.Write(action);
            }
        }

        /// <summary>
        /// Write changes to realm.
        /// </summary>
        /// <param name="action">The work to run.</param>
        public void Write(Action<Realm> action)
        {
            if (ThreadSafety.IsUpdateThread)
            {
                total_writes_update.Value++;
                Realm.Write(action);
            }
            else
            {
                total_writes_async.Value++;

                using (var realm = getRealmInstance())
                    realm.Write(action);
            }
        }

        /// <summary>
        /// Write changes to realm asynchronously, guaranteeing order of execution.
        /// </summary>
        /// <param name="action">The work to run.</param>
        public Task WriteAsync(Action<Realm> action)
        {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            // Required to ensure the write is tracked and accounted for before disposal.
            // Can potentially be avoided if we have a need to do so in the future.
            if (!ThreadSafety.IsUpdateThread)
                throw new InvalidOperationException(@$"{nameof(WriteAsync)} must be called from the update thread.");

            // CountdownEvent will fail if already at zero.
            if (!pendingAsyncOperations.TryAddCount())
                pendingAsyncOperations.Reset(1);

            // Regardless of calling Realm.GetInstance or Realm.GetInstanceAsync, there is a blocking overhead on retrieval.
            // Adding a forced Task.Run resolves this.
            var writeTask = Task.Run(async () =>
            {
                total_writes_async.Value++;

                // Not attempting to use Realm.GetInstanceAsync as there's seemingly no benefit to us (for now) and it adds complexity due to locking
                // concerns in getRealmInstance(). On a quick check, it looks to be more suited to cases where realm is connecting to an online sync
                // server, which we don't use. May want to report upstream or revisit in the future.
                try
                {
                    using (var realm = getRealmInstance())
                        // ReSharper disable once AccessToDisposedClosure (WriteAsync should be marked as [InstantHandle]).
                        await realm.WriteAsync(() => action(realm)).ConfigureAwait(false);
                }
                finally
                {
                    // A throwing write must still release its count, or Dispose stalls for 10s.
                    pendingAsyncOperations.Signal();
                }
            });

            return writeTask;
        }

        /// <summary>
        /// Write changes to realm asynchronously, guaranteeing order of execution.
        /// </summary>
        /// <param name="action">The work to run.</param>
        public Task<T> WriteAsync<T>(Func<Realm, T> action)
        {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            // Required to ensure the write is tracked and accounted for before disposal.
            // Can potentially be avoided if we have a need to do so in the future.
            if (!ThreadSafety.IsUpdateThread)
                throw new InvalidOperationException(@$"{nameof(WriteAsync)} must be called from the update thread.");

            // CountdownEvent will fail if already at zero.
            if (!pendingAsyncOperations.TryAddCount())
                pendingAsyncOperations.Reset(1);

            // Regardless of calling Realm.GetInstance or Realm.GetInstanceAsync, there is a blocking overhead on retrieval.
            // Adding a forced Task.Run resolves this.
            var writeTask = Task.Run(async () =>
            {
                T result;
                total_writes_async.Value++;

                // Not attempting to use Realm.GetInstanceAsync as there's seemingly no benefit to us (for now) and it adds complexity due to locking
                // concerns in getRealmInstance(). On a quick check, it looks to be more suited to cases where realm is connecting to an online sync
                // server, which we don't use. May want to report upstream or revisit in the future.
                try
                {
                    using (var realm = getRealmInstance())
                        // ReSharper disable once AccessToDisposedClosure (WriteAsync should be marked as [InstantHandle]).
                        result = await realm.WriteAsync(() => action(realm)).ConfigureAwait(false);
                }
                finally
                {
                    // A throwing write must still release its count, or Dispose stalls for 10s.
                    pendingAsyncOperations.Signal();
                }

                return result;
            });

            return writeTask;
        }

        /// <summary>
        /// Subscribe to a realm collection and begin watching for asynchronous changes.
        /// </summary>
        /// <remarks>
        /// This adds type!beat specific thread and managed state safety checks on top of <see cref="IRealmCollection{T}.SubscribeForNotifications"/>.
        ///
        /// In addition to the documented realm behaviour, we have the additional requirement of handling subscriptions over potential realm instance recycle.
        /// When this happens, callback events will be automatically fired:
        /// - On recycle start, a callback with an empty collection and <c>null</c> <see cref="ChangeSet"/> will be invoked.
        /// - On recycle end, a standard initial realm callback will arrive, with <c>null</c> <see cref="ChangeSet"/> and an up-to-date collection.
        /// </remarks>
        /// <param name="query">The <see cref="IQueryable{T}"/> to observe for changes.</param>
        /// <typeparam name="T">Type of the elements in the list.</typeparam>
        /// <param name="callback">The callback to be invoked with the updated <see cref="IRealmCollection{T}"/>.</param>
        /// <returns>
        /// A subscription token. It must be kept alive for as long as you want to receive change notifications.
        /// To stop receiving notifications, call <see cref="IDisposable.Dispose"/>.
        /// </returns>
        /// <seealso cref="IRealmCollection{T}.SubscribeForNotifications"/>
        public IDisposable RegisterForNotifications<T>(Func<Realm, IQueryable<T>> query, NotificationCallbackDelegate<T> callback)
            where T : RealmObjectBase
        {
            Func<Realm, IDisposable?> action = realm => query(realm).QueryAsyncWithNotifications(callback);

            lock (notificationsResetMap)
            {
                // Store an action which is used when blocking to ensure consumers don't use results of a stale changeset firing.
                notificationsResetMap.Add(action, () => callback(new RealmResetEmptySet<T>(), null));
            }

            return RegisterCustomSubscription(action);
        }

        /// <summary>
        /// Subscribe to the property of a realm object to watch for changes.
        /// </summary>
        /// <remarks>
        /// On subscribing, unless the <paramref name="modelAccessor"/> does not match an object, an initial invocation of <paramref name="onChanged"/> will occur immediately.
        /// Further invocations will occur when the value changes, but may also fire on a realm recycle with no actual value change.
        /// </remarks>
        /// <param name="modelAccessor">A function to retrieve the relevant model from realm.</param>
        /// <param name="propertyLookup">A function to traverse to the relevant property from the model.</param>
        /// <param name="onChanged">A function to be invoked when a change of value occurs.</param>
        /// <typeparam name="TModel">The type of the model.</typeparam>
        /// <typeparam name="TProperty">The type of the property to be watched.</typeparam>
        /// <returns>
        /// A subscription token. It must be kept alive for as long as you want to receive change notifications.
        /// To stop receiving notifications, call <see cref="IDisposable.Dispose"/>.
        /// </returns>
        public IDisposable SubscribeToPropertyChanged<TModel, TProperty>(Func<Realm, TModel?> modelAccessor, Expression<Func<TModel, TProperty>> propertyLookup, Action<TProperty> onChanged)
            where TModel : RealmObjectBase
        {
            return RegisterCustomSubscription(_ =>
            {
                string propertyName = getMemberName(propertyLookup);

                var model = Run(modelAccessor);
                var propLookupCompiled = propertyLookup.Compile();

                if (model == null)
                    return null;

                model.PropertyChanged += onPropertyChanged;

                // Update initial value immediately.
                onChanged(propLookupCompiled(model));

                return new InvokeOnDisposal(() => model.PropertyChanged -= onPropertyChanged);

                void onPropertyChanged(object? sender, PropertyChangedEventArgs args)
                {
                    if (args.PropertyName == propertyName)
                        onChanged(propLookupCompiled(model));
                }
            });

            static string getMemberName(Expression<Func<TModel, TProperty>> expression)
            {
                if (!(expression is LambdaExpression lambda))
                    throw new ArgumentException("Outermost expression must be a lambda expression", nameof(expression));

                if (!(lambda.Body is MemberExpression memberExpression))
                    throw new ArgumentException("Lambda body must be a member access expression", nameof(expression));

                // TODO: nested access can be supported, with more iteration here
                // (need to iteratively soft-cast `memberExpression.Expression` into `MemberExpression`s until `lambda.Parameters[0]` is hit)
                if (memberExpression.Expression != lambda.Parameters[0])
                    throw new ArgumentException("Nested access expressions are not supported", nameof(expression));

                return memberExpression.Member.Name;
            }
        }

        /// <summary>
        /// Run work on realm that will be run every time the update thread realm instance gets recycled.
        /// </summary>
        /// <param name="action">The work to run. Return value should be an <see cref="IDisposable"/> from QueryAsyncWithNotifications, or an <see cref="InvokeOnDisposal"/> to clean up any bindings.</param>
        /// <returns>An <see cref="IDisposable"/> which should be disposed to unsubscribe any inner subscription.</returns>
        public IDisposable RegisterCustomSubscription(Func<Realm, IDisposable?> action)
        {
            if (updateThreadSyncContext == null)
                throw new InvalidOperationException("Attempted to register a realm subscription before update thread registration.");

            total_subscriptions.Value++;

            if (ThreadSafety.IsUpdateThread)
                updateThreadSyncContext.Send(_ => registerSubscription(action), null);
            else
                updateThreadSyncContext.Post(_ => registerSubscription(action), null);

            // This token is returned to the consumer.
            // When disposed, it will cause the registration to be permanently ceased (unsubscribed with realm and unregistered by this class).
            return new InvokeOnDisposal(() =>
            {
                if (ThreadSafety.IsUpdateThread)
                    updateThreadSyncContext.Send(_ => unsubscribe(), null);
                else
                    updateThreadSyncContext.Post(_ => unsubscribe(), null);

                void unsubscribe()
                {
                    if (customSubscriptionsResetMap.TryGetValue(action, out var unsubscriptionAction))
                    {
                        unsubscriptionAction?.Dispose();
                        customSubscriptionsResetMap.Remove(action);

                        lock (notificationsResetMap)
                        {
                            notificationsResetMap.Remove(action);
                        }

                        total_subscriptions.Value--;
                    }
                }
            });
        }

        private void registerSubscription(Func<Realm, IDisposable?> action)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            // Retrieve realm instance outside of flag update to ensure that the instance is retrieved,
            // as attempting to access it inside the subscription if it's not constructed would lead to
            // cyclic invocations of the subscription callback.
            var realm = Realm;

            Debug.Assert(!customSubscriptionsResetMap.TryGetValue(action, out var found) || found == null);

            current_thread_subscriptions_allowed.Value = true;
            customSubscriptionsResetMap[action] = action(realm);
            current_thread_subscriptions_allowed.Value = false;
        }

        private Realm getRealmInstance()
        {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            bool tookSemaphoreLock = false;

            try
            {
                // Ensure that the thread that currently has the `realmRetrievalLock` can retrieve nested contexts and not deadlock on itself.
                if (!currentThreadHasRealmRetrievalLock.Value)
                {
                    realmRetrievalLock.Wait(realmRetrievalCancellation.Token);
                    currentThreadHasRealmRetrievalLock.Value = true;
                    tookSemaphoreLock = true;
                }
                else
                {
                    // the semaphore is used to handle blocking of all realm retrieval during certain periods.
                    // once the semaphore has been taken by this code section, it is safe to retrieve further realm instances on the same thread.
                    // this can happen if a realm subscription is active and triggers a callback which has user code that calls `Run`.
                }

                realm_instances_created.Value++;

                return Realm.GetInstance(getConfiguration());
            }
            finally
            {
                if (tookSemaphoreLock)
                {
                    realmRetrievalLock.Release();
                    currentThreadHasRealmRetrievalLock.Value = false;
                }
            }
        }

        private RealmConfiguration getConfiguration(string? filename = null)
        {
            // This is currently the only usage of temporary files at the type!beat side.
            // If we use the temporary folder in more situations in the future, this should be moved to a higher level (helper method or OsuGameBase).
            string tempPathLocation = Path.Combine(Path.GetTempPath(), @"typebeat");
            if (!Directory.Exists(tempPathLocation))
                Directory.CreateDirectory(tempPathLocation);

            return new RealmConfiguration(storage.GetFullPath(filename ?? Filename, true))
            {
                SchemaVersion = schema_version,
                MigrationCallback = onMigration,
                FallbackPipePath = tempPathLocation,
            };
        }

        private void onMigration(Migration migration, ulong lastSchemaVersion)
        {
            for (ulong i = lastSchemaVersion + 1; i <= schema_version; i++)
                applyMigrationsForVersion(migration, i);
        }

        private void applyMigrationsForVersion(Migration migration, ulong targetVersion)
        {
            Logger.Log($"Running realm migration to version {targetVersion}...");
            Stopwatch stopwatch = new Stopwatch();

            var files = new RealmFileStore(this, storage);

            stopwatch.Start();

            switch (targetVersion)
            {
                case 7:
                    convertOnlineIDs<BeatmapInfo>();
                    convertOnlineIDs<BeatmapSetInfo>();
                    convertOnlineIDs<RulesetInfo>();

                    void convertOnlineIDs<T>() where T : RealmObject
                    {
                        string className = getMappedOrOriginalName(typeof(T));

                        // version was not bumped when the beatmap/ruleset models were added
                        // therefore we must manually check for their presence to avoid throwing on the `DynamicApi` calls.
                        if (!migration.OldRealm.Schema.TryFindObjectSchema(className, out _))
                            return;

                        var oldItems = migration.OldRealm.DynamicApi.All(className);
                        var newItems = migration.NewRealm.DynamicApi.All(className);

                        int itemCount = newItems.Count();

                        for (int i = 0; i < itemCount; i++)
                        {
                            dynamic oldItem = oldItems.ElementAt(i);
                            dynamic newItem = newItems.ElementAt(i);

                            long? nullableOnlineID = oldItem.OnlineID;
                            newItem.OnlineID = (int)(nullableOnlineID ?? -1);
                        }
                    }

                    break;

                case 8:
                {
                    // Ctrl -/+ now adjusts UI scale so let's clear any bindings which overlap these combinations.
                    // New defaults will be populated by the key store afterwards.
                    var keyBindings = migration.NewRealm.All<RealmKeyBinding>();

                    var increaseSpeedBinding = keyBindings.FirstOrDefault(k => k.ActionInt == (int)GlobalAction.IncreaseScrollSpeed);
                    if (increaseSpeedBinding != null && increaseSpeedBinding.KeyCombination.Keys.SequenceEqual(new[] { InputKey.Control, InputKey.Plus }))
                        migration.NewRealm.Remove(increaseSpeedBinding);

                    var decreaseSpeedBinding = keyBindings.FirstOrDefault(k => k.ActionInt == (int)GlobalAction.DecreaseScrollSpeed);
                    if (decreaseSpeedBinding != null && decreaseSpeedBinding.KeyCombination.Keys.SequenceEqual(new[] { InputKey.Control, InputKey.Minus }))
                        migration.NewRealm.Remove(decreaseSpeedBinding);

                    break;
                }

                case 9:
                    // Pretty pointless to do this as beatmaps aren't really loaded via realm yet, but oh well.
                    string metadataClassName = getMappedOrOriginalName(typeof(BeatmapMetadata));

                    // May be coming from a version before `RealmBeatmapMetadata` existed.
                    if (!migration.OldRealm.Schema.TryFindObjectSchema(metadataClassName, out _))
                        return;

                    var oldMetadata = migration.OldRealm.DynamicApi.All(metadataClassName);
                    var newMetadata = migration.NewRealm.All<BeatmapMetadata>();

                    int metadataCount = newMetadata.Count();

                    for (int i = 0; i < metadataCount; i++)
                    {
                        dynamic oldItem = oldMetadata.ElementAt(i);
                        var newItem = newMetadata.ElementAt(i);

                        string username = oldItem.Author;
                        newItem.Author = new RealmUser
                        {
                            Username = username
                        };
                    }

                    break;

                case 10:
                    string rulesetSettingClassName = getMappedOrOriginalName(typeof(RealmRulesetSetting));

                    if (!migration.OldRealm.Schema.TryFindObjectSchema(rulesetSettingClassName, out _))
                        return;

                    var oldSettings = migration.OldRealm.DynamicApi.All(rulesetSettingClassName);
                    var newSettings = migration.NewRealm.All<RealmRulesetSetting>().ToList();

                    for (int i = 0; i < newSettings.Count; i++)
                    {
                        dynamic oldItem = oldSettings.ElementAt(i);
                        var newItem = newSettings.ElementAt(i);

                        long rulesetId = oldItem.RulesetID;
                        string? rulesetName = getRulesetShortNameFromLegacyID(rulesetId);

                        if (string.IsNullOrEmpty(rulesetName))
                            migration.NewRealm.Remove(newItem);
                        else
                            newItem.RulesetName = rulesetName;
                    }

                    break;

                case 11:
                {
                    string keyBindingClassName = getMappedOrOriginalName(typeof(RealmKeyBinding));

                    if (!migration.OldRealm.Schema.TryFindObjectSchema(keyBindingClassName, out _))
                        return;

                    var oldKeyBindings = migration.OldRealm.DynamicApi.All(keyBindingClassName);
                    var newKeyBindings = migration.NewRealm.All<RealmKeyBinding>().ToList();

                    for (int i = 0; i < newKeyBindings.Count; i++)
                    {
                        dynamic oldItem = oldKeyBindings.ElementAt(i);
                        var newItem = newKeyBindings.ElementAt(i);

                        if (oldItem.RulesetID == null)
                            continue;

                        long rulesetId = oldItem.RulesetID;
                        string? rulesetName = getRulesetShortNameFromLegacyID(rulesetId);

                        if (string.IsNullOrEmpty(rulesetName))
                            migration.NewRealm.Remove(newItem);
                        else
                            newItem.RulesetName = rulesetName;
                    }

                    break;
                }

                case 14:
                    foreach (var beatmap in migration.NewRealm.All<BeatmapInfo>())
                        beatmap.UserSettings = new BeatmapUserSettings();

                    break;

                case 20:
                    // As we now have versioned difficulty calculations, let's reset
                    // all star ratings and have `BackgroundBeatmapProcessor` recalculate them.
                    foreach (var beatmap in migration.NewRealm.All<BeatmapInfo>())
                        beatmap.StarRating = -1;

                    break;

                case 21:
                    // Migrate collections from external file to inside realm.
                    // We use the "legacy" importer because that is how things were actually being saved out until now.
                    var legacyCollectionImporter = new LegacyCollectionImporter(this);

                    if (legacyCollectionImporter.GetAvailableCount(storage).GetResultSafely() > 0)
                    {
                        legacyCollectionImporter.ImportFromStorage(storage).ContinueWith(_ => storage.Move("collection.db", "collection.db.migrated"));
                    }

                    break;

                case 25:
                    // Remove the default skins so they can be added back by SkinManager with updated naming.
                    migration.NewRealm.RemoveRange(migration.NewRealm.All<SkinInfo>().Where(s => s.Protected));
                    break;

                case 26:
                {
                    // Add ScoreInfo.BeatmapHash property to ensure scores correspond to the correct version of beatmap.
                    var scores = migration.NewRealm.All<ScoreInfo>();

                    foreach (var score in scores)
                        score.BeatmapHash = score.BeatmapInfo?.Hash ?? string.Empty;

                    break;
                }

                case 28:
                {
                    var scores = migration.NewRealm.All<ScoreInfo>();

                    foreach (var score in scores)
                    {
                        score.PopulateFromReplay(files, sr =>
                        {
                            sr.ReadByte(); // Ruleset.
                            int version = sr.ReadInt32();
                            if (version < LegacyScoreEncoder.FIRST_LAZER_VERSION)
                                score.IsLegacyScore = true;
                        });
                    }

                    break;
                }

                case 29:
                case 30:
                {
                    // purposefully emptied 20260608
                    // this previously contained score recalculation logic that is no longer really relevant at this time,
                    // and thus has been dropped to simplify things
                    break;
                }

                case 31:
                {
                    foreach (var score in migration.NewRealm.All<ScoreInfo>())
                    {
                        if (score.IsLegacyScore && score.Ruleset.IsLegacyRuleset())
                        {
                            // Scores with this version will trigger the score upgrade process in BackgroundBeatmapProcessor.
                            score.TotalScoreVersion = 30000002;

                            // Transfer known legacy scores to a permanent storage field for preservation.
                            score.LegacyTotalScore = score.TotalScore;
                        }
                        else
                            score.TotalScoreVersion = 30000003; // `LATEST_VERSION` at time of migration
                    }

                    break;
                }

                case 32:
                {
                    foreach (var score in migration.NewRealm.All<ScoreInfo>())
                    {
                        if (!score.IsLegacyScore || !score.Ruleset.IsLegacyRuleset())
                            continue;

                        score.PopulateFromReplay(files, sr =>
                        {
                            sr.ReadByte(); // Ruleset.
                            sr.ReadInt32(); // Version.
                            sr.ReadString(); // Beatmap hash.
                            sr.ReadString(); // Username.
                            sr.ReadString(); // MD5Hash.
                            sr.ReadUInt16(); // Count300.
                            sr.ReadUInt16(); // Count100.
                            sr.ReadUInt16(); // Count50.
                            sr.ReadUInt16(); // CountGeki.
                            sr.ReadUInt16(); // CountKatu.
                            sr.ReadUInt16(); // CountMiss.

                            // we should have this in LegacyTotalScore already, but if we're reading through this anyways...
                            int totalScore = sr.ReadInt32();

                            sr.ReadUInt16(); // Max combo.
                            sr.ReadBoolean(); // Perfect.

                            var legacyMods = (LegacyMods)sr.ReadInt32();

                            if (!legacyMods.HasFlag(LegacyMods.ScoreV2) || score.APIMods.Any(mod => mod.Acronym == @"SV2"))
                                return;

                            score.APIMods = score.APIMods.Append(new APIMod(new ModScoreV2())).ToArray();
                            score.LegacyTotalScore = score.TotalScore = totalScore;
                        });
                    }

                    break;
                }

                case 33:
                {
                    // Clear default bindings for the chat focus toggle,
                    // as they would conflict with the newly-added leaderboard toggle.
                    var keyBindings = migration.NewRealm.All<RealmKeyBinding>();

                    var toggleChatBind = keyBindings.FirstOrDefault(bind => bind.ActionInt == (int)GlobalAction.ToggleChatFocus);
                    if (toggleChatBind != null && toggleChatBind.KeyCombination.Keys.SequenceEqual(new[] { InputKey.Tab }))
                        migration.NewRealm.Remove(toggleChatBind);

                    break;
                }

                case 35:
                {
                    // catch used `Shift` twice as a default key combination for dash, which generally was bothersome and causes issues elsewhere.
                    // the duplicate binding logic below had to account for it, it could also break keybinding conflict resolution on revert-to-default.
                    // as such, detect this situation and fix it before proceeding further.
                    var catchDashBindings = migration.NewRealm.All<RealmKeyBinding>()
                                                     .Where(kb => kb.RulesetName == @"fruits" && kb.ActionInt == 2)
                                                     .ToList();

                    if (catchDashBindings.All(kb => kb.KeyCombination.Equals(new KeyCombination(InputKey.Shift))))
                    {
                        Debug.Assert(catchDashBindings.Count == 2);
                        catchDashBindings.Last().KeyCombination = KeyCombination.FromMouseButton(MouseButton.Left);
                    }

                    // with the catch case dealt with, de-duplicate the remaining bindings.
                    int countCleared = 0;

                    var globalBindings = migration.NewRealm.All<RealmKeyBinding>().Where(kb => kb.RulesetName == null).ToList();

                    foreach (var category in Enum.GetValues<GlobalActionCategory>())
                    {
                        var categoryActions = GlobalActionContainer.GetGlobalActionsFor(category).Cast<int>().ToHashSet();
                        var categoryBindings = globalBindings.Where(kb => categoryActions.Contains(kb.ActionInt));
                        countCleared += RealmKeyBindingStore.ClearDuplicateBindings(categoryBindings);
                    }

                    var rulesetBindings = migration.NewRealm.All<RealmKeyBinding>().Where(kb => kb.RulesetName != null).ToList();

                    foreach (var variantGroup in rulesetBindings.GroupBy(kb => (kb.RulesetName, kb.Variant)))
                        countCleared += RealmKeyBindingStore.ClearDuplicateBindings(variantGroup);

                    if (countCleared > 0)
                    {
                        Logger.Log($"{countCleared} of your keybinding(s) have been cleared due to being bound to multiple actions. "
                                   + "Please choose new unique ones in the settings panel.", level: LogLevel.Important);
                    }

                    break;
                }

                case 36:
                {
                    foreach (var score in migration.NewRealm.All<ScoreInfo>())
                    {
                        if (score.OnlineID > 0)
                        {
                            score.LegacyOnlineID = score.OnlineID;
                            score.OnlineID = -1;
                        }
                        else
                        {
                            score.LegacyOnlineID = score.OnlineID = -1;
                        }
                    }

                    break;
                }

                case 39:
                    foreach (var b in migration.NewRealm.All<BeatmapInfo>())
                    {
                        // Either actually no objects, or processing ran and failed.
                        // Reset to -1 so the next time they become zero we know that processing was attempted.
                        if (b.TotalObjectCount == 0 && b.EndTimeObjectCount == 0)
                        {
                            b.TotalObjectCount = -1;
                            b.EndTimeObjectCount = -1;
                        }
                    }

                    break;

                case 41:
                    foreach (var score in migration.NewRealm.All<ScoreInfo>())
                    {
                        try
                        {
                            // this can fail e.g. if a user has a score set on a ruleset that can no longer be loaded.
                            LegacyScoreDecoder.PopulateTotalScoreWithoutMods(score);
                        }
                        catch (Exception ex)
                        {
                            Logger.Log($@"Failed to populate total score without mods for score {score.ID}: {ex}", LoggingTarget.Database);
                        }
                    }

                    break;

                case 42:
                    for (int columns = 1; columns <= 10; columns++)
                    {
                        remapKeyBindingsForVariant(columns, false);
                        remapKeyBindingsForVariant(columns, true);
                    }

                    // Replace existing key bindings with new ones reflecting changes to ManiaAction:
                    // - "Special#" actions are removed and "Key#" actions are inserted in their place.
                    // - All actions are renumbered to remove the old offsets.
                    void remapKeyBindingsForVariant(int columns, bool dual)
                    {
                        // https://github.com/ppy/osu/blob/8773c2f7ebc226942d6124eb95c07a83934272ea/typebeat.Game.Rulesets.Mania/ManiaRuleset.cs#L327-L336
                        int variant = dual ? 1000 + (columns * 2) : columns;

                        var oldKeyBindingsQuery = migration.NewRealm
                                                           .All<RealmKeyBinding>()
                                                           .Where(kb => kb.RulesetName == @"mania" && kb.Variant == variant);
                        var oldKeyBindings = oldKeyBindingsQuery.AsEnumerable().Detach();

                        migration.NewRealm.RemoveRange(oldKeyBindingsQuery);

                        // https://github.com/ppy/osu/blob/8773c2f7ebc226942d6124eb95c07a83934272ea/typebeat.Game.Rulesets.Mania/ManiaInputManager.cs#L22-L31
                        int oldNormalAction = 10; // Old Key1 offset
                        int oldSpecialAction = 1; // Old Special1 offset

                        for (int column = 0; column < columns * (dual ? 2 : 1); column++)
                        {
                            if (columns % 2 == 1 && column % columns == columns / 2)
                                remapKeyBinding(oldSpecialAction++, column);
                            else
                                remapKeyBinding(oldNormalAction++, column);
                        }

                        void remapKeyBinding(int oldAction, int newAction)
                        {
                            var oldKeyBinding = oldKeyBindings.Find(kb => kb.ActionInt == oldAction);

                            if (oldKeyBinding != null)
                                migration.NewRealm.Add(new RealmKeyBinding(newAction, oldKeyBinding.KeyCombination, @"mania", variant));
                        }
                    }

                    break;

                case 43:
                {
                    // Clear default bindings for "Toggle FPS Display",
                    // as it conflicts with "Convert to Stream" in the editor.
                    // Only apply change if set to the conflicting bind
                    // i.e. has been manually rebound by the user.
                    var keyBindings = migration.NewRealm.All<RealmKeyBinding>();

                    var toggleFpsBind = keyBindings.FirstOrDefault(bind => bind.ActionInt == (int)GlobalAction.ToggleFPSDisplay);
                    if (toggleFpsBind != null && toggleFpsBind.KeyCombination.Keys.SequenceEqual(new[] { InputKey.Shift, InputKey.Control, InputKey.F }))
                        migration.NewRealm.Remove(toggleFpsBind);

                    break;
                }

                case 45:
                case 46:
                {
                    // These migrations previously adjusted editor beat snap divisor key bindings, which no longer exist.
                    break;
                }

                case 47:
                {
                    var keyBindings = migration.NewRealm.All<RealmKeyBinding>();

                    var existingBinding = keyBindings.FirstOrDefault(k => k.ActionInt == (int)GlobalAction.AbsoluteScrollSongList);
                    if (existingBinding != null && existingBinding.KeyCombination.Keys.SequenceEqual(new[] { InputKey.MouseRight }))
                        migration.NewRealm.Remove(existingBinding);

                    break;
                }

                case 48:
                    const int qualified = (int)BeatmapOnlineStatus.Qualified;

                    var beatmaps = migration.NewRealm.All<BeatmapInfo>().Where(b => b.StatusInt == qualified);

                    foreach (var beatmap in beatmaps)
                        beatmap.ResetOnlineInfo(resetOnlineId: false);
                    break;

                case 49:
                    foreach (var score in migration.NewRealm.All<ScoreInfo>().Where(s => s.LegacyOnlineID == 0))
                        score.LegacyOnlineID = -1;

                    break;

                case 52:
                    // TypeBeatRuleset now implements ILegacyRuleset to claim online ruleset ID 0
                    // (required for score submission and leaderboards). Installs from before the
                    // change cached OnlineID -1; without this fix-up, RealmRulesetStore's
                    // consistency check would fail on the ID mismatch and the legacy-add path
                    // would attempt a duplicate-primary-key insert.
                    foreach (var ruleset in migration.NewRealm.All<RulesetInfo>().Where(r => r.ShortName == "typebeat" && r.OnlineID == -1))
                        ruleset.OnlineID = 0;

                    break;

                case 54:
                    // Purely additive: BeatmapMetadata.Language is backed by an int that realm
                    // fills with 0 on existing rows, and BeatmapLanguage.Unspecified is 0 by
                    // construction (see BeatmapLanguage.cs), so every pre-existing beatmap already
                    // reads as "language not chosen", which is exactly right. No fix-up needed.
                    break;

                case 55:
                    // BeatmapMetadata gained a stored TRACK GAIN (the editor's audio gain bar). Also
                    // purely additive, and this is the case the language column above does NOT cover:
                    // a new double column fills with 0, and 0 in this field means SILENCE, so without
                    // this fix-up every map in the install would come back muted the first time the
                    // player opened it. The field's own default - no gain change - is what a row that
                    // predates the column has to read as.
                    foreach (var metadata in migration.NewRealm.All<BeatmapMetadata>())
                        metadata.AudioGain = BeatmapMetadata.DEFAULT_AUDIO_GAIN;

                    break;

                case 56:
                {
                    // type!beat's two word-level recovery gestures are chorded with the PLATFORM's
                    // editing modifier by default now: Ctrl everywhere, Command (InputKey.Super)
                    // on macOS, where Ctrl+A and Ctrl+Backspace are not the chords the rest of the
                    // OS uses. RealmKeyBindingStore only ever INSERTS a default for a row that is
                    // missing (a rebind replaces the existing row instead), so an install that
                    // predates the change would keep the old Ctrl chords forever. Dropping a row
                    // that still holds the OLD default hands it back to the store, which re-inserts
                    // the platform's own default on the next startup; a row the player had already
                    // moved somewhere else fails the comparison below and is left alone.
                    //
                    // Guarded on macOS because that is the only platform whose default MOVED: the
                    // rows on Windows and Linux already say Ctrl, which is still what they say.
                    if (RuntimeInfo.OS == RuntimeInfo.Platform.macOS)
                    {
                        // EraseWord and SelectBackToTypo by their STORED integer values. typebeat.Game
                        // cannot name the enum itself (the ruleset project references this one, not
                        // the other way around), and the values are append-only for exactly this
                        // reason - see TypeBeatRuleset.GetDefaultKeyBindings.
                        const int erase_word = 2;
                        const int select_back_to_typo = 3;

                        // Held for the whole block rather than reached through migration.NewRealm
                        // each time: a row handed out by a migration realm is only readable while
                        // SOMETHING still holds that realm, and `migration.NewRealm` is a property.
                        // Materialising `All<RealmKeyBinding>()` into a list and filtering it in .NET
                        // is the way to hit that: the list holds the rows, nothing holds the realm,
                        // and the first property read throws RealmInvalidObjectException ("attempted
                        // to access detached row"). Every read below is a property read.
                        Realm realm = migration.NewRealm;

                        var eraseWordBinding = realm.All<RealmKeyBinding>()
                                                    .FirstOrDefault(k => k.RulesetName == "typebeat" && k.ActionInt == erase_word);
                        if (eraseWordBinding?.KeyCombination.Keys.SequenceEqual(new[] { InputKey.Control, InputKey.BackSpace }) == true)
                            realm.Remove(eraseWordBinding);

                        var selectBackToTypoBinding = realm.All<RealmKeyBinding>()
                                                           .FirstOrDefault(k => k.RulesetName == "typebeat" && k.ActionInt == select_back_to_typo);
                        if (selectBackToTypoBinding?.KeyCombination.Keys.SequenceEqual(new[] { InputKey.Control, InputKey.A }) == true)
                            realm.Remove(selectBackToTypoBinding);
                    }

                    break;
                }

                case 58:
                {
                    // "Use on game intro" moved from each difficulty to the set. Carry every stored
                    // per-difficulty override over to its set (see IntroBeatdropPool.DeriveSetInclusion
                    // for the rule). The old BeatmapUserSettings field is gone from the model since
                    // schema 65, so its values are read off the old realm through the dynamic API; a
                    // realm older than schema 53 never had the field, and every set follows the beatdrops.
                    // The realm is held in a local for the reason given in case 56 above.
                    Realm realm = migration.NewRealm;

                    var difficultyInclusions = readOldDifficultyIntroPoolInclusions(migration.OldRealm);

                    foreach (var set in realm.All<BeatmapSetInfo>())
                        set.IntroPoolInclusion = Screens.Menu.IntroBeatdropPool.DeriveSetInclusion(set.Beatmaps.Select(b => difficultyInclusions.GetValueOrDefault(b.ID)));

                    break;
                }

                case 59:
                {
                    // A new double column reads realm's default (0) on every existing row, which StoredBeatmapFacts
                    // would take for "processed, nothing typeable". Mark every row unprocessed instead, so the
                    // background pass computes both facts and the menu and intro decode in the meantime.
                    // HasIntroBeatdrop's default (false) is already the right unprocessed value.
                    // The realm is held in a local for the reason given in case 56 above.
                    Realm realm = migration.NewRealm;

                    foreach (var beatmap in realm.All<BeatmapInfo>())
                        beatmap.TargetWpm = StoredBeatmapFacts.UNPROCESSED;

                    break;
                }

                case 60:
                {
                    // Until now the importer copied the decoded metadata field by field and skipped type!beat's
                    // own additions, so every installed row reads Language unspecified, AudioGain 1 and no lyric
                    // font, whatever its file says. The values are in the files, not recoverable from realm, and
                    // a migration cannot decode maps. Mark every row unprocessed instead, as case 59 does: the
                    // background pass that recomputes the stored facts decodes each map anyway, and now also
                    // stamps the file's metadata onto the row (StoredBeatmapFacts.StampFileMetadata). The two
                    // facts themselves come back unchanged; re-deriving them is the price of the one decode.
                    // The realm is held in a local for the reason given in case 56 above.
                    Realm realm = migration.NewRealm;

                    foreach (var beatmap in realm.All<BeatmapInfo>())
                        beatmap.TargetWpm = StoredBeatmapFacts.UNPROCESSED;

                    break;
                }

                // Case 64 backfilled HasLocalVocalsStem from each set's file list. Schema 65 replaced that
                // column, and its backfill below covers every realm older than 65, so 64 has no body now.

                case 65:
                {
                    // LocalFileManifest is a scalar recorded at import/update from now on. Like 64's stem flag
                    // it IS recoverable from realm here (a set's own Files lists its files), so backfill it
                    // from the file list, or every pre-existing set that carries a stem would read as missing
                    // it. The online manifest is carried over from the old online stem flag where that was
                    // set, so an offer standing at the upgrade stays standing; everywhere else it stays null
                    // ("not reported yet", which offers nothing, exactly as the old false did) until the next
                    // lookup records the real value. No installed set gains an offer from the upgrade.
                    // The realm is held in a local for the reason given in case 56 above.
                    Realm realm = migration.NewRealm;

                    var onlineStems = readOldOnlineVocalsStemSets(migration.OldRealm);

                    foreach (var set in realm.All<BeatmapSetInfo>())
                    {
                        set.LocalFileManifest = SetFileManifest.Of(set);
                        set.OnlineFileManifest = onlineStems.Contains(set.ID) ? SetFileManifest.VOCALS_STEM : null;
                    }

                    break;
                }

                case 68:
                {
                    // The single song language became a list (backlog 472). Realm drops the old int column and adds
                    // the new text one empty, so without this body every map in the install would come back
                    // "language not chosen", blocking its resubmission and emptying song select's language groups.
                    // BeatmapMetadata has no primary key, so the old and new rows are paired by index, as case 9
                    // above pairs them; the migration API guarantees the two collections line up.
                    // The realm is held in a local for the reason given in case 56 above.
                    Realm realm = migration.NewRealm;

                    var oldLanguages = readOldMetadataLanguages(migration.OldRealm);

                    if (oldLanguages == null)
                        break;

                    var metadataRows = realm.All<BeatmapMetadata>();
                    int rowCount = metadataRows.Count();

                    for (int i = 0; i < rowCount && i < oldLanguages.Count; i++)
                    {
                        var language = (BeatmapLanguage)oldLanguages[i];

                        // Unspecified (0) is the empty list now; an id this build does not define cannot have been
                        // written by a build that predates it, but is dropped rather than kept as an unknown value.
                        metadataRows.ElementAt(i).Language = Enum.IsDefined(language) ? language : BeatmapLanguage.Unspecified;
                    }

                    break;
                }

                case 69:
                {
                    // As case 59: the new column's realm default (0) would read as "processed, nothing typeable".
                    // The realm is held in a local for the reason given in case 56 above.
                    Realm realm = migration.NewRealm;

                    foreach (var beatmap in realm.All<BeatmapInfo>())
                        beatmap.AverageWpm = StoredBeatmapFacts.UNPROCESSED;

                    break;
                }

                case 70:
                {
                    // As case 69: 0 would read as "processed, no freestyle".
                    Realm realm = migration.NewRealm;

                    foreach (var beatmap in realm.All<BeatmapInfo>())
                        beatmap.FreestylePercentage = StoredBeatmapFacts.UNPROCESSED;

                    break;
                }

                case 72:
                {
                    // Only the macOS defaults moved.
                    if (RuntimeInfo.OS == RuntimeInfo.Platform.macOS)
                    {
                        Realm realm = migration.NewRealm;
                        DropOldEditorClipboardBindings(realm);
                    }

                    break;
                }

                case 73:
                {
                    Realm realm = migration.NewRealm;

                    foreach (var score in realm.All<ScoreInfo>())
                    {
                        if (!score.IsLegacyScore && StandardisedScoreMigrationTools.PredatesAccuracyWeighting(score))
                            score.TotalScoreVersion = Math.Min(score.TotalScoreVersion, StandardisedScoreMigrationTools.ACCURACY_WEIGHTING_VERSION - 1);
                    }

                    break;
                }
            }

            Logger.Log($"Migration completed in {stopwatch.ElapsedMilliseconds}ms");
        }

        /// <summary>
        /// Removes the editor's paste, paste timings, clone and find bindings that still hold the Ctrl chord they had by
        /// default on every platform, so that <see cref="RealmKeyBindingStore"/> puts the platform's own default there on
        /// the next startup (see case 56). A binding moved somewhere else stays.
        /// </summary>
        internal static void DropOldEditorClipboardBindings(Realm realm)
        {
            foreach (var (action, combination) in new[]
                     {
                         (GlobalAction.EditorCloneSelection, new KeyCombination(InputKey.Control, InputKey.D)),
                         (GlobalAction.EditorPaste, new KeyCombination(InputKey.Control, InputKey.V)),
                         (GlobalAction.EditorPasteTimings, new KeyCombination(InputKey.Control, InputKey.Shift, InputKey.V)),
                         (GlobalAction.EditorFind, new KeyCombination(InputKey.Control, InputKey.F)),
                     })
            {
                int actionInt = (int)action;

                var binding = realm.All<RealmKeyBinding>().FirstOrDefault(k => k.RulesetName == null && k.ActionInt == actionInt);

                if (binding?.KeyCombination.Equals(combination) == true)
                    realm.Remove(binding);
            }
        }

        /// <summary>
        /// The per-difficulty intro pool overrides (<c>BeatmapUserSettings.IntroPoolInclusion</c>, realm schema 53
        /// to 64) stored in <paramref name="oldRealm"/>, by beatmap ID. Empty for a realm that predates the field.
        /// </summary>
        private static Dictionary<Guid, bool?> readOldDifficultyIntroPoolInclusions(Realm oldRealm)
        {
            const string property = "IntroPoolInclusion";

            var inclusions = new Dictionary<Guid, bool?>();

            if (!oldRealm.Schema.TryFindObjectSchema(nameof(BeatmapUserSettings), out var settingsSchema) || !settingsSchema.TryFindProperty(property, out _))
                return inclusions;

            foreach (var beatmap in oldRealm.DynamicApi.All("Beatmap"))
            {
                var settings = beatmap.DynamicApi.Get<IEmbeddedObject?>(nameof(BeatmapInfo.UserSettings));

                if (settings != null)
                    inclusions[beatmap.DynamicApi.Get<Guid>(nameof(BeatmapInfo.ID))] = settings.DynamicApi.Get<bool?>(property);
            }

            return inclusions;
        }

        /// <summary>
        /// The old single song language of every <see cref="BeatmapMetadata"/> row in <paramref name="oldRealm"/>
        /// (the int <c>Language</c> column, realm schema 54 to 67), in the realm's own row order so a caller can
        /// pair it with the new rows by index. Null for a realm that predates the column, whose rows all read as
        /// "not chosen" anyway.
        /// </summary>
        private static List<int>? readOldMetadataLanguages(Realm oldRealm)
        {
            const string property = "Language";

            string className = getMappedOrOriginalName(typeof(BeatmapMetadata));

            if (!oldRealm.Schema.TryFindObjectSchema(className, out var metadataSchema)
                || !metadataSchema.TryFindProperty(property, out var languageProperty)
                || languageProperty.Type != Realms.Schema.PropertyType.Int)
                return null;

            var languages = new List<int>();

            foreach (var metadata in oldRealm.DynamicApi.All(className))
                languages.Add((int)metadata.DynamicApi.Get<long>(property));

            return languages;
        }

        /// <summary>
        /// The IDs of the sets whose old online stem flag (<c>BeatmapSetInfo.OnlineVersionHasVocalsStem</c>, realm
        /// schema 63 to 64) is set in <paramref name="oldRealm"/>. Empty for a realm that predates the flag.
        /// </summary>
        private static HashSet<Guid> readOldOnlineVocalsStemSets(Realm oldRealm)
        {
            const string property = "OnlineVersionHasVocalsStem";

            var sets = new HashSet<Guid>();

            if (!oldRealm.Schema.TryFindObjectSchema("BeatmapSet", out var setSchema) || !setSchema.TryFindProperty(property, out _))
                return sets;

            foreach (var set in oldRealm.DynamicApi.All("BeatmapSet"))
            {
                if (set.DynamicApi.Get<bool>(property))
                    sets.Add(set.DynamicApi.Get<Guid>(nameof(BeatmapSetInfo.ID)));
            }

            return sets;
        }

        private string? getRulesetShortNameFromLegacyID(long rulesetId)
        {
            try
            {
                return new APIBeatmap.APIRuleset { OnlineID = (int)rulesetId }.ShortName;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Create a full realm backup.
        /// </summary>
        /// <param name="backupFilename">The filename for the backup.</param>
        public void CreateBackup(string backupFilename)
        {
            if (realmRetrievalLock.CurrentCount != 0)
                throw new InvalidOperationException($"Call {nameof(BlockAllOperations)} before creating a backup.");

            createBackup(backupFilename);
        }

        private void createBackup(string backupFilename)
        {
            Logger.Log($"Creating full realm database backup at {backupFilename}", LoggingTarget.Database);

            FileUtils.AttemptOperation(() =>
            {
                using (var source = storage.GetStream(Filename, mode: FileMode.Open))
                {
                    // source may not exist.
                    if (source == null)
                        return;

                    using (var destination = storage.GetStream(backupFilename, FileAccess.Write, FileMode.CreateNew))
                        source.CopyTo(destination);
                }
            }, 20);
        }

        /// <summary>
        /// Flush any active realm instances and block any further writes.
        /// </summary>
        /// <remarks>
        /// This should be used in places we need to ensure no ongoing reads/writes are occurring with realm.
        /// ie. to move the realm backing file to a new location.
        /// </remarks>
        /// <param name="reason">The reason for blocking. Used for logging purposes.</param>
        /// <returns>An <see cref="IDisposable"/> which should be disposed to end the blocking section.</returns>
        public IDisposable BlockAllOperations(string reason)
        {
            Logger.Log($@"Attempting to block all realm operations for {reason}.", LoggingTarget.Database);

            if (!ThreadSafety.IsUpdateThread)
                throw new InvalidOperationException(@$"{nameof(BlockAllOperations)} must be called from the update thread.");

            ObjectDisposedException.ThrowIf(isDisposed, this);

            SynchronizationContext? syncContext = null;

            try
            {
                realmRetrievalLock.Wait();

                if (hasInitialisedOnce)
                {
                    syncContext = SynchronizationContext.Current;

                    // Before disposing the update context, clean up all subscriptions.
                    // Note that in the case of realm notification subscriptions, this is not really required (they will be cleaned up by disposal).
                    // In the case of custom subscriptions, we want them to fire before the update realm is disposed in case they do any follow-up work.
                    foreach (var action in customSubscriptionsResetMap.ToArray())
                    {
                        action.Value?.Dispose();
                        customSubscriptionsResetMap[action.Key] = null;
                    }

                    updateRealm?.Dispose();
                    updateRealm = null;
                }

                Logger.Log(@"Lock acquired for blocking operations", LoggingTarget.Database);

                const int sleep_length = 200;
                int timeSpent = 0;

                try
                {
                    // see https://github.com/realm/realm-dotnet/discussions/2657
                    while (!Compact())
                    {
                        Thread.Sleep(sleep_length);
                        timeSpent += sleep_length;

                        if (timeSpent > 5000)
                            throw new TimeoutException($@"Realm compact failed after {timeSpent / sleep_length} attempts over {timeSpent / 1000} seconds");
                    }
                }
                catch (RealmException e)
                {
                    // Compact may fail if the realm is in a bad state.
                    // We still want to continue with the blocking operation, though.
                    Logger.Log($"Realm compact failed with error {e}", LoggingTarget.Database);
                }

                Logger.Log(@"Realm usage isolated via compact", LoggingTarget.Database);

                // In order to ensure events arrive in the correct order, these *must* be fired post disposal of the update realm,
                // and must be posted to the synchronization context.
                // This is because realm may fire event callbacks between the `unregisterAllSubscriptions` and `updateRealm.Dispose`
                // calls above.
                syncContext?.Send(_ =>
                {
                    // Flag ensures that we don't get in a deadlocked scenario due to a callback attempting to access `RealmAccess.Realm` or `RealmAccess.Run`
                    // and hitting `realmRetrievalLock` a second time. Generally such usages should not exist, and as such we throw when an attempt is made
                    // to use in this fashion.
                    isSendingNotificationResetEvents = true;

                    try
                    {
                        lock (notificationsResetMap)
                        {
                            foreach (var action in notificationsResetMap.Values)
                                action();
                        }
                    }
                    finally
                    {
                        isSendingNotificationResetEvents = false;
                    }
                }, null);
            }
            catch
            {
                restoreOperation();
                throw;
            }

            return new InvokeOnDisposal(restoreOperation);

            void restoreOperation()
            {
                // Release of lock needs to happen here rather than on the update thread, as there may be another
                // operation already blocking the update thread waiting for the blocking operation to complete.
                Logger.Log(@"Restoring realm operations.", LoggingTarget.Database);
                realmRetrievalLock.Release();

                if (syncContext == null) return;

                ManualResetEventSlim updateRealmReestablished = new ManualResetEventSlim();

                // Post back to the update thread to revive any subscriptions.
                // In the case we are on the update thread, let's also require this to run synchronously.
                // This requirement is mostly due to test coverage, but shouldn't cause any harm.
                if (ThreadSafety.IsUpdateThread)
                {
                    syncContext.Send(_ =>
                    {
                        ensureUpdateRealm();
                        updateRealmReestablished.Set();
                    }, null);
                }
                else
                {
                    syncContext.Post(_ =>
                    {
                        ensureUpdateRealm();
                        updateRealmReestablished.Set();
                    }, null);
                }

                // Wait for the post to complete to ensure a second `Migrate` operation doesn't start in the mean time.
                // This is important to ensure `ensureUpdateRealm` is run before another blocking migration operation starts.
                if (!updateRealmReestablished.Wait(10000))
                    throw new TimeoutException(@"Reestablishing update realm after block took too long");
            }
        }

        // https://github.com/realm/realm-dotnet/blob/32f4ebcc88b3e80a3b254412665340cd9f3bd6b5/Realm/Realm/Extensions/ReflectionExtensions.cs#L46
        private static string getMappedOrOriginalName(MemberInfo member) => member.GetCustomAttribute<MapToAttribute>()?.Mapping ?? member.Name;

        private bool isDisposed;

        public void Dispose()
        {
            if (!pendingAsyncOperations.Wait(10000))
                Logger.Log("Realm took too long waiting on pending async writes", level: LogLevel.Error);

            updateRealm?.Dispose();

            if (!isDisposed)
            {
                // intentionally block realm retrieval indefinitely. this ensures that nothing can start consuming a new instance after disposal.
                realmRetrievalLock.Wait();
                realmRetrievalLock.Dispose();
                // also unblock all readers who may be spinning on realm retrieval.
                realmRetrievalCancellation.Cancel();

                isDisposed = true;
            }
        }
    }
}
