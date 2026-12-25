// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Separating a song's vocals takes minutes, so the editor may be closed, or the song changed, before they are there.
    /// </summary>
    public partial class TestSceneEditorVocalsSeparation : EditorTestScene
    {
        private readonly StubDemucs demucs = new StubDemucs();

        [Cached(typeof(INotificationOverlay))]
        private readonly RecordingNotificationOverlay notifications = new RecordingNotificationOverlay();

        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        private Guid setId;

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.CacheAs<ILocalAlignerManager>(demucs);
            return dependencies;
        }

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var created = manager.CreateNew(database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach()), API.LocalUser.Value);

            addSong(created.BeatmapSetInfo, 1);
            created.BeatmapInfo.Metadata.AudioFile = "audio.ogg";
            manager.Save(created.BeatmapInfo, new TypeBeatBeatmap { BeatmapInfo = created.BeatmapInfo });
            setId = created.BeatmapSetInfo.ID;

            var info = database.Run(r => r.Find<BeatmapInfo>(created.BeatmapInfo.ID)!.Detach());
            ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
            return manager.GetWorkingBeatmap(info);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheVocalsReachTheMap(bool leaveFirst)
        {
            separate();
            if (leaveFirst) leave();

            AddStep("the vocals are ready", () => demucs.Finish());
            AddUntilStep("the notification is done", () => notifications.Posted.OfType<ProgressNotification>().Single().State == ProgressNotificationState.Completed);
            AddAssert("the map has them", () => storedVocals() == VocalsStem.OGG_FILENAME);
            AddUntilStep("nothing is left behind", () => !Directory.Exists(demucs.Folder) && !Directory.Exists(Path.GetDirectoryName(demucs.Song)));
        }

        [Test]
        public void TheVocalsOfAReplacedSongAreDropped()
        {
            separate();
            leave();
            AddStep("replace the song", () => addSong(database.Run(r => r.Find<BeatmapSetInfo>(setId)!.Detach()), 2));

            AddStep("the vocals are ready", () => demucs.Finish());
            AddUntilStep("the notification is not left running", () => notifications.Posted.OfType<ProgressNotification>().Single().State == ProgressNotificationState.Cancelled);
            AddAssert("the map has no vocals", () => storedVocals() == null);
        }

        /// <summary>The second editor read the map before the vocals were there. Turning the waveform on again used to separate them again.</summary>
        [Test]
        public void TheVocalsAreShownInAnEditorOpenedMeanwhile()
        {
            separate();
            leave();
            AddStep("open the map again", () =>
            {
                var info = database.Run(r => r.Find<BeatmapSetInfo>(setId)!.Beatmaps[0].Detach());
                ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
                Beatmap.Value = manager.GetWorkingBeatmap(info);
                LoadScreen(reopened = new TestEditorLoader());
            });
            AddUntilStep("it is open", () => reopened.Editor?.ReadyForUse == true);

            AddStep("the vocals are ready", () => demucs.Finish());
            AddUntilStep("the map has them", () => storedVocals() == VocalsStem.OGG_FILENAME);
            AddStep("turn the vocals waveform on", () =>
            {
                demucs.Song = null;
                reopened.Editor.TimingMenu.VocalsWaveform.Press();
            });
            AddUntilStep("the vocals are shown", () => Beatmap.Value.VocalsStemWaveform != null && reopened.Editor.TimingMenu.VocalsWaveform.State.Value);
            AddAssert("without separating them again", () => demucs.Song == null);
        }

        private TestEditorLoader reopened = null!;

        private void separate()
        {
            AddStep("turn the vocals waveform on", () =>
            {
                notifications.Posted.Clear();
                demucs.Song = null;
                Editor.TimingMenu.VocalsWaveform.Press();
            });
            AddUntilStep("the separation runs", () => demucs.Song != null);
        }

        private void leave()
        {
            Editor editor = null!;

            AddStep("leave the editor", () => (editor = Editor).Exit());
            AddUntilStep("the editor is gone", () => editor.Parent == null);
        }

        private void addSong(BeatmapSetInfo set, byte content) => manager.AddFile(set, new MemoryStream(new[] { content }), "audio.ogg");

        private string? storedVocals() => database.Run(r => VocalsStem.FilenameIn(r.Find<BeatmapSetInfo>(setId)!));

        private class StubDemucs : ILocalAlignerManager
        {
            public volatile string? Song;
            public string Folder = string.Empty;

            private TaskCompletionSource<VocalsSeparationResult> result = null!;

            public Task<VocalsSeparationResult> SeparateVocalsAsync(string audioPath, Action<string> progress, CancellationToken token)
            {
                result = new TaskCompletionSource<VocalsSeparationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                Song = audioPath;
                return result.Task;
            }

            public void Finish()
            {
                Folder = Path.Combine(Path.GetTempPath(), $"tb_vocals_{Guid.NewGuid():N}");
                Directory.CreateDirectory(Folder);
                string stem = Path.Combine(Folder, VocalsStem.OGG_FILENAME);
                File.WriteAllBytes(stem, new byte[] { 3 });
                result.SetResult(VocalsSeparationResult.Ok(stem));
            }

            public bool DemucsInstalled => true;
            public bool IsInstalled => false;
            public bool NeedsRepair => false;
            public string? InstalledDevice => null;
            public bool GpuDetected => false;
            public string? InstalledVersion => null;
            public string? ShippedVersion => null;

            public Task<LyricImportResult> InstallAsync(Action<string> progress, CancellationToken token) => throw new NotSupportedException();
        }

        private class RecordingNotificationOverlay : INotificationOverlay
        {
            public readonly List<Notification> Posted = new List<Notification>();

            public void Post(Notification notification) => Posted.Add(notification);

            public void Hide()
            {
            }

            public IBindable<int> UnreadCount { get; } = new Bindable<int>();

            public IEnumerable<Notification> AllNotifications => Posted;
        }
    }
}
