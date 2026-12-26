// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Two difficulties that share one bundled lyric font file, as a copied difficulty does: the file stays in the set for as
    /// long as one of them names it. Saves go to the real beatmap manager.
    /// </summary>
    public partial class TestSceneBundledFontSiblings : EditorTestScene
    {
        private const string font_file = "lyricfont.ttf";

        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private Guid editedId;
        private Guid otherId;

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var created = manager.CreateNew(ruleset, API.LocalUser.Value);
            editedId = created.BeatmapInfo.ID;

            using (var stream = new MemoryStream(new byte[] { 1, 2, 3, 4 }))
                manager.AddFile(created.BeatmapSetInfo, stream, font_file);

            var content = new TypeBeatBeatmap { BeatmapInfo = created.BeatmapInfo };
            content.BeatmapInfo.Metadata.Artist = "Editor";
            content.BeatmapInfo.Metadata.Title = "Bundled font";
            content.BeatmapInfo.Metadata.LyricFont = "Some font";
            content.BeatmapInfo.Metadata.LyricFontFile = font_file;
            content.BeatmapInfo.DifficultyName = "Easy";
            content.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "hello",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 2000,
                    Units = new[] { new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 2000, Source = TimingSource.Explicit } },
                },
            });

            manager.Save(created.BeatmapInfo, content);
            otherId = manager.CopyExistingDifficulty(reload(editedId).BeatmapSetInfo, reload(editedId)).BeatmapInfo.ID;
            return reload(editedId);
        }

        [Test]
        public void TestUntickingTheBundleLeavesTheOtherDifficultyItsFont()
        {
            AddAssert("both name the file", () => fontFileOf(editedId) == font_file && fontFileOf(otherId) == font_file && inSet());

            untick();
            AddUntilStep("this one no longer names it", () => string.IsNullOrEmpty(fontFileOf(editedId)));
            AddAssert("the other one does, and it is there", () => fontFileOf(otherId) == font_file && inSet());

            AddUntilStep("reloaded", () => Editor?.ReadyForUse == true && !Editor.HasUnsavedChanges);
            AddStep("open the other one", () => Editor.SwitchToDifficulty(reload(otherId).BeatmapInfo));
            AddUntilStep("opened", () => Editor?.ReadyForUse == true && EditorBeatmap.BeatmapInfo.ID == otherId);

            untick();
            AddUntilStep("nothing names it, and it is gone", () => string.IsNullOrEmpty(fontFileOf(otherId)) && !inSet());
        }

        private void untick()
        {
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup shown", () => Editor.ChildrenOfType<TypeBeatSetupSection>().SingleOrDefault()?.IsLoaded == true && bundleToggle().IsLoaded);
            AddAssert("ticked", () => bundleToggle().Current.Value);
            AddStep("untick it", () => bundleToggle().Current.Value = false);
        }

        private FormCheckBox bundleToggle()
            => Editor.ChildrenOfType<FormCheckBox>().Single(c => c.Caption.ToString() == TypeBeatSetupSection.BUNDLE_FONT_CAPTION);

        private string? fontFileOf(Guid id) => reload(id).Beatmap?.Metadata.LyricFontFile;

        private bool inSet() => realm.Run(r => r.Find<BeatmapInfo>(editedId)!.BeatmapSet!.GetFile(font_file) != null);

        private WorkingBeatmap reload(Guid id)
        {
            var info = realm.Run(r => r.Find<BeatmapInfo>(id)!.Detach());
            ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
            return manager.GetWorkingBeatmap(info);
        }
    }
}
