// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Vocals separated in the editor are vocals the map has: it is not offered the update that would bring those of the
    /// online version.
    /// </summary>
    public partial class TestSceneEditorVocalsUpdateOffer : EditorTestScene
    {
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
            dependencies.CacheAs<ILocalAlignerManager>(new StubDemucs());
            return dependencies;
        }

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var created = manager.CreateNew(database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach()), API.LocalUser.Value);

            manager.AddFile(created.BeatmapSetInfo, new MemoryStream(new byte[] { 1 }), "audio.ogg");
            created.BeatmapInfo.Metadata.AudioFile = "audio.ogg";
            manager.Save(created.BeatmapInfo, new TypeBeatBeatmap { BeatmapInfo = created.BeatmapInfo });
            setId = created.BeatmapSetInfo.ID;

            var info = database.Run(r => r.Find<BeatmapInfo>(created.BeatmapInfo.ID)!.Detach());
            ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
            return manager.GetWorkingBeatmap(info);
        }

        [Test]
        public void TestVocalsMadeInTheEditorAreNotOfferedAsAnUpdate()
        {
            AddStep("the online version has vocals", () => database.Write(r => r.Find<BeatmapSetInfo>(setId)!.RecordOnlineFileManifest(SetFileManifest.VOCALS_STEM)));
            AddAssert("an update is offered", () => upToDate(), () => Is.False);

            AddStep("turn the vocals waveform on", () => Editor.TimingMenu.VocalsWaveform.Press());
            AddUntilStep("the map has vocals", () => database.Run(r => VocalsStem.FilenameIn(r.Find<BeatmapSetInfo>(setId)!)) != null);
            AddAssert("no update is offered", () => upToDate());
        }

        private bool upToDate() => database.Run(r => r.Find<BeatmapSetInfo>(setId)!.Detach().AllBeatmapsUpToDate);

        private class StubDemucs : ILocalAlignerManager
        {
            public Task<VocalsSeparationResult> SeparateVocalsAsync(string audioPath, Action<string> progress, CancellationToken token)
            {
                string folder = Path.Combine(Path.GetTempPath(), $"tb_vocals_{Guid.NewGuid():N}");
                Directory.CreateDirectory(folder);
                string stem = Path.Combine(folder, VocalsStem.OGG_FILENAME);
                File.WriteAllBytes(stem, new byte[] { 3 });
                return Task.FromResult(VocalsSeparationResult.Ok(stem));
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
    }
}
