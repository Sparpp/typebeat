// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Overlays.Toolbar;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's footer buttons (mods, random, options) as the whole game places them: hanging from the top of the screen,
    /// centred, in front of the toolbar.
    /// </summary>
    public partial class TestSceneSongSelectFooterButtons : OsuGameTestScene
    {
        private FooterButtonMods modsButton => Game.ChildrenOfType<FooterButtonMods>().Single();

        private FillFlowContainer<ScreenFooterButton> buttonsFlow => (FillFlowContainer<ScreenFooterButton>)modsButton.Parent!;

        private ModSelectOverlay modOverlay => Game.ChildrenOfType<ModSelectOverlay>().Single();

        [Test]
        public void TestButtonsHangFromTheTopInFrontOfTheToolbar()
        {
            PushAndConfirm(() => new SoloSongSelect());

            AddUntilStep("the footer buttons are shown", () => Game.ChildrenOfType<FooterButtonMods>().SingleOrDefault() is { IsLoaded: true, IsPresent: true }
                                                               && buttonsFlow.Count == 3);
            AddUntilStep("the toolbar is shown", () => Game.ChildrenOfType<Toolbar>().Single().State.Value, () => Is.EqualTo(Visibility.Visible));
            AddWaitStep("let the buttons come in", 5);

            AddAssert("centred on the screen", () => buttonsFlow.ScreenSpaceDrawQuad.Centre.X, () => Is.EqualTo(Game.ScreenSpaceDrawQuad.Centre.X).Within(1));
            AddAssert("their top at the top of the screen", () => buttonsFlow.ScreenSpaceDrawQuad.TopLeft.Y, () => Is.EqualTo(Game.ScreenSpaceDrawQuad.TopLeft.Y).Within(1));

            AddStep("click the mods button where it covers the toolbar", () =>
            {
                var toolbar = Game.ChildrenOfType<Toolbar>().Single();
                var point = modsButton.ToScreenSpace(new Vector2(modsButton.DrawWidth / 2, 20));

                if (!toolbar.ScreenSpaceDrawQuad.Contains(point))
                    throw new InvalidOperationException("The click is meant to land where the button covers the toolbar.");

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

        private Box footerBackground => Game.ChildrenOfType<ScreenFooter>().Single().ChildrenOfType<Box>().Single(b => b.Name == "Footer background");
    }
}
