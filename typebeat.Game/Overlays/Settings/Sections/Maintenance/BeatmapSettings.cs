// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays.Notifications;
using Realms;

namespace typebeat.Game.Overlays.Settings.Sections.Maintenance
{
    public partial class BeatmapSettings : SettingsSubsection
    {
        protected override LocalisableString Header => CommonStrings.Beatmaps;

        /// <summary>How many update downloads run at once, so a long list neither floods the server nor the notifications.</summary>
        public const int CONCURRENT_UPDATES = 3;

        /// <summary>How often in a row the check waits for a server that refuses its lookups. After that it goes on without the answers.</summary>
        private const int max_lookup_waits = 8;

        private SettingsButtonV2 updateAllButton = null!;
        private SettingsButtonV2 deleteBeatmapsButton = null!;
        private SettingsButtonV2 deleteBeatmapVideosButton = null!;
        private SettingsButtonV2 resetOffsetsButton = null!;
        private SettingsButtonV2 restoreButton = null!;
        private SettingsButtonV2 undeleteButton = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapModelDownloader beatmapDownloader { get; set; } = null!;

        [Resolved]
        private INotificationOverlay? notifications { get; set; }

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        [BackgroundDependencyLoader]
        private void load(BeatmapManager beatmaps, IDialogOverlay? dialogOverlay)
        {
            Add(updateAllButton = new SettingsButtonV2
            {
                Text = MaintenanceSettingsStrings.UpdateAllBeatmaps,
                Action = updateAll,
            });

            Add(deleteBeatmapsButton = new DangerousSettingsButtonV2
            {
                Text = MaintenanceSettingsStrings.DeleteAllBeatmaps,
                Action = () =>
                {
                    dialogOverlay?.Push(new MassDeleteConfirmationDialog(() =>
                    {
                        deleteBeatmapsButton.Enabled.Value = false;
                        Task.Run(() => beatmaps.Delete()).ContinueWith(_ => Schedule(() => deleteBeatmapsButton.Enabled.Value = true));
                    }, DeleteConfirmationContentStrings.Beatmaps));
                }
            });

            Add(deleteBeatmapVideosButton = new DangerousSettingsButtonV2
            {
                Text = MaintenanceSettingsStrings.DeleteAllBeatmapVideos,
                Action = () =>
                {
                    dialogOverlay?.Push(new MassDeleteConfirmationDialog(() =>
                    {
                        deleteBeatmapVideosButton.Enabled.Value = false;
                        Task.Run(beatmaps.DeleteAllVideos).ContinueWith(_ => Schedule(() => deleteBeatmapVideosButton.Enabled.Value = true));
                    }, DeleteConfirmationContentStrings.BeatmapVideos));
                }
            });

            Add(resetOffsetsButton = new DangerousSettingsButtonV2
            {
                Text = MaintenanceSettingsStrings.ResetAllOffsets,
                Action = () =>
                {
                    dialogOverlay?.Push(new MassDeleteConfirmationDialog(() =>
                    {
                        resetOffsetsButton.Enabled.Value = false;
                        Task.Run(beatmaps.ResetAllOffsets).ContinueWith(_ => Schedule(() => resetOffsetsButton.Enabled.Value = true));
                    }, DeleteConfirmationContentStrings.Offsets));
                }
            });

            AddRange(new Drawable[]
            {
                restoreButton = new SettingsButtonV2
                {
                    Text = MaintenanceSettingsStrings.RestoreAllHiddenDifficulties,
                    Action = () =>
                    {
                        restoreButton.Enabled.Value = false;
                        Task.Run(beatmaps.RestoreAll).ContinueWith(_ => Schedule(() => restoreButton.Enabled.Value = true));
                    }
                },
                undeleteButton = new SettingsButtonV2
                {
                    Text = MaintenanceSettingsStrings.RestoreAllRecentlyDeletedBeatmaps,
                    Action = () =>
                    {
                        undeleteButton.Enabled.Value = false;
                        Task.Run(beatmaps.UndeleteAll).ContinueWith(_ => Schedule(() => undeleteButton.Enabled.Value = true));
                    }
                }
            });
        }

        /// <summary>
        /// The sets the "update all" button updates: every local set the song select would show an update button
        /// for (<see cref="BeatmapSetInfo.AllBeatmapsUpToDate"/> false), except deleted, protected and never-online
        /// sets. Sets the player edited locally (<see cref="BeatmapSetInfo.HasLocalEdits"/>) are counted apart and left alone: updating overwrites the edits, which
        /// is why the single-set button asks first (<see cref="Screens.Select.UpdateLocalConfirmationDialog"/>), and one bulk click
        /// should not stand in for that question.
        /// </summary>
        public static (List<BeatmapSetInfo> ToUpdate, int LocallyModified) FindUpdatable(IEnumerable<BeatmapSetInfo> sets)
        {
            var toUpdate = new List<BeatmapSetInfo>();
            int locallyModified = 0;

            foreach (var set in sets)
            {
                if (set.DeletePending || set.Protected || set.OnlineID <= 0 || set.AllBeatmapsUpToDate)
                    continue;

                if (set.HasLocalEdits)
                    locallyModified++;
                else
                    toUpdate.Add(set);
            }

            return (toUpdate, locallyModified);
        }

        /// <summary>
        /// First asks the server about every local set (<see cref="checkAll"/>), so the sweep does not depend on what
        /// earlier lookups happened to record, then updates every set <see cref="FindUpdatable"/> picks,
        /// <see cref="CONCURRENT_UPDATES"/> at a time, each the same way the song select's update button does
        /// (<see cref="BeatmapModelDownloader.DownloadAsUpdate"/>), and posts one summary when they are all done.
        /// Runs on the update thread: the awaits resume there.
        /// </summary>
        private async void updateAll()
        {
            updateAllButton.Enabled.Value = false;

            if (!APIBeatmapMetadataSource.IsAvailableIn(api.State.Value))
            {
                updateAllButton.Enabled.Value = true;
                notifications?.Post(new SimpleNotification
                {
                    Text = MaintenanceSettingsStrings.BeatmapUpdateCheckUnavailable,
                    Icon = FontAwesome.Solid.ExclamationTriangle,
                });
                return;
            }

            try
            {
                await checkAll().ConfigureAwait(true);
            }
            catch (Exception e)
            {
                // Whatever was checked is recorded; the sweep goes on with that, as it would with stale data.
                Logger.Error(e, "Checking all beatmaps for updates stopped early");
            }

            if (IsDisposed)
                return;

            var (toUpdate, locallyModified) = realm.Run(r =>
            {
                var found = FindUpdatable(r.All<BeatmapSetInfo>());
                return (found.ToUpdate.Select(s => s.Detach()).ToList(), found.LocallyModified);
            });

            var failedIds = new HashSet<int>();
            var updatingIds = toUpdate.Select(s => s.OnlineID).ToHashSet();

            void onFailed(ArchiveDownloadRequest<IBeatmapSetInfo> request)
            {
                if (updatingIds.Contains(request.Model.OnlineID))
                    failedIds.Add(request.Model.OnlineID);
            }

            beatmapDownloader.DownloadFailed += onFailed;

            try
            {
                var active = new List<BeatmapSetInfo>();
                int started = 0;

                foreach (var set in toUpdate)
                {
                    while (active.Count >= CONCURRENT_UPDATES)
                        await waitForProgress(active).ConfigureAwait(true);

                    if (IsDisposed)
                        return;

                    beatmapDownloader.DownloadAsUpdate(set);

                    // A download cannot finish synchronously, so one that is not running now never started.
                    if (beatmapDownloader.GetExistingDownload(set) != null)
                        active.Add(set);
                    else
                        failedIds.Add(set.OnlineID);

                    updateAllButton.Text = MaintenanceSettingsStrings.UpdatingBeatmaps(++started, toUpdate.Count);
                }

                while (active.Count > 0)
                    await waitForProgress(active).ConfigureAwait(true);
            }
            catch (Exception e)
            {
                // async void: an exception escaping here would take the game down.
                Logger.Error(e, "Updating all beatmaps stopped early");
                failedIds.UnionWith(updatingIds);
            }
            finally
            {
                beatmapDownloader.DownloadFailed -= onFailed;
            }

            if (IsDisposed)
                return;

            updateAllButton.Text = MaintenanceSettingsStrings.UpdateAllBeatmaps;
            updateAllButton.Enabled.Value = true;

            LocalisableString summary = toUpdate.Count == 0
                ? MaintenanceSettingsStrings.AllBeatmapsUpToDate
                : MaintenanceSettingsStrings.BeatmapsUpdated(toUpdate.Count - failedIds.Count, toUpdate.Count);

            notifications?.Post(new SimpleNotification
            {
                Text = locallyModified == 0
                    ? summary
                    : LocalisableString.Interpolate($"{summary} {MaintenanceSettingsStrings.LocallyModifiedBeatmapsSkipped(locallyModified)}"),
                Icon = failedIds.Count == 0 ? FontAwesome.Solid.Check : FontAwesome.Solid.ExclamationTriangle,
            });
        }

        /// <summary>
        /// Looks every local set up on the server again, online first, through the same lookup an import runs
        /// (<see cref="BeatmapUpdaterMetadataLookup"/>): it records each difficulty's current online version and the
        /// files the online version offers, which is what <see cref="BeatmapSetInfo.AllBeatmapsUpToDate"/> reads.
        /// Locally edited sets are not looked up; they are never updated in bulk. One set at a time, off the update
        /// thread (each lookup is a blocking request), with the count on the button. A large library asks more than the
        /// server answers at once; a set it refused is asked about again after a moment.
        /// </summary>
        private async Task checkAll()
        {
            var ids = realm.Run(r => r.All<BeatmapSetInfo>()
                                      .Where(s => !s.DeletePending && !s.Protected)
                                      .AsEnumerable()
                                      .Where(s => s.Status != BeatmapOnlineStatus.LocallyModified)
                                      .Select(s => s.ID)
                                      .ToList());

            var source = new APIBeatmapMetadataSource(api);
            using var lookup = new BeatmapUpdaterMetadataLookup(source, new LocalCachedBeatmapMetadataSource(storage));

            // How often in a row the server has refused.
            int refusals = 0;

            for (int i = 0; i < ids.Count; i++)
            {
                if (IsDisposed)
                    return;

                updateAllButton.Text = MaintenanceSettingsStrings.CheckingBeatmapsForUpdates(i + 1, ids.Count);
                Guid id = ids[i];
                int refusedBefore = source.RefusedLookups;

                await Task.Run(() =>
                {
                    // Asked before the write starts: every other write, the update thread's too, waits for that one.
                    var results = realm.Run(r => find(r) is BeatmapSetInfo set ? lookup.LookUp(set, preferOnlineFetch: true) : null);

                    if (results == null)
                        return;

                    realm.Write(r =>
                    {
                        if (find(r) is BeatmapSetInfo set)
                            lookup.Apply(set, results);
                    });
                }).ConfigureAwait(true);

                if (source.RefusedLookups == refusedBefore)
                {
                    refusals = 0;
                }
                else if (refusals < max_lookup_waits)
                {
                    // Longer each time: a set with many difficulties needs that many answers.
                    await Task.Delay(++refusals * 1000).ConfigureAwait(true);
                    i--;
                }

                BeatmapSetInfo? find(Realm r) => r.Find<BeatmapSetInfo>(id) is BeatmapSetInfo set && !set.DeletePending ? set : null;
            }
        }

        /// <summary>Waits a moment, then drops the sets whose download and import have finished (or failed).</summary>
        private async Task waitForProgress(List<BeatmapSetInfo> active)
        {
            await Task.Delay(250).ConfigureAwait(true);
            active.RemoveAll(s => beatmapDownloader.GetExistingDownload(s) == null);
        }
    }
}
