// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.IO.Stores;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Rulesets.TypeBeat;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>Editor lyric text follows the typing font and editor toggle, while ignoring map fonts.</summary>
    public partial class TestSceneTypeBeatEditor
    {
        [Test]
        public void TestTypingFontAppliesToEditorLyricsLiveAndIgnoresMapFonts()
        {
            AddUntilStep("compose screen shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("enable typing font with a custom map font present", () =>
            {
                lyricFontConfig().SetValue(TypeBeatRulesetSetting.UseTypingFontInEditor, true);
                lyricFontConfig().SetValue(TypeBeatRulesetSetting.UseMapFonts, true);
                EditorBeatmap.BeatmapInfo.Metadata.LyricFont = LyricFontManager.OPEN_DYSLEXIC;
                EditorBeatmap.BeatmapInfo.Metadata.LyricFontFile = "custom-map-font.ttf";
            });
            AddStep("show the original-script editor", () => TypeBeatEditorOperations.SetLineOriginal(EditorBeatmap, firstLine(), "hello source"));
            AddUntilStep("word script editor shown", () => Editor.ChildrenOfType<WordScriptEditor>().Single().WordColumnCount > 0);
            AddStep("choose the bundled typing font", () => lyricFontConfig().GetBindable<string>(TypeBeatRulesetSetting.LyricFont).Value = LyricFontManager.OPEN_DYSLEXIC);

            AddUntilStep("line input uses typing font", () =>
            {
                var input = Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<OsuTextBox>().FirstOrDefault();
                return input != null && input.FontFamily == LyricFontManager.OPEN_DYSLEXIC
                       && input.ChildrenOfType<OsuSpriteText>().Any(s => s.Font.Family == LyricFontManager.OPEN_DYSLEXIC);
            });

            AddUntilStep("active line preview uses typing font", () =>
                Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().ChildrenOfType<FreestyleTextFlow>().First()
                    .ChildrenOfType<OsuSpriteText>().Any(s => s.Font.Family == LyricFontManager.OPEN_DYSLEXIC));

            AddUntilStep("word script inputs use typing font", () =>
                Editor.ChildrenOfType<WordScriptEditor>().Single().ChildrenOfType<OsuTextBox>().Count() >= 2
                && Editor.ChildrenOfType<WordScriptEditor>().Single().ChildrenOfType<OsuTextBox>()
                    .All(box => box.FontFamily == LyricFontManager.OPEN_DYSLEXIC
                                && box.ChildrenOfType<OsuSpriteText>().Any(s => s.Font.Family == LyricFontManager.OPEN_DYSLEXIC)));

            AddUntilStep("word timeline labels use typing font", () =>
                Editor.ChildrenOfType<LyricTimeline>().Single().ChildrenOfType<OsuSpriteText>()
                    .Any(s => s.Text.ToString() == "hello world" && s.Font.Family == LyricFontManager.OPEN_DYSLEXIC));

            OsuTextBox? focusedScriptBox = null;
            string? scriptTextBeforeFontChange = null;
            AddStep("focus a populated word script input", () =>
            {
                focusedScriptBox = Editor.ChildrenOfType<WordScriptEditor>().Single().ChildrenOfType<OsuTextBox>()
                    .First(box => !string.IsNullOrEmpty(box.Text));
                scriptTextBeforeFontChange = focusedScriptBox.Text;
                InputManager.MoveMouseTo(focusedScriptBox);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("populated word script input focused", () => focusedScriptBox?.HasFocus == true);
            AddStep("switch back to the built-in editor font while editing", () =>
                lyricFontConfig().SetValue(TypeBeatRulesetSetting.LyricFont, TypeBeatRulesetConfigManager.LYRIC_FONT_DEFAULT));
            AddUntilStep("same focused input keeps text and updates font", () =>
            {
                if (focusedScriptBox == null)
                    return false;

                var liveBoxes = Editor.ChildrenOfType<WordScriptEditor>().Single().ChildrenOfType<OsuTextBox>();
                string expectedFamily = OsuFont.GetFont(size: focusedScriptBox.FontSize).Family;
                var glyphs = focusedScriptBox.ChildrenOfType<OsuSpriteText>()
                    .Where(sprite => !string.IsNullOrEmpty(sprite.Text.ToString())).ToArray();

                return liveBoxes.Any(box => ReferenceEquals(box, focusedScriptBox))
                       && focusedScriptBox.HasFocus
                       && focusedScriptBox.Text == scriptTextBeforeFontChange
                       && focusedScriptBox.FontFamily == null
                       && glyphs.Length > 0
                       && glyphs.All(sprite => sprite.Font.Family == expectedFamily);
            });
            AddUntilStep("line input ignores the custom map font", () =>
                Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<OsuTextBox>().All(box => box.FontFamily == null));
            AddUntilStep("active preview ignores the custom map font", () =>
                Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().ChildrenOfType<FreestyleTextFlow>().First().FontFamily == null);
            AddUntilStep("word script inputs ignore the custom map font", () =>
                Editor.ChildrenOfType<WordScriptEditor>().Single().ChildrenOfType<OsuTextBox>().All(box => box.FontFamily == null));
            AddUntilStep("timeline ignores the custom map font", () =>
                Editor.ChildrenOfType<LyricTimeline>().Single().ChildrenOfType<OsuSpriteText>()
                    .Any(s => s.Text.ToString() == "hello world" && s.Font.Family == TypeBeatStyle.Mono(16).Family));
            AddStep("restore typing font defaults", () =>
            {
                lyricFontConfig().SetValue(TypeBeatRulesetSetting.UseTypingFontInEditor, true);
                lyricFontConfig().SetValue(TypeBeatRulesetSetting.LyricFont, TypeBeatRulesetConfigManager.LYRIC_FONT_DEFAULT);
            });
        }

        [Resolved]
        private FontStore fonts { get; set; } = null!;

        /// <summary>The text after a freestyle letter stays still while the letter changes, in a font whose letters differ in width too.</summary>
        [Test]
        public void TestFreestyleLettersDoNotMoveTheTextInAProportionalFont()
        {
            var shown = new HashSet<string>();
            var widths = new List<float>();
            double time = 0;

            FreestyleTextFlow header() => Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().ChildrenOfType<FreestyleTextFlow>().First();
            OsuSpriteText word() => Editor.ChildrenOfType<LyricTimeline>().Single().ChildrenOfType<OsuSpriteText>().First(s => s.IsPresent && s.Text.ToString().EndsWith("more", System.StringComparison.Ordinal));

            AddUntilStep("compose screen shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("a line with freestyle letters in the typing font", () =>
            {
                lyricFontConfig().SetValue(TypeBeatRulesetSetting.UseTypingFontInEditor, true);
                lyricFontConfig().SetValue(TypeBeatRulesetSetting.LyricFont, LyricFontManager.OPEN_DYSLEXIC);
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, firstLine(), "&&more");
                state().SelectedLine.Value = firstLine();
                EditorClock.Stop();
            });
            AddUntilStep("both labels use it", () => header().Text.EndsWith("&&more", System.StringComparison.Ordinal) && header().FontFamily == LyricFontManager.OPEN_DYSLEXIC
                                                    && word().Font.Family == LyricFontManager.OPEN_DYSLEXIC);

            AddRepeatStep("go through the letters", () => EditorClock.Seek(time += 65), 20);
            AddStep("watch both labels", () => header().OnUpdate += _ =>
            {
                shown.Add(word().Text.ToString());
                widths.Add(header().DrawWidth);
            });
            AddUntilStep("twenty more letters shown", () =>
            {
                EditorClock.Seek(time = time > 2800 ? 0 : time + 65);
                return shown.Count >= 20;
            });

            // Two letters, each within the pool's own tolerance.
            AddAssert("the line's text never moved", () => widths.Max() - widths.Min(), () => Is.LessThan(2f));
            AddAssert("nor the word's", () =>
            {
                string name = word().Font.FontName;
                float[] advances = shown.SelectMany(w => w.Take(2)).Distinct().Select(c => fonts.Get(name, c)!.XAdvance * 16).ToArray();
                return advances.Max() - advances.Min();
            }, () => Is.LessThan(1f));

            AddStep("restore the default font", () => lyricFontConfig().SetValue(TypeBeatRulesetSetting.LyricFont, TypeBeatRulesetConfigManager.LYRIC_FONT_DEFAULT));
        }

        private TypeBeatRulesetConfigManager lyricFontConfig()
            => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;
    }
}
