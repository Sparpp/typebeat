// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using osu.Framework.Allocation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The File menu's Autosave: off by default; on, every change is saved once the map is still.</summary>
    public partial class TestSceneEditorAutosave : EditorTestScene
    {
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>
                {
                    new TypeBeatHitObject
                    {
                        StartTime = 1000,
                        LineIndex = 0,
                        Granularity = Beatmaps.TimingGranularity.Word,
                        Line = new Beatmaps.LyricLine
                        {
                            RawText = "hello world",
                            StartTime = 1000,
                            EndTime = 3000,
                            SingEndTime = 2800,
                            Units = new[]
                            {
                                new Beatmaps.TimedUnit { Text = "hello", StartTime = 1000, EndTime = 1900, Source = Beatmaps.TimingSource.Explicit },
                                new Beatmaps.TimedUnit { Text = "world", StartTime = 1900, EndTime = 2800, Source = Beatmaps.TimingSource.Explicit },
                            },
                        },
                    },
                },
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            return beatmap;
        }

        [Test]
        public void TestOffByDefault_OnSavesEachChange()
        {
            AddStep("autosave at its default", () => config.GetBindable<bool>(OsuSetting.EditorAutosave).SetDefault());
            AddAssert("save the map", () => Editor.Save());

            AddStep("change the title", () => changeTitle("first"));
            AddWaitStep("wait past the autosave delay", (int)(typebeat.Game.Screens.Edit.Editor.AUTOSAVE_DELAY / 100) + 5);
            AddAssert("off by default: the change waits for a save", () => Editor.HasUnsavedChanges);

            AddStep("turn autosave on", () => config.SetValue(OsuSetting.EditorAutosave, true));
            AddUntilStep("what was unsaved is saved", () => !Editor.HasUnsavedChanges);

            AddStep("change the title again", () => changeTitle("second"));
            AddAssert("unsaved at first", () => Editor.HasUnsavedChanges);
            AddUntilStep("then saved", () => !Editor.HasUnsavedChanges);

            AddStep("turn autosave off", () => config.SetValue(OsuSetting.EditorAutosave, false));
        }

        /// <summary>A map in the middle of a drag is not still: what it holds then may never become a change.</summary>
        [Test]
        public void TestWaitsForAHeldDragToEnd()
        {
            AddAssert("save the map", () => Editor.Save());
            AddStep("turn autosave on", () => config.SetValue(OsuSetting.EditorAutosave, true));
            AddStep("change the title, then hold a drag", () =>
            {
                changeTitle("held");
                EditorBeatmap.BeginChange();
            });
            AddWaitStep("wait past the autosave delay", (int)(typebeat.Game.Screens.Edit.Editor.AUTOSAVE_DELAY / 100) + 5);
            AddAssert("not saved during the drag", () => Editor.HasUnsavedChanges);

            AddStep("let go", () => EditorBeatmap.EndChange());
            AddUntilStep("then saved", () => !Editor.HasUnsavedChanges);

            AddStep("turn autosave off", () => config.SetValue(OsuSetting.EditorAutosave, false));
        }

        private void changeTitle(string title)
        {
            EditorBeatmap.BeginChange();
            EditorBeatmap.Metadata.Title = title;
            EditorBeatmap.EndChange();
        }
    }
}
