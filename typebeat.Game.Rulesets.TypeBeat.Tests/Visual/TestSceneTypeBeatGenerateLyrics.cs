// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Extensions;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatGenerateLyrics : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var map = new Beatmap();
            map.BeatmapInfo.Ruleset = ruleset;
            map.Metadata.Artist = "Editor";
            map.Metadata.Title = "Lyrics";
            map.Metadata.AudioFile = "audio.mp3";
            map.Metadata.Language = BeatmapLanguage.Japanese;
            map.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Line = new LyricLine
                {
                    RawText = "konnichiha sekai",
                    StartTime = 1000,
                    EndTime = 4000,
                    SingEndTime = 3000,
                    Units = new[] { new TimedUnit { Text = "konnichiha sekai", StartTime = 1000, EndTime = 3000 } },
                },
                Granularity = TimingGranularity.Line,
            });
            return map;
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            // It is loaded once, which takes longer than an until step waits when the machine is busy.
            AddStep("load the dictionary", () => OriginalLyricGenerator.GenerateAsync(string.Empty, string.Empty, BeatmapLanguage.Japanese,
                TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToArray(), CancellationToken.None).WaitSafely());
        }

        [Test]
        public void ButtonFollowsTheLanguage()
        {
            showSetup();
            AddAssert("enabled for Japanese without originals", () => button().Enabled.Value);
            AddStep("select English", () => languagePicker().SelectedValues.Value = new[] { BeatmapLanguage.English });
            AddUntilStep("disabled for English", () => !button().Enabled.Value);
            AddStep("select Korean", () => languagePicker().SelectedValues.Value = new[] { BeatmapLanguage.Korean });
            AddUntilStep("enabled for Korean", () => button().Enabled.Value);
            AddStep("undo language change", () => Editor.Undo());
            AddUntilStep("disabled after undo restores English", () => !button().Enabled.Value);
            AddUntilStep("language picker follows undo", () => languagePicker().SelectedValues.Value.SequenceEqual(new[] { BeatmapLanguage.English }));
        }

        [Test]
        public void GeneratedOriginalsCanBeUndoneInTheEditor()
        {
            showSetup();
            AddStep("clear song metadata", () =>
            {
                EditorBeatmap.Metadata.Artist = EditorBeatmap.Metadata.ArtistUnicode = string.Empty;
                EditorBeatmap.Metadata.Title = EditorBeatmap.Metadata.TitleUnicode = string.Empty;
            });
            AddUntilStep("ready for Japanese", () => button().Enabled.Value);
            // The first use reads the whole bundled dictionary, which takes longer than an until step allows on a busy machine.
            AddStep("load the Japanese dictionary", () => JapaneseLyricGenerator.Generate("a"));
            AddStep("click Generate lyrics", () => button().Action?.Invoke());
            AddUntilStep("Japanese originals generated", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[0].Line.Original == "こんにちは 世界");
            AddUntilStep("disabled once originals are present", () => !button().Enabled.Value);
            AddAssert("authored romaji preserved", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[0].Line.RawText == "konnichiha sekai");
            AddAssert("originals available to Polyglot", () => LyricOriginals.HasOriginals(EditorBeatmap));
            AddStep("undo generation", () => Editor.Undo());
            AddUntilStep("enabled again", () => button().Enabled.Value);
            AddAssert("originals removed by undo", () => !LyricOriginals.HasOriginals(EditorBeatmap));
        }

        /// <summary>A hidden setup tab gets no updates, so the originals used to wait for the mapper to open it again.</summary>
        [Test]
        public void GeneratedOriginalsLandWhileAnotherTabIsOpen()
        {
            showSetup();
            AddUntilStep("ready", () => button().Enabled.Value);
            AddStep("generate and go to compose", () =>
            {
                button().Action?.Invoke();
                Editor.Mode.Value = EditorScreenMode.Compose;
            });
            AddUntilStep("the originals are in the map", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[0].Line.Original == "こんにちは 世界");
            AddAssert("still on the compose tab", () => Editor.Mode.Value == EditorScreenMode.Compose);
        }

        private void showSetup()
        {
            AddStep("switch to setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup section loaded", () => Editor.ChildrenOfType<TypeBeatSetupSection>().Any());
        }

        private TypeBeatSetupSection section() => Editor.ChildrenOfType<TypeBeatSetupSection>().Single();
        private FormButton button() => section().ChildrenOfType<FormButton>().Single(b => b.ButtonText.ToString() == "Generate lyrics");
        private FormMultiEnumDropdown<BeatmapLanguage> languagePicker() => Editor.ChildrenOfType<MetadataSection>().Single().ChildrenOfType<FormMultiEnumDropdown<BeatmapLanguage>>().Single();
    }
}
