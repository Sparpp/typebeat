// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Input;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.FirstRunSetup;
using typebeat.Game.Rulesets.TypeBeat.Tutorial;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The bottom right corner of the main menu opens the tutorial.
    /// </summary>
    public partial class TestSceneTutorialCorner : OsuGameTestScene
    {
        private TutorialCorner corner => Game.ChildrenOfType<TutorialCorner>().Single();

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("no idling", () => Game.ChildrenOfType<GameIdleTracker>().ToArray().ForEach(t => t.Expire()));
            AddStep("open the menu", () => Game.ChildrenOfType<ButtonSystem>().Single().State = ButtonSystemState.TopLevel);
            AddUntilStep("corner there", () => corner.State.Value, () => Is.EqualTo(Visibility.Visible));
        }

        [Test]
        public void TestNewPlayersAreToldToClick()
        {
            AddUntilStep("told", () => hintShown);

            AddStep("click the words", () =>
            {
                InputManager.MoveMouseTo(corner.ChildrenOfType<TutorialHint>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("in the tutorial", () => Game.ScreenStack.CurrentScreen is TutorialScreen { IsLoaded: true });

            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("back at the menu", () => Game.ScreenStack.CurrentScreen is MainMenu && corner.State.Value == Visibility.Visible);
            AddAssert("no longer told", () => !hintShown);
        }

        [Test]
        public void TestTheSetupEndsWithIt()
        {
            FirstRunSetupOverlay setup = null!;

            AddUntilStep("told", () => hintShown);
            AddStep("open the setup", () =>
            {
                setup = Game.ChildrenOfType<FirstRunSetupOverlay>().Single();
                Game.LocalConfig.SetValue(OsuSetting.ShowFirstRunSetup, true);
                setup.Show();
            });
            AddUntilStep("go to its last step", () =>
            {
                if (setup.CurrentScreen is ScreenTutorial { IsLoaded: true })
                    return true;

                if (setup.CurrentScreen is { IsLoaded: true })
                    setup.NextButton?.TriggerClick();

                return false;
            });
            AddAssert("nothing after it", () => setup.NextButton!.Text, () => Is.EqualTo(CommonStrings.Finish));

            AddStep("play the tutorial", () => setup.CurrentScreen.ChildrenOfType<RoundedButton>().Single().TriggerClick());
            AddUntilStep("in the tutorial", () => Game.ScreenStack.CurrentScreen is TutorialScreen { IsLoaded: true });
            AddAssert("the setup is over", () => setup.State.Value == Visibility.Hidden && setup.Completed && !Game.LocalConfig.Get<bool>(OsuSetting.ShowFirstRunSetup));

            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("back at the menu", () => Game.ScreenStack.CurrentScreen is MainMenu && corner.State.Value == Visibility.Visible);
            AddAssert("no longer told", () => !hintShown);
        }

        [Test]
        public void TestNotToldOnTheNextStart()
        {
            AddUntilStep("told", () => hintShown);

            AddStep("start the game again", () =>
            {
                Remove(Game, true);
                CreateGame();
            });
            ConfirmAtMainMenu();
            AddUntilStep("menu open", () =>
            {
                Game.ChildrenOfType<ButtonSystem>().Single().State = ButtonSystemState.TopLevel;
                return corner.State.Value == Visibility.Visible;
            });
            AddAssert("not told", () => !hintShown);
        }

        [Test]
        public void TestThereAndBack()
        {
            AddStep("not a new player", () => Game.Dependencies.Get<SessionStatics>().SetValue(Static.ShowTutorialHint, false));

            clickCorner(new Vector2(100, 100));
            AddWaitStep("wait", 5);
            AddAssert("nothing outside of the triangle", () => Game.ScreenStack.CurrentScreen is MainMenu);

            clickCorner(new Vector2(30, 30));
            AddUntilStep("in the tutorial", () => Game.ScreenStack.CurrentScreen is TutorialScreen { IsLoaded: true });
            AddUntilStep("the player's turn", () =>
            {
                InputManager.Key(Key.Enter);

                // The one thing that takes a click.
                if (Game.ChildrenOfType<TutorialSongSelect>().SingleOrDefault()?.ChildrenOfType<TutorialOutline>().Single() is { IsPresent: true, Parent.Alpha: 1 } mods)
                {
                    InputManager.MoveMouseTo(mods);
                    InputManager.Click(MouseButton.Left);
                }

                return Game.ChildrenOfType<TutorialRun>().LastOrDefault() is { IsLoaded: true, ByTheGame: false };
            });

            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("back at the menu", () => Game.ScreenStack.CurrentScreen is MainMenu);
        }

        [Test]
        public void TestNotOnTheClassicMenu()
        {
            AddStep("classic main menu", () => Game.LocalConfig.SetValue(OsuSetting.ClassicMainMenu, true));
            AddAssert("no corner", () => corner.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddStep("and back", () => Game.LocalConfig.SetValue(OsuSetting.ClassicMainMenu, false));
            AddUntilStep("corner there", () => corner.State.Value, () => Is.EqualTo(Visibility.Visible));
        }

        private bool hintShown => corner.ChildrenOfType<TutorialHint>().Single() is { IsLoaded: true, IsPresent: true, Parent.Alpha: > 0 };

        private void clickCorner(Vector2 fromCorner) => AddStep($"click {fromCorner} from the corner", () =>
        {
            InputManager.MoveMouseTo(corner.ToScreenSpace(corner.DrawSize - fromCorner));
            InputManager.Click(MouseButton.Left);
        });
    }
}
