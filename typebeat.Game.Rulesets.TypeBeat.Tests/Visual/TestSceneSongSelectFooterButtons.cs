// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Screens;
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
    /// Song select's footer (mods, random, options) as the whole game places it: out of sight below the screen, until the mouse
    /// comes to the hand of cards and the hand rises with it.
    /// </summary>
    public partial class TestSceneSongSelectFooterButtons : OsuGameTestScene
    {
        private FooterButtonMods modsButton => Game.ChildrenOfType<FooterButtonMods>().Single();

        private FillFlowContainer<ScreenFooterButton> buttonsFlow => (FillFlowContainer<ScreenFooterButton>)modsButton.Parent!;

        private ModSelectOverlay modOverlay => Game.ChildrenOfType<ModSelectOverlay>().Single();

        private BeatmapCarousel carousel => Game.ChildrenOfType<BeatmapCarousel>().Single();

        private float screenBottom => Game.ScreenSpaceDrawQuad.BottomLeft.Y;

        private float bottomOf(Drawable drawable) => drawable.ScreenSpaceDrawQuad.BottomLeft.Y;

        private float topOf(Drawable drawable) => drawable.ScreenSpaceDrawQuad.TopLeft.Y;

        private void enterSongSelect()
        {
            PushAndConfirm(() => new SoloSongSelect());

            AddStep("move the mouse away from the hand", () => InputManager.MoveMouseTo(Game.ScreenSpaceDrawQuad.Centre - new Vector2(0, Game.ScreenSpaceDrawQuad.Height * 0.1f)));
            AddUntilStep("the footer buttons are there", () => Game.ChildrenOfType<FooterButtonMods>().SingleOrDefault() is { IsLoaded: true } && buttonsFlow.Count == 3);
            AddUntilStep("the hand is at rest", () => carousel.Raise == 0);
        }

        private void moveToHand() => AddStep("move the mouse to the hand", () =>
            InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2, carousel.DrawHeight - HandGeometry.TOP_FROM_BOTTOM + 20))));

        private void assertFooterInPlace()
        {
            AddUntilStep("the bar is at the bottom of the screen", () => Math.Abs(bottomOf(footerBackground) - screenBottom), () => Is.LessThan(1));
            AddAssert("it is drawn", () => footerBackground.IsPresent && footerBackground.Alpha == 1);
            AddUntilStep("the buttons are in a row on it, mods first", () =>
            {
                var buttons = buttonsFlow.Children.ToList();
                return buttons.Count == 3 && buttons[0] == modsButton
                       && buttons[0].ScreenSpaceDrawQuad.Centre.X < buttons[1].ScreenSpaceDrawQuad.Centre.X
                       && buttons[1].ScreenSpaceDrawQuad.Centre.X < buttons[2].ScreenSpaceDrawQuad.Centre.X
                       && buttons.All(b => Math.Abs(topOf(b) - topOf(buttons[0])) < 1 && topOf(b) < topOf(footerBackground));
            });
        }

        private void assertFooterOutOfSight()
        {
            AddUntilStep("the bar is below the screen", () => topOf(footerBackground), () => Is.GreaterThanOrEqualTo(screenBottom));
            AddUntilStep("so are the buttons", () => buttonsFlow.All(b => topOf(b) >= screenBottom));
        }

        [Test]
        public void TestFooterComesUpWithTheHand()
        {
            enterSongSelect();
            assertFooterOutOfSight();

            moveToHand();
            AddUntilStep("the hand rises", () => carousel.Raise == 1);
            assertFooterInPlace();

            AddStep("move the mouse to the mods button", () => InputManager.MoveMouseTo(modsButton));
            AddWaitStep("wait", 10);
            AddAssert("the hand stays up", () => carousel.Raise, () => Is.EqualTo(1));

            AddStep("click it", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("the mod overlay opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("the bar is at the bottom of the screen", () => Math.Abs(bottomOf(footerBackground) - screenBottom), () => Is.LessThan(1));

            AddStep("click it again", () =>
            {
                InputManager.MoveMouseTo(modsButton);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the mod overlay closes", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Hidden));

            AddStep("move the mouse away", () => InputManager.MoveMouseTo(Game.ScreenSpaceDrawQuad.Centre - new Vector2(0, Game.ScreenSpaceDrawQuad.Height * 0.2f)));
            AddUntilStep("the hand goes back down", () => carousel.Raise == 0);
            assertFooterOutOfSight();
        }

        [Test]
        public void TestHandDoesNotFallFromUnderTheMouse()
        {
            // Right at the top of the area at the side of the screen, where the raised hand is lower than the resting one.
            enterSongSelect();
            AddStep("move the mouse just into the area at the right", () =>
            {
                float distance = carousel.DrawWidth / 2 - 20;
                float top = HandGeometry.RaiseAreaTop(distance, carousel.DrawSize, 0);
                InputManager.MoveMouseTo(carousel.ToScreenSpace(new Vector2(carousel.DrawWidth / 2 + distance, top + 5)));
            });
            AddUntilStep("the hand rises", () => carousel.Raise == 1);
            AddWaitStep("wait", 10);
            AddAssert("the hand stays up", () => carousel.Raise, () => Is.EqualTo(1));
        }

        [Test]
        public void TestFooterComesUpForWhatItsButtonsOpenFromTheKeyboard()
        {
            enterSongSelect();

            AddStep("press the mods key", () => InputManager.Key(Key.F1));
            AddUntilStep("the mod overlay opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("the bar is at the bottom of the screen", () => Math.Abs(bottomOf(footerBackground) - screenBottom), () => Is.LessThan(1));

            AddStep("press it again", () => InputManager.Key(Key.F1));
            AddUntilStep("the mod overlay closes", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Hidden));
            assertFooterOutOfSight();
        }

        [Test]
        public void TestRankingHeadingIsOnTheTopBarWhileSongSelectIsShown()
        {
            PushAndConfirm(() => new SoloSongSelect());

            AddUntilStep("the heading is on the top bar", () => barHeadings().Length, () => Is.EqualTo(1));
            AddUntilStep("in the middle of it", () => Math.Abs(barHeadings()[0].ScreenSpaceDrawQuad.Centre.X - Game.Toolbar.ScreenSpaceDrawQuad.Centre.X), () => Is.LessThan(1));
            AddUntilStep("and not above the leaderboard too", () => columnHeading.IsPresent, () => Is.False);

            AddStep("hide the top bar", () => Game.Toolbar.Hide());
            AddUntilStep("the heading is above the leaderboard", () => columnHeading.IsPresent);
            AddStep("show the top bar", () => Game.Toolbar.Show());
            AddUntilStep("the heading is back on the bar only", () => columnHeading.IsPresent, () => Is.False);

            AddStep("leave song select", () => Game.ScreenStack.CurrentScreen.Exit());
            AddUntilStep("the heading is gone from the top bar", () => barHeadings().Length, () => Is.EqualTo(0));
        }

        private SectionHeading[] barHeadings() => Game.Toolbar.ChildrenOfType<SectionHeading>().ToArray();

        private Drawable columnHeading => Game.ChildrenOfType<BeatmapRankingArea>().Single().ChildrenOfType<SectionHeading>().Single().Parent!;

        private Box footerBackground => Game.ChildrenOfType<ScreenFooter>().Single().ChildrenOfType<Box>().Single(b => b.Name == "Footer background");
    }
}
