// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Backgrounds;
using typebeat.Game.Input;
using typebeat.Game.Screens.Backgrounds;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK.Input;
using Classic = typebeat.Game.Screens.Menu.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The experimental classic main menu (<see cref="OsuSetting.ClassicMainMenu"/>): the main menu whose
    /// logo opens into a row of buttons, with a picture behind it.
    /// </summary>
    public partial class TestSceneClassicMainMenu : OsuGameTestScene
    {
        private MenuButtonSystem buttons => Game.ChildrenOfType<MenuButtonSystem>().Single();

        private OsuLogo logo => Game.ChildrenOfType<OsuLogo>().Single();

        private MenuSky sky => Game.ChildrenOfType<MenuSky>().Single();

        [Test]
        public void TestTurningItOnOrOffSwapsTheMenu()
        {
            openMenu();
            AddAssert("the current menu", () => buttons, () => Is.InstanceOf<ButtonSystem>());
            AddAssert("no picture", pictureShown, () => Is.False);
            AddUntilStep("the night sky", () => sky.Parent!.Alpha == 1);

            setClassic(true);
            AddUntilStep("the classic menu, as open", () => buttons is Classic.ButtonSystem && buttons.State == ButtonSystemState.TopLevel);
            AddUntilStep("logo with the buttons", () => logo.Interactive && logo.IsTracking);
            AddUntilStep("a picture", pictureShown);
            AddUntilStep("no night sky", () => sky.Parent!.Alpha == 0);

            setClassic(false);
            AddUntilStep("the current menu, as open", () => buttons is ButtonSystem && buttons.State == ButtonSystemState.TopLevel);
            AddUntilStep("logo to itself", () => !logo.Interactive && !logo.IsTracking);
            AddUntilStep("no picture", () => !pictureShown());
            AddUntilStep("the night sky", () => sky.Parent!.Alpha == 1);
        }

        [Test]
        public void TestTheLogoOpensAndClosesTheClassicMenu()
        {
            openMenu();
            setClassic(true);
            AddUntilStep("the classic menu", () => buttons is Classic.ButtonSystem && logo.IsTracking);

            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddAssert("buttons away", () => buttons.State == ButtonSystemState.Initial);
            AddUntilStep("logo in the middle", () => !logo.IsTracking && logo.Scale.X == 1);

            AddStep("click the logo", () =>
            {
                InputManager.MoveMouseTo(logo);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("buttons out", () => buttons.State == ButtonSystemState.TopLevel);
            AddStep("press M for play", () => InputManager.Key(Key.M));
            AddAssert("which holds only back, solo and multi", () => buttons.ChildrenOfType<Classic.MainMenuButton>()
                                                                             .Count(b => b.VisibleStateMin == ButtonSystemState.Play && b.VisibleStateMax == ButtonSystemState.Play), () => Is.EqualTo(3));
        }

        [Test]
        public void TestSwappedWhileAnotherScreenIsOpen()
        {
            openMenu();
            PushAndConfirm(() => new Screens.Select.SoloSongSelect());

            setClassic(true);
            AddStep("back to the menu", () => Game.ScreenStack.CurrentScreen.Exit());
            AddUntilStep("the classic menu, open", () => buttons is Classic.ButtonSystem && buttons.State == ButtonSystemState.TopLevel);
            AddUntilStep("where it belongs", () => logo.IsTracking && buttons.X == 0);
        }

        /// <summary>
        /// Time flies in a headless game, which may have the menu put itself away for want of a player at any moment.
        /// </summary>
        private void openMenu()
        {
            AddStep("no idling", () => Game.ChildrenOfType<GameIdleTracker>().ToArray().ForEach(t => t.Expire()));
            AddStep("open the menu", () => buttons.State = ButtonSystemState.TopLevel);
        }

        // A headless game has the pictures' names but not always the pictures.
        private bool pictureShown() => Game.ChildrenOfType<BackgroundScreenDefault>().Any(s => s.ChildrenOfType<Background>().Any());

        private void setClassic(bool classic)
            => AddStep($"classic {(classic ? "on" : "off")}", () => Game.LocalConfig.SetValue(OsuSetting.ClassicMainMenu, classic));

        [TearDownSteps]
        public override void TearDownSteps()
        {
            setClassic(false);
            base.TearDownSteps();
        }
    }
}
