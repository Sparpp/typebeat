// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Choosing another difficulty asks about unsaved changes. When the save picked there fails, the editor stays and the switch is off:
    /// leaving later really leaves. Saves go to the real beatmap manager.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneEditorFailedSaveOnSwitch : EditorTestScene
    {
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

            var content = new TypeBeatBeatmap { BeatmapInfo = created.BeatmapInfo };
            content.BeatmapInfo.Metadata.Artist = "Editor";
            content.BeatmapInfo.Metadata.Title = "Failed save";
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
        public void TestLeavingAfterAFailedSaveDoesNotOpenTheOtherDifficulty()
        {
            Editor first = null!;

            AddStep("take the other difficulty's name", () =>
            {
                first = Editor;
                EditorBeatmap.BeatmapInfo.DifficultyName = reload(otherId).BeatmapInfo.DifficultyName;
                EditorBeatmap.SaveState();
            });
            AddUntilStep("unsaved", () => Editor.HasUnsavedChanges);
            AddStep("open the other one", () => Editor.SwitchToDifficulty(reload(otherId).BeatmapInfo));
            AddUntilStep("asked about the changes", () => DialogOverlay.CurrentDialog is PromptForSaveDialog);
            AddStep("save", () => DialogOverlay.CurrentDialog!.PerformAction<PopupDialogOkButton>());
            AddUntilStep("the prompt is gone", () => DialogOverlay.CurrentDialog == null);
            AddAssert("still here, not saved", () => first.IsCurrentScreen() && first.HasUnsavedChanges);

            AddStep("put the name back", () => EditorBeatmap.BeatmapInfo.DifficultyName = "Easy");
            AddStep("save", () => Assert.That(Editor.Save(), Is.True));
            AddStep("leave", () => first.Exit());
            AddUntilStep("left", () => !first.IsCurrentScreen());
            AddWaitStep("wait", 10);
            AddAssert("no editor opened", () => Editor == first && Stack.CurrentScreen is not EditorLoader and not Screens.Edit.Editor);
        }

        private WorkingBeatmap reload(Guid id)
        {
            var info = realm.Run(r => r.Find<BeatmapInfo>(id)!.Detach());
            ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
            return manager.GetWorkingBeatmap(info);
        }
    }
}
