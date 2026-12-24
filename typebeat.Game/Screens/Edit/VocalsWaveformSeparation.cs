// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Screens.ImportLyrics;

namespace typebeat.Game.Screens.Edit
{
    /// <summary>
    /// What the View menu's Vocals Waveform toggle does (aligner version 12, where Demucs became an
    /// install of its own). A map that carries a vocals stem toggles between it and the full mix, as
    /// before (backlog 392). A map without one has its vocals SEPARATED by local Demucs the first
    /// time the toggle is turned on: the song is handed to Demucs, the stem it writes is added to the
    /// map set (as an import would have packaged it), and the waveform switches to it. Without
    /// Demucs installed the toggle is greyed out, its tooltip saying where to install it.
    ///
    /// <para>Availability is re-read every few seconds, so installing Demucs from Settings while the
    /// editor is open makes the toggle available without reopening the map.</para>
    /// </summary>
    public partial class VocalsWaveformSeparation : Component
    {
        /// <summary>The toggle's tooltip when Demucs is not installed.</summary>
        public static readonly string INSTALL_DEMUCS_TOOLTIP =
            $"This map has no vocals track. Install Demucs in {LocalAlignerVersion.SETTINGS_PATH} to separate the song's vocals and show them here";

        /// <summary>The toggle's tooltip when Demucs's install never finished.</summary>
        public static readonly string REPAIR_DEMUCS_TOOLTIP =
            "Demucs install didn't finish";

        /// <summary>The toggle's tooltip when turning it on will run Demucs.</summary>
        public const string WILL_SEPARATE_TOOLTIP = "takes a few minutes the first time";

        /// <summary>The toggle's tooltip while Demucs is running.</summary>
        public const string SEPARATING_TOOLTIP = "Separating the song's vocals with Demucs...";

        private readonly TimingMenuItems items;
        private readonly EditorTimingSettings settings;
        private readonly IBindable<WorkingBeatmap> beatmap = new Bindable<WorkingBeatmap>();
        private readonly IBindable<bool> reviewLocked = new Bindable<bool>();

        [Resolved(CanBeNull = true)]
        private ILocalAlignerManager? manager { get; set; }

        [Resolved(CanBeNull = true)]
        private INotificationOverlay? notifications { get; set; }

        [Resolved]
        private BeatmapManager beatmapManager { get; set; } = null!;

        [Resolved]
        private GameHost host { get; set; } = null!;

        private bool separating;

        /// <param name="items">The menu items holding the toggle.</param>
        /// <param name="settings">The editor's timing view settings, which hold the toggle's state.</param>
        /// <param name="beatmap">The map open in the editor.</param>
        /// <param name="reviewLocked">True while review flags are being placed: a map with no stem cannot be given
        /// one then (an existing stem can still be shown).</param>
        public VocalsWaveformSeparation(TimingMenuItems items, EditorTimingSettings settings, IBindable<WorkingBeatmap> beatmap, IBindable<bool> reviewLocked)
        {
            this.items = items;
            this.settings = settings;
            this.beatmap.BindTo(beatmap);
            this.reviewLocked.BindTo(reviewLocked);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            beatmap.BindValueChanged(_ => Refresh(), true);
            reviewLocked.BindValueChanged(_ => Refresh());
            settings.VocalsWaveform.BindValueChanged(onToggled);
            Scheduler.AddDelayed(Refresh, 3000, true);
        }

        /// <summary>Whether the map carries a stem the waveform can show (one that decodes).</summary>
        private bool hasStem => beatmap.Value?.VocalsStemWaveform != null;

        /// <summary>Re-reads what the toggle can do and says so on it.</summary>
        public void Refresh()
        {
            if (separating)
                items.SetVocalsWaveformAvailability(false, SEPARATING_TOOLTIP);
            else if (hasStem)
                items.SetVocalsWaveformAvailability(true, default(LocalisableString));
            else if (reviewLocked.Value)
                items.SetVocalsWaveformAvailability(false, default(LocalisableString));
            else if (manager?.DemucsInstalled == true)
                items.SetVocalsWaveformAvailability(true, WILL_SEPARATE_TOOLTIP);
            else
                items.SetVocalsWaveformAvailability(false, manager?.DemucsNeedsRepair == true ? REPAIR_DEMUCS_TOOLTIP : INSTALL_DEMUCS_TOOLTIP);
        }

        private void onToggled(ValueChangedEvent<bool> e)
        {
            if (!e.NewValue || hasStem)
                return;

            // Nothing to show yet: the toggle stays off while Demucs runs, and comes on when it is done.
            settings.VocalsWaveform.Value = false;

            if (takeStoredStem())
                settings.VocalsWaveform.Value = true;
            else
                startSeparation();
        }

        /// <summary>
        /// Takes over the stem the stored map was given after it was opened here, by a separation started before the editor was
        /// closed and opened again. False when there is none that can be shown.
        /// </summary>
        private bool takeStoredStem()
        {
            var set = beatmap.Value?.BeatmapSetInfo;

            if (set == null)
                return false;

            var files = beatmapManager.QueryBeatmapSet(s => s.ID == set.ID)?.PerformRead(s => VocalsStem.FilenameIn(s) == null ? null : s.Files.Detach());

            if (files == null)
                return false;

            set.Files.Clear();
            set.Files.AddRange(files);
            Refresh();
            return hasStem;
        }

        private void startSeparation()
        {
            var demucs = manager;

            if (separating || reviewLocked.Value || demucs == null || !demucs.DemucsInstalled)
                return;

            var working = beatmap.Value;
            string? audioFile = working?.Metadata.AudioFile;
            string? storagePath = string.IsNullOrEmpty(audioFile) ? null : working!.BeatmapSetInfo.GetPathForFile(audioFile);

            if (working == null || storagePath == null)
            {
                notifications?.Post(new SimpleErrorNotification { Text = "This map has no audio file to separate the vocals from." });
                return;
            }

            // The song goes to Demucs under its content hash (the storage path's last part): the
            // aligner's work dir caches a separation by the file's name, so two maps' "audio.mp3"
            // must never meet there.
            string dir = Path.Combine(Path.GetTempPath(), "typebeat_vocals", Guid.NewGuid().ToString("N"));
            string input = Path.Combine(dir, Path.GetFileName(storagePath) + Path.GetExtension(audioFile));

            try
            {
                Directory.CreateDirectory(dir);

                using (var source = working.GetStream(storagePath))
                using (var copy = File.Create(input))
                    source.CopyTo(copy);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Could not prepare the song for vocal separation");
                notifications?.Post(new SimpleErrorNotification { Text = $"Could not read the map's audio to separate its vocals: {ex.Message}" });
                deleteQuietly(dir);
                return;
            }

            separating = true;
            Refresh();

            var set = working.BeatmapSetInfo;
            var notification = new ProgressNotification
            {
                Text = "Separating the song's vocals with Demucs...",
                CompletionText = "Vocals separated. View > Vocals waveform",
                State = ProgressNotificationState.Active,
            };

            notifications?.Post(notification);

            Task.Run(async () =>
            {
                VocalsSeparationResult result;

                try
                {
                    result = await demucs.SeparateVocalsAsync(input, line => notification.Text = line, notification.CancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Vocal separation failed");
                    result = VocalsSeparationResult.Fail(ex.Message);
                }

                // On the host's scheduler, not this component's: the editor may be closed by now, and the stem still belongs to the map.
                host.UpdateThread.Scheduler.Add(() => finish(result, set, Path.GetFileName(storagePath), notification, dir));
            });
        }

        private void finish(VocalsSeparationResult result, BeatmapSetInfo set, string songHash, ProgressNotification notification, string dir)
        {
            separating = false;

            try
            {
                if (!result.Success)
                {
                    notification.State = ProgressNotificationState.Cancelled;

                    if (!result.Cancelled)
                        notifications?.Post(new SimpleErrorNotification { Text = $"The vocals could not be separated: {result.Error}" });

                    return;
                }

                // The map may have been deleted, or given another song, while Demucs ran.
                if (beatmapManager.QueryBeatmapSet(s => s.ID == set.ID)?.PerformRead(s => !s.DeletePending && s.Files.Any(f => f.File.Hash == songHash)) != true)
                {
                    notification.State = ProgressNotificationState.Cancelled;
                    return;
                }

                // Added to the map set as an import would have packaged it (backlog 392's file name),
                // so the waveform finds it and a submission carries it.
                using (var stream = File.OpenRead(result.StemPath!))
                    beatmapManager.AddFile(set, stream, Path.GetFileName(result.StemPath!));

                // Song select would go on offering an update for the vocals the online version has.
                beatmapManager.QueryBeatmapSet(s => s.ID == set.ID)?.PerformWrite(s => s.RecordLocalFileManifest());

                ((IWorkingBeatmapCache)beatmapManager).Invalidate(set);
                notification.State = ProgressNotificationState.Completed;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Could not add the separated vocals to the map");
                notification.State = ProgressNotificationState.Cancelled;
                notifications?.Post(new SimpleErrorNotification { Text = $"The vocals were separated but could not be added to the map: {ex.Message}" });
            }
            finally
            {
                deleteQuietly(dir);

                if (result.StemPath != null)
                    deleteQuietly(Path.GetDirectoryName(result.StemPath)!);

                if (!IsDisposed)
                    Refresh();
            }

            if (!IsDisposed && hasStem)
                settings.VocalsWaveform.Value = true;
        }

        private static void deleteQuietly(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // A temp folder; the OS clears it eventually.
            }
        }
    }
}
