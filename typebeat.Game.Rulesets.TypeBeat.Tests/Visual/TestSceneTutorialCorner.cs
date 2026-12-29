// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Input;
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
        public void TestThereAndBack()
        {
            clickCorner(new Vector2(100, 100));
            AddWaitStep("wait", 5);
            AddAssert("nothing outside of the triangle", () => Game.ScreenStack.CurrentScreen is MainMenu);

            clickCorner(new Vector2(30, 30));
            AddUntilStep("in the tutorial", () => Game.ScreenStack.CurrentScreen is TutorialScreen { IsLoaded: true });
            AddUntilStep("the player's turn", () =>
            {
                InputManager.Key(Key.Enter);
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

        private void clickCorner(Vector2 fromCorner) => AddStep($"click {fromCorner} from the corner", () =>
        {
            InputManager.MoveMouseTo(corner.ToScreenSpace(corner.DrawSize - fromCorner));
            InputManager.Click(MouseButton.Left);
        });
    }
}
