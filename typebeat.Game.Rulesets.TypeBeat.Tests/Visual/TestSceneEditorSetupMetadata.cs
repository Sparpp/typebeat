// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The song's texts in the setup screen and the editor's undo history.</summary>
    public partial class TestSceneEditorSetupMetadata : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Uta";
            beatmap.BeatmapInfo.Metadata.TitleUnicode = "歌";
            beatmap.BeatmapInfo.Metadata.Tags = "old";
            beatmap.HitObjects.Add(new TypeBeatHitObject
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

            return beatmap;
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup shown", () => Editor.ChildrenOfType<MetadataSection>().SingleOrDefault()?.IsLoaded == true
                                              && Editor.ChildrenOfType<ResourcesSection>().SingleOrDefault()?.IsLoaded == true);
            AddWaitStep("let it fade in", 5);
        }

        [Test]
        public void TestUndoIsShownInTheBoxes()
        {
            deleteLastLetter(EditorSetupStrings.RomanisedTitle);
            AddStep("press Enter", () => InputManager.Key(Key.Enter));
            AddAssert("in the map", () => EditorBeatmap.Metadata.Title, () => Is.EqualTo("Ut"));

            AddStep("undo", () => Editor.Undo());
            AddAssert("undone in the map", () => EditorBeatmap.Metadata.Title, () => Is.EqualTo("Uta"));
            AddUntilStep("and in its box", () => box(EditorSetupStrings.RomanisedTitle).Current.Value == "Uta" && box(EditorSetupStrings.Title).Current.Value == "歌");
            AddAssert("which is no new change", () => !Editor.HasUnsavedChanges);

            deleteLastLetter(BeatmapsetsStrings.ShowInfoMapperTags);
            AddStep("press Enter", () => InputManager.Key(Key.Enter));
            AddAssert("another box leaves it undone", () => (EditorBeatmap.Metadata.Tags, EditorBeatmap.Metadata.Title, EditorBeatmap.Metadata.TitleUnicode), () => Is.EqualTo(("ol", "Uta", "歌")));

            AddStep("undo", () => Editor.Undo());
            AddStep("redo", () => Editor.Redo());
            AddUntilStep("redo is shown too", () => box(BeatmapsetsStrings.ShowInfoMapperTags).Current.Value == "ol");
        }

        private void deleteLastLetter(LocalisableString caption)
        {
            AddStep("click a box", () =>
            {
                InputManager.MoveMouseTo(box(caption));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("focused", () => box(caption).ChildrenOfType<TextBox>().Single().HasFocus);
            AddStep("delete its last letter", () =>
            {
                InputManager.Key(Key.End);
                InputManager.Key(Key.BackSpace);
            });
        }

        private FormTextBox box(LocalisableString caption) => Editor.ChildrenOfType<MetadataSection>().Single().ChildrenOfType<FormTextBox>().Single(b => b.Caption == caption);
    }
}
