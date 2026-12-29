// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osuTK;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Components.Timelines.Summary;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>A save the mapper asks for takes the text still being typed in a line's or a word's box, which stays focused.</summary>
    public partial class TestSceneEditorSaveWhileTyping : EditorTestScene
    {
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Save while typing";

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "hello world",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 2800,
                    Units = new[]
                    {
                        new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 1900, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "world", StartTime = 1900, EndTime = 2800, Source = TimingSource.Explicit },
                    },
                },
            });

            return beatmap;
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();
            AddUntilStep("line shown", () => Editor.ChildrenOfType<LineListPanel.LineRow>().Count() == 1);
        }

        [Test]
        public void TestSavingTakesTheLineBeingTyped()
        {
            type(lineBox, "hello worlds");
            pressCtrl(Key.S);

            AddAssert("the map has it", () => line().RawText, () => Is.EqualTo("hello worlds"));
            AddAssert("nothing is left unsaved", () => !Editor.HasUnsavedChanges);
            AddAssert("still typing", () => lineBox().HasFocus && lineBox().Text == "hello worlds");

            AddStep("leave the box", () => InputManager.Key(Key.Enter));
            AddWaitStep("settle", 2);
            AddAssert("leaving it changes nothing more", () => !Editor.HasUnsavedChanges);

            AddStep("leave the editor", () => Editor.Exit());
            AddUntilStep("left with the text", () => !Editor.IsCurrentScreen() && line().RawText == "hello worlds");
        }

        [Test]
        public void TestATextTheLineCannotTakeDoesNotStopTheSave()
        {
            AddStep("another edit", () =>
            {
                EditorBeatmap.BeginChange();
                EditorBeatmap.Metadata.Title = "changed";
                EditorBeatmap.EndChange();
            });
            type(lineBox, string.Empty);
            pressCtrl(Key.S);

            AddAssert("saved", () => !Editor.HasUnsavedChanges);
            AddAssert("the line is as it was", () => line().RawText, () => Is.EqualTo("hello world"));
        }

        [Test]
        public void TestATapPassTimesTheTextBeingTyped()
        {
            type(lineBox, "hello worlds");

            clickTime();
            AddUntilStep("recording", () => tapTiming().Active && EditorClock.IsRunning);
            AddAssert("the pass has it", () => tapTiming().Session!.WordAt(1), () => Is.EqualTo("worlds"));

            AddWaitStep("let the song run", 2);
            AddStep("tap", () => InputManager.Key(Key.Space));
            AddUntilStep("tapped", () => tapTiming().Session!.TappedCount == 1);

            clickTime();
            AddUntilStep("committed", () => !tapTiming().Active);
            AddAssert("the map still has it", () => line().RawText, () => Is.EqualTo("hello worlds"));
        }

        [Test]
        public void TestATapPassLeavesOutTheWordJustEmptied()
        {
            showWordBoxes();
            AddStep("pick the second word", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SelectUnit(1));
            type(lastWordBox, string.Empty);

            clickTime();
            AddUntilStep("recording", () => tapTiming().Active && EditorClock.IsRunning);
            AddAssert("the pass times the word that is left", () => Enumerable.Range(0, tapTiming().Session!.Queue.Count).Select(tapTiming().Session!.WordAt),
                () => Is.EqualTo(new[] { "hitori" }));

            AddWaitStep("let the song run", 2);
            AddStep("tap", () => InputManager.Key(Key.Space));
            AddUntilStep("tapped", () => tapTiming().Session!.TappedCount == 1);

            clickTime();
            AddUntilStep("committed", () => !tapTiming().Active);
            AddAssert("the word is still without its text", () => line().Units.Count == 1 && line().UnromanisedWords.Count == 1);
        }

        [Test]
        public void TestUndoAfterSavingStepsBackOverTheTypedText()
        {
            type(lineBox, "hello worlds");
            pressCtrl(Key.S);
            AddAssert("the map has it", () => line().RawText == "hello worlds");

            pressCtrl(Key.Z);
            AddUntilStep("back to what it was", () => line().RawText == "hello world" && lineBox().Text == "hello world");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestTestPlayAsksToSaveTheLineBeingTyped(bool withTheMouse)
        {
            type(lineBox, "hello worlds");

            if (withTheMouse)
            {
                AddStep("click Test", () =>
                {
                    InputManager.MoveMouseTo(Editor.ChildrenOfType<TestGameplayButton>().Single());
                    InputManager.Click(MouseButton.Left);
                });
            }
            else
                AddStep("press F5", () => InputManager.Key(Key.F5));

            AddUntilStep("asked to save", () => DialogOverlay.CurrentDialog is SaveRequiredPopupDialog);
            AddAssert("no test play yet", () => Editor.IsCurrentScreen());
            AddAssert("the map has the text", () => line().RawText, () => Is.EqualTo("hello worlds"));

            AddStep("save", () => DialogOverlay.CurrentDialog!.ChildrenOfType<PopupDialogOkButton>().Single().TriggerClick());
            AddUntilStep("then it is played", () => !Editor.IsCurrentScreen());
            AddAssert("with nothing left unsaved", () => !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestAutosaveLeavesTheLineBeingTyped()
        {
            type(lineBox, "hello wor");
            AddStep("turn autosave on after another edit", () =>
            {
                EditorBeatmap.BeginChange();
                EditorBeatmap.Metadata.Title = "changed";
                EditorBeatmap.EndChange();
                config.SetValue(OsuSetting.EditorAutosave, true);
            });
            AddUntilStep("saved", () => !Editor.HasUnsavedChanges);
            AddAssert("without the half typed word", () => line().RawText == "hello world" && lineBox().HasFocus && lineBox().Text == "hello wor");
            AddStep("turn autosave off", () => config.SetValue(OsuSetting.EditorAutosave, false));
        }

        [Test]
        public void TestLeavingAsksToSaveTheLineBeingTyped()
        {
            type(lineBox, "hello worlds");
            AddStep("leave the editor", () => Editor.Exit());

            AddUntilStep("asked whether to save", () => DialogOverlay.CurrentDialog is PromptForSaveDialog);
            AddAssert("still in the editor, with the text", () => Editor.IsCurrentScreen() && line().RawText == "hello worlds");

            AddStep("forget the changes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("left without asking again", () => !Editor.IsCurrentScreen());
        }

        [Test]
        public void TestLeavingWithNothingNewInTheBoxDoesNotAsk()
        {
            type(lineBox, "hello world");
            AddStep("leave the editor", () => Editor.Exit());
            AddUntilStep("left", () => !Editor.IsCurrentScreen());
        }

        [Test]
        public void TestSavingTakesTheWordBeingTyped()
        {
            showWordBoxes();

            OsuTextBox typedIn = null!;

            type(wordBox, "futari");
            AddStep("remember the box", () => typedIn = wordBox());
            pressCtrl(Key.S);

            AddAssert("the map has it", () => line().Units[0].Text, () => Is.EqualTo("futari"));
            AddAssert("the same box, its cursor untouched", () => wordBox(), () => Is.SameAs(typedIn));
            AddAssert("nothing is left unsaved", () => !Editor.HasUnsavedChanges);
            AddAssert("still typing", () => wordBox().HasFocus && wordBox().Text == "futari");

            // An emptied box takes its word's text away, which waits until the box is left.
            AddStep("empty it", () => wordBox().Text = string.Empty);
            pressCtrl(Key.S);
            AddAssert("the word stays for now", () => line().Units[0].Text == "futari");
        }

        [Test]
        public void TestTheWordAfterAnEmptiedOneIsStillTheOneTyped()
        {
            AddStep("two unromanised words between the typed ones", () =>
            {
                var hit = hitObject();

                EditorBeatmap.BeginChange();
                hit.Line = new LyricLine
                {
                    RawText = "hello world", StartTime = 1000, EndTime = 3000, SingEndTime = 2800, Units = hit.Line.Units,
                    UnromanisedWords = new[] { new UnromanisedWord(1, "日", 1800, 1840), new UnromanisedWord(1, "月", 1850, 1890) },
                };
                EditorBeatmap.Update(hit);
                EditorBeatmap.EndChange();
                Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SelectLine(hit);
            });
            AddUntilStep("word boxes shown", () => Editor.ChildrenOfType<WordScriptEditor>().Single().WordColumnCount == 4);

            type(() => scriptBoxes().Single(b => b.Text == "日"), string.Empty);

            // Straight into the next word's lower box, which is the click that takes the first word out.
            type(() => scriptBoxes().Where(b => b.PlaceholderText.ToString() == "romanise me").Last(), "tsuki");
            AddAssert("the emptied word is gone", () => line().UnromanisedWords.Select(w => w.Original), () => Is.EqualTo(new[] { "月" }));

            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("the word typed at is the one romanised", () => line().RawText, () => Is.EqualTo("hello tsuki world"));
            AddAssert("with its original", () => line().Units[1].Original, () => Is.EqualTo("月"));
        }

        [Test]
        public void TestUndoInAWordBoxTakesBackWhatIsTypedFirst()
        {
            double before = 0;

            showWordBoxes();
            AddStep("move the last word", () =>
            {
                before = line().Units[1].StartTime;
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, hitObject(), 1, before + 100, 2700);
            });
            type(lastWordBox, "da");

            pressCtrl(Key.Z);
            AddAssert("the text is as it was", () => lastWordBox().Text, () => Is.EqualTo("de"));
            AddAssert("the word stays moved", () => line().Units[1].StartTime, () => Is.EqualTo(before + 100));

            pressCtrl(Key.Z);
            AddUntilStep("now the move is undone", () => line().Units[1].StartTime, () => Is.EqualTo(before));
            AddUntilStep("the cursor is in the box again", () => lastWordBox().HasFocus);

            AddStep("type once more", () => lastWordBox().Text = "da");
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("the map has it", () => line().RawText, () => Is.EqualTo("hitori da"));
        }

        /// <summary>What was typed in one box can change what another one says, also the one clicked to leave it.</summary>
        [Test]
        public void TestTheBoxClickedNextShowsTheNewText()
        {
            OsuTextBox lineOriginal() => scriptBoxes().First();

            showWordBoxes();
            AddAssert("the line's original", () => lineOriginal().Text.Replace("|", string.Empty), () => Is.EqualTo("ひとりで"));

            type(() => scriptBoxes().ElementAt(1), "一人");
            AddStep("click into the line's original", () =>
            {
                InputManager.MoveMouseTo(lineOriginal());
                InputManager.Click(MouseButton.Left);
            });

            AddAssert("the map has the word", () => line().Units[0].Original, () => Is.EqualTo("一人"));
            AddUntilStep("the box says so too", () => lineOriginal().Text.Replace("|", string.Empty), () => Is.EqualTo("一人で"));
            AddUntilStep("and has the cursor", () => lineOriginal().HasFocus);
        }

        /// <summary>The box clicked to leave a changed one is replaced by a new one, which takes the keys from where the click was.</summary>
        [Test]
        public void TestTypingGoesOnInTheBoxClickedNext()
        {
            showWordBoxes();

            clickInto(lastWordBox, 2);
            press(Key.T);
            AddAssert("typed in the first box", () => lastWordBox().Text, () => Is.EqualTo("det"));

            clickInto(wordBox, 3);
            AddAssert("the map has it", () => line().RawText, () => Is.EqualTo("hitori det"));
            press(Key.S);
            AddAssert("typed where the click was", () => wordBox().Text, () => Is.EqualTo("hitsori"));

            press(Key.Enter);
            AddAssert("the map has that too", () => line().RawText, () => Is.EqualTo("hitsori det"));

            clickInto(lineBox, 0);
            press(Key.M);
            AddAssert("another box still takes text", () => lineBox().Text, () => Does.StartWith("m"));
        }

        [Test]
        public void TestTypingGoesOnAfterAnUndoInAWordBox()
        {
            double before = 0;

            showWordBoxes();
            AddStep("move the last word", () =>
            {
                before = line().Units[1].StartTime;
                TypeBeatEditorOperations.SetUnitTiming(EditorBeatmap, hitObject(), 1, before + 100, 2700);
            });
            AddStep("rename the first", () => TypeBeatEditorOperations.SetWordText(EditorBeatmap, hitObject(), 0, "futari"));
            AddWaitStep("settle", 2);

            clickInto(lastWordBox, 1);
            pressCtrl(Key.Z);
            AddUntilStep("undone", () => wordBox().Text == "hitori" && lastWordBox().HasFocus);

            press(Key.T);
            AddAssert("typed where the cursor was", () => lastWordBox().Text, () => Is.EqualTo("dte"));
            AddAssert("no word moved", () => line().Units[1].StartTime, () => Is.EqualTo(before + 100));

            press(Key.Enter);
            clickInto(lineBox, 0);
            press(Key.M);
            AddAssert("another box still takes text", () => lineBox().Text, () => Does.StartWith("m"));
        }

        /// <summary>Clicks behind the first <paramref name="characters"/> characters of a box.</summary>
        private void clickInto(Func<OsuTextBox> box, int characters)
        {
            AddStep($"click behind {characters} characters", () =>
            {
                var glyphs = box().ChildrenOfType<OsuSpriteText>().Where(t => t.IsPresent && t.Text.ToString().Length == 1).ToArray();
                var at = characters == 0 ? glyphs[0].ScreenSpaceDrawQuad.TopLeft : glyphs[characters - 1].ScreenSpaceDrawQuad.TopRight;

                InputManager.MoveMouseTo(new Vector2(at.X, box().ScreenSpaceDrawQuad.Centre.Y));
                InputManager.Click(MouseButton.Left);
            });
            AddWaitStep("settle", 3);
            AddAssert("focused", () => box().HasFocus);
        }

        private void press(Key key)
        {
            AddStep($"press {key}", () => InputManager.Key(key));
            AddWaitStep("settle", 2);
        }

        private void type(Func<OsuTextBox> box, string text)
        {
            AddStep("click a box", () =>
            {
                InputManager.MoveMouseTo(box());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("focused", () => box().HasFocus);
            AddStep($"type '{text}'", () => box().Text = text);
        }

        private void pressCtrl(Key key)
        {
            AddStep($"press ctrl+{key}", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(key);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddWaitStep("settle", 2);
        }

        private void showWordBoxes()
        {
            AddStep("give the line an original", () =>
            {
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Japanese;
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, hitObject(), "hitori de");
                TypeBeatEditorOperations.SetLineOriginal(EditorBeatmap, hitObject(), "ひとりで");
                Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.SelectLine(hitObject());
            });
            AddUntilStep("word boxes shown", () => Editor.ChildrenOfType<WordScriptEditor>().Single().WordColumnCount == 2);
        }

        private void clickTime() => AddStep("click Time", () =>
        {
            InputManager.MoveMouseTo(Editor.ChildrenOfType<RulesetActionButton>().Single());
            InputManager.Click(MouseButton.Left);
        });

        private TapTimingOverlay tapTiming() => Editor.ChildrenOfType<LyricComposeScreen>().Single().TapTiming;

        private OsuTextBox lineBox() => Editor.ChildrenOfType<LineListPanel.LineRow>().Single().TextBox;

        private OsuTextBox wordBox() => wordBoxes().First();

        private OsuTextBox lastWordBox() => wordBoxes().Last();

        private IEnumerable<OsuTextBox> wordBoxes() => Editor.ChildrenOfType<WordScriptEditor>().Single().ChildrenOfType<OsuTextBox>().Where(b => b.PlaceholderText.ToString() == "romanised");

        private IEnumerable<OsuTextBox> scriptBoxes() => Editor.ChildrenOfType<WordScriptEditor>().Single().ChildrenOfType<OsuTextBox>();

        private TypeBeatHitObject hitObject() => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Single();

        private LyricLine line() => hitObject().Line;
    }
}
