// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Rulesets.TypeBeat.Tutorial;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The whole tutorial, with a player who gets the first line wrong the first time.
    /// </summary>
    public partial class TestSceneTutorialFromStartToEnd : OsuGameTestScene
    {
        private readonly TypeBeatRuleset ruleset = new TypeBeatRuleset();
        private readonly List<string> shown = new List<string>();

        private TutorialTypist? typist;
        private TutorialScreen? screen;
        private int tries;

        [Test]
        public void TestFromStartToEnd()
        {
            open();

            foreach (var section in TutorialScript.Sections)
            {
                foreach (var caption in section.Captions)
                {
                    says(caption);

                    if (caption.Focus == TutorialFocus.Mods)
                        clickMods();
                    else if (caption.Focus == TutorialFocus.AllMods)
                        lookAtMods();
                    else if (section.Practice != null)
                        goOn();
                }
            }

            AddAssert("the game can ask about the link", () => screen!.OverlayActivationMode.Value, () => Is.Not.EqualTo(OverlayActivation.Disabled));
        }

        [Test]
        public void TestThereAndBack()
        {
            var first = TutorialScript.Sections[0].Captions;

            open();
            says(first[0]);
            rightClick();
            AddAssert("still at the first", () => shown.LastOrDefault(), () => Is.EqualTo(first[0].Text));

            for (int i = 1; i < first.Count - 1; i++)
            {
                goOn();
                says(first[i]);
            }

            rightClick();
            says(first[^3]);
            AddUntilStep("song select gone", () => !screen.ChildrenOfType<TutorialSongSelect>().Any());
            AddUntilStep("the game plays", () => screen.ChildrenOfType<TutorialRun>().LastOrDefault()?.ByTheGame, () => Is.True);

            goOn();
            says(first[^2]);
            clickMods();
            says(first[^1]);

            rightClick();
            says(first[^2]);
            AddUntilStep("mods closed", () => modSelect()?.State.Value, () => Is.EqualTo(Visibility.Hidden));
            clickMods();
            says(first[^1]);

            aMoment();
            AddAssert("spoken", () => screen.ChildrenOfType<TutorialVoice>().Single().Speaking);
            AddStep("escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("went on", () => playersTurn(0));
            AddAssert("quiet for the player", () => !screen.ChildrenOfType<TutorialVoice>().Single().Speaking);

            rightClick();
            says(first[^1]);
            AddUntilStep("mods open", () => modSelect()?.State.Value, () => Is.EqualTo(Visibility.Visible));
            aMoment();
            AddStep("click", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("went on", () => playersTurn(0));

            AddStep("click", () => InputManager.Click(MouseButton.Left));
            aMoment();
            AddAssert("has to be got right", () => playersTurn(0));

            AddStep("get it right", () => tries = 1);
            says(TutorialScript.Sections[1].Captions[0]);

            rightClick();
            AddUntilStep("back at the line before", () => playersTurn(0));
            AddStep("click", () => InputManager.Click(MouseButton.Left));
            says(TutorialScript.Sections[1].Captions[0]);

            AddStep("escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("left", () => !screen!.IsCurrentScreen());
        }

        private bool playersTurn(int section) => screen!.IsCurrentScreen()
                                                 && screen.ChildrenOfType<TutorialRun>().LastOrDefault() is { IsLoaded: true, ByTheGame: false } run
                                                 && run.Practice == TutorialScript.Sections[section].Practice;

        private void says(TutorialCaption caption) => AddUntilStep($"\"{caption.Text}\"", () => screen is { IsLoaded: true } && shown.LastOrDefault() == caption.Text);

        private void goOn() => AddRepeatStep("move on", () => InputManager.Key(Key.Enter), 1);

        private void rightClick() => AddStep("right click", () =>
        {
            InputManager.MoveMouseTo(screen!);
            InputManager.Click(MouseButton.Right);
        });

        // A press right after something came up is not for it.
        private void aMoment()
        {
            double start = 0;

            AddStep("wait a moment", () => start = Time.Current);
            AddUntilStep("a moment later", () => Time.Current > start + 600);
        }

        private void open() => AddStep("open the tutorial", () =>
        {
            shown.Clear();
            tries = 0;

            typist = new TutorialTypist(InputManager, ruleset);
            Game.ScreenStack.Push(screen = new TutorialScreen(ruleset));
        });

        private void clickMods()
        {
            TutorialOutline? button() => screen.ChildrenOfType<TutorialSongSelect>().SingleOrDefault()?.ChildrenOfType<TutorialOutline>().Single();

            AddUntilStep("song select there", () => button() is { IsLoaded: true, IsPresent: true, Parent.Alpha: 1 });
            AddUntilStep("told to click after enter", () =>
            {
                InputManager.Key(Key.Enter);
                return screen.ChildrenOfType<TutorialHint>().Any();
            });
            AddAssert("did not move on", () => screen.ChildrenOfType<TutorialSongSelect>().Any() && !screen.ChildrenOfType<TutorialRun>().Any());
            AddUntilStep("click the button for the mods", () =>
            {
                if (modSelect()?.State.Value == Visibility.Visible)
                    return true;

                // It can still change places on a busy computer.
                if (button() is { IsPresent: true, Parent.Alpha: 1 } mods)
                {
                    InputManager.MoveMouseTo(mods);
                    InputManager.Click(MouseButton.Left);
                }

                return false;
            });
            AddAssert("no overlay opened", () => Game.OverlayActivationMode.Value, () => Is.EqualTo(OverlayActivation.Disabled));
        }

        private void lookAtMods()
        {
            AddUntilStep("every mod on the screen", () => modSelect()!.ChildrenOfType<ModPanel>().Where(p => p.IsPresent).All(p =>
                Game.ScreenSpaceDrawQuad.Contains(p.ScreenSpaceDrawQuad.TopLeft) && Game.ScreenSpaceDrawQuad.Contains(p.ScreenSpaceDrawQuad.BottomRight)));
            AddAssert("search box does not have the keyboard", () => modSelect()!.SearchTextBox.HasFocus, () => Is.False);
            AddUntilStep("click on a mod", () =>
            {
                if (modSelect()?.ChildrenOfType<ModPanel>().FirstOrDefault(p => p.IsPresent) is { } panel)
                {
                    InputManager.MoveMouseTo(panel);
                    InputManager.Click(MouseButton.Left);
                }

                return !screen.ChildrenOfType<TutorialSongSelect>().Any();
            });
            AddAssert("no mod selected", () => Game.SelectedMods.Value, () => Is.Empty);
            AddAssert("back button there again", () => screen!.BackButtonVisibility.Value);
        }

        private ModSelectOverlay? modSelect() => screen.ChildrenOfType<ModSelectOverlay>().SingleOrDefault();

        protected override void Update()
        {
            base.Update();

            typist?.Update();

            if (screen?.IsLoaded != true)
                return;

            string text = screen.ChildrenOfType<TutorialCaptionDisplay>().Single().Text;

            if (text.Length > 0 && text != shown.LastOrDefault())
                shown.Add(text);

            if (screen.ChildrenOfType<TutorialRun>().LastOrDefault() is { ByTheGame: false, IsLoaded: true } current && current != typist!.Played)
                typist.Type(current, tries++ == 0 ? TutorialPlayer.TypesNothing : TutorialPlayer.GetsItRight);
        }
    }
}
