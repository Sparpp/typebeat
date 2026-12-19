// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's footer buttons (mods, random, options) as the whole game places them: in a row in the middle of the screen,
    /// under the search controls.
    /// </summary>
    public partial class TestSceneSongSelectFooterButtons : OsuGameTestScene
    {
        private FooterButtonMods modsButton => Game.ChildrenOfType<FooterButtonMods>().Single();

        private FillFlowContainer<ScreenFooterButton> buttonsFlow => (FillFlowContainer<ScreenFooterButton>)modsButton.Parent!;

        private ModSelectOverlay modOverlay => Game.ChildrenOfType<ModSelectOverlay>().Single();

        [Test]
        public void TestButtonsInARowUnderTheSearchBox()
        {
            PushAndConfirm(() => new SoloSongSelect());

            AddUntilStep("the footer buttons are shown", () => Game.ChildrenOfType<FooterButtonMods>().SingleOrDefault() is { IsLoaded: true, IsPresent: true }
                                                               && buttonsFlow.Count == 3);
            AddWaitStep("let the buttons come in", 5);

            AddAssert("in the horizontal middle of the screen", () => buttonsFlow.ScreenSpaceDrawQuad.Centre.X, () => Is.EqualTo(Game.ScreenSpaceDrawQuad.Centre.X).Within(2));
            AddAssert("below the search box", () => buttonsFlow.ScreenSpaceDrawQuad.TopLeft.Y, () => Is.GreaterThan(searchBox.ScreenSpaceDrawQuad.BottomLeft.Y));
            AddAssert("in a row, mods first", () =>
            {
                var buttons = buttonsFlow.Children.ToList();
                return buttons.Count == 3 && buttons[0] == modsButton
                       && buttons[0].ScreenSpaceDrawQuad.Centre.X < buttons[1].ScreenSpaceDrawQuad.Centre.X
                       && buttons[1].ScreenSpaceDrawQuad.Centre.X < buttons[2].ScreenSpaceDrawQuad.Centre.X
                       && buttons.All(b => Math.Abs(b.ScreenSpaceDrawQuad.Centre.Y - buttons[0].ScreenSpaceDrawQuad.Centre.Y) < 1);
            });

            AddStep("click the mods button", () =>
            {
                var point = modsButton.ToScreenSpace(new Vector2(modsButton.DrawWidth / 2, 20));

                InputManager.MoveMouseTo(point);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the mod overlay opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));

            AddStep("click the mods button again", () =>
            {
                InputManager.MoveMouseTo(modsButton.ToScreenSpace(new Vector2(modsButton.DrawWidth / 2, 20)));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the mod overlay closes", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Hidden));
        }

        [Test]
        public void TestBottomBarOnlyShownBehindTheModOverlaysContent()
        {
            PushAndConfirm(() => new SoloSongSelect());

            AddUntilStep("the footer buttons are shown", () => Game.ChildrenOfType<FooterButtonMods>().SingleOrDefault() is { IsLoaded: true, IsPresent: true }
                                                               && buttonsFlow.Count == 3);
            AddWaitStep("let the buttons come in", 5);
            AddAssert("no bottom bar", () => footerBackground.IsPresent, () => Is.False);

            AddStep("open the mod overlay", () => modOverlay.Show());
            AddUntilStep("the bottom bar is shown", () => footerBackground.IsPresent && footerBackground.Alpha == 1);

            AddStep("close the mod overlay", () => modOverlay.Hide());
            AddUntilStep("the bottom bar is gone again", () => footerBackground.IsPresent, () => Is.False);
        }

        private ShearedSearchTextBox searchBox => Game.ChildrenOfType<SongSelect>().Single().ChildrenOfType<ShearedSearchTextBox>().Single();

        private Box footerBackground => Game.ChildrenOfType<ScreenFooter>().Single().ChildrenOfType<Box>().Single(b => b.Name == "Footer background");
    }
}
