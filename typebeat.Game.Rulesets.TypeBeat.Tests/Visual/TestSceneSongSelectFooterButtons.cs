// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's footer buttons as the whole game places them: mods and random beside each other at the bottom, where they were
    /// next to a back button, low until the mouse comes near.
    /// </summary>
    public partial class TestSceneSongSelectFooterButtons : OsuGameTestScene
    {
        private FooterButtonMods modsButton => Game.ChildrenOfType<FooterButtonMods>().Single();

        private FooterButtonRandom randomButton => Game.ChildrenOfType<FooterButtonRandom>().Single();

        private ModSelectOverlay modOverlay => Game.ChildrenOfType<ModSelectOverlay>().Single();

        private ScreenFooter footer => Game.ChildrenOfType<ScreenFooter>().Single();

        private Box footerBackground => footer.ChildrenOfType<Box>().Single(b => b.Name == "Footer background");

        /// <summary>
        /// How much of a button is in view above the bottom of the screen.
        /// </summary>
        private float heightInView(Drawable button) => footer.DrawHeight - footer.ToLocalSpace(button.ScreenSpaceDrawQuad.TopLeft).Y;

        private void moveMouseTo(string description, Func<Vector2> positionFromBottomLeft) => AddStep($"move the mouse {description}", () =>
            InputManager.MoveMouseTo(footer.ToScreenSpace(positionFromBottomLeft() * new Vector2(1, -1) + new Vector2(0, footer.DrawHeight))));

        private void enterSongSelect()
        {
            PushAndConfirm(() => new SoloSongSelect());

            moveMouseTo("to the middle of the screen", () => new Vector2(footer.DrawWidth / 2, 300));
            AddUntilStep("the footer buttons are there", () => Game.ChildrenOfType<FooterButtonMods>().SingleOrDefault() is { IsLoaded: true }
                                                               && Game.ChildrenOfType<FooterButtonRandom>().SingleOrDefault() is { IsLoaded: true });
            AddWaitStep("let them come in", 10);
        }

        [Test]
        public void TestButtonsPopUpWhenTheMouseIsNear()
        {
            enterSongSelect();

            AddAssert("only the two buttons", () => footer.ChildrenOfType<ScreenFooterButton>().Count(), () => Is.EqualTo(2));
            AddUntilStep("mods where it was beside the back button", () => footer.ToLocalSpace(modsButton.ScreenSpaceDrawQuad.TopLeft).X, () => Is.EqualTo(312).Within(0.5f));
            AddUntilStep("random right of it, the spacing between them", () => footer.ToLocalSpace(randomButton.ScreenSpaceDrawQuad.TopLeft).X - footer.ToLocalSpace(modsButton.ScreenSpaceDrawQuad.TopRight).X, () => Is.EqualTo(7).Within(0.5f));
            AddAssert("no bar behind them", () => footerBackground.IsPresent, () => Is.False);
            AddUntilStep("both are low, with their tops in view", () => heightInView(modsButton) is > 20 and < 45 && heightInView(randomButton) is > 20 and < 45);

            foreach (var (name, x) in new (string, Func<float>)[] { ("left of mods", () => 280), ("above mods", () => 370), ("right of random", () => footer.ToLocalSpace(randomButton.ScreenSpaceDrawQuad.TopRight).X + 40) })
            {
                moveMouseTo(name, () => new Vector2(x(), 90));
                AddUntilStep("both pop up", () => heightInView(modsButton) > 60 && heightInView(randomButton) > 60);

                moveMouseTo("away", () => new Vector2(footer.DrawWidth / 2, 300));
                AddUntilStep("both go back", () => heightInView(modsButton) < 45 && heightInView(randomButton) < 45);
            }

            moveMouseTo("to the left corner", () => new Vector2(100, 30));
            AddWaitStep("wait", 10);
            AddAssert("both stay low", () => heightInView(modsButton) < 45 && heightInView(randomButton) < 45);

            moveMouseTo("near them again", () => new Vector2(370, 90));
            AddUntilStep("both pop up", () => heightInView(randomButton), () => Is.GreaterThan(60));
            AddStep("move the mouse onto random", () => InputManager.MoveMouseTo(randomButton));
            AddWaitStep("wait", 10);
            AddAssert("it stays up", () => heightInView(randomButton), () => Is.GreaterThan(60));
        }

        [Test]
        public void TestModsButtonStaysUpBesideTheOverlaysControls()
        {
            enterSongSelect();

            AddStep("click the top of the mods button", () =>
            {
                InputManager.MoveMouseTo(modsButton.ToScreenSpace(new Vector2(modsButton.DrawWidth / 2, 10)));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the mod overlay opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));

            moveMouseTo("away", () => new Vector2(footer.DrawWidth / 2, 300));
            AddUntilStep("the bar is shown", () => footerBackground.IsPresent && footerBackground.Alpha == 1);
            AddUntilStep("mods stays up", () => heightInView(modsButton), () => Is.GreaterThan(60));
            AddUntilStep("the overlay's first button is right of it", () =>
            {
                var first = footer.ChildrenOfType<DeselectAllModsButton>().Single();
                return first.ScreenSpaceDrawQuad.TopLeft.X - modsButton.ScreenSpaceDrawQuad.TopRight.X;
            }, () => Is.GreaterThan(0));

            AddStep("press the mods key", () => InputManager.Key(Key.F1));
            AddUntilStep("the mod overlay closes", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the bar is gone", () => footerBackground.IsPresent, () => Is.False);
            AddUntilStep("both are low again", () => heightInView(modsButton) is > 20 and < 45 && heightInView(randomButton) is > 20 and < 45);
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

        [Test]
        public void TestLeaderboardControlsOnTheTopBar()
        {
            PushAndConfirm(() => new SoloSongSelect());

            AddUntilStep("the controls are on the top bar, as wide as the leaderboard", () =>
                barHeader is BeatmapRankingArea.Header header
                && Math.Abs(header.ScreenSpaceDrawQuad.TopLeft.X - leaderboard.ScreenSpaceDrawQuad.TopLeft.X) < 1
                && Math.Abs(header.ScreenSpaceDrawQuad.TopRight.X - leaderboard.ScreenSpaceDrawQuad.TopRight.X) < 1);

            AddUntilStep("the controls are shown", () => eye.Parent!.Alpha, () => Is.EqualTo(1));
            AddStep("click the scope", () => click(barHeader!.ChildrenOfType<BeatmapRankingArea.ScopeDropdown.TextHeader>().Single()));
            AddUntilStep("the list is open", () => scopeItems().Length > 0 && scopeItems().All(i => i.IsPresent && i.ScreenSpaceDrawQuad.Height > 1));
            AddWaitStep("let it open", 10);
            AddStep("click Local", () => click(scopeItems()[(int)BeatmapLeaderboardScope.Local]));
            AddUntilStep("the leaderboard shows Local", () => leaderboard.Scope.Value, () => Is.EqualTo(BeatmapLeaderboardScope.Local));

            AddStep("open the mods", () => modOverlay.Show());
            AddUntilStep("the controls are gone", () => eye.Parent!.IsPresent, () => Is.False);
            AddAssert("the heading is not", () => barHeadings().Single().IsPresent);
            AddStep("close the mods", () => modOverlay.Hide());
            AddUntilStep("the controls are back", () => eye.Parent!.Alpha, () => Is.EqualTo(1));

            AddStep("click the eye", () => click(eye));
            AddUntilStep("the leaderboard is hidden", () => leaderboard.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddStep("click it again", () => click(eye));
            AddUntilStep("the leaderboard is shown", () => leaderboard.State.Value, () => Is.EqualTo(Visibility.Visible));
        }

        [Test]
        public void TestPanelsStartEquallyFarUnderTheTopBar()
        {
            PushAndConfirm(() => new SoloSongSelect());

            AddUntilStep("the song info starts level with the search box", () =>
                Math.Abs(Game.ChildrenOfType<BeatmapTitleWedge>().Single().ScreenSpaceDrawQuad.TopLeft.Y - Game.ChildrenOfType<ShearedSearchTextBox>().First().ScreenSpaceDrawQuad.TopLeft.Y), () => Is.LessThan(1));
            AddUntilStep("the leaderboard starts at the bar", () =>
                Math.Abs(leaderboard.ScreenSpaceDrawQuad.TopLeft.Y - Game.Toolbar.ScreenSpaceDrawQuad.BottomLeft.Y), () => Is.LessThan(1));
        }

        private BeatmapRankingArea.Header? barHeader => Game.Toolbar.ChildrenOfType<BeatmapRankingArea.Header>().SingleOrDefault();

        private BeatmapLeaderboardWedge leaderboard => Game.ChildrenOfType<BeatmapLeaderboardWedge>().Single();

        private Drawable eye => barHeader!.ChildrenOfType<BeatmapRankingArea.VisibilityButton>().Single();

        private Drawable[] scopeItems() => barHeader!.ChildrenOfType<Menu.DrawableMenuItem>().Cast<Drawable>().ToArray();

        private void click(Drawable drawable)
        {
            InputManager.MoveMouseTo(drawable);
            InputManager.Click(MouseButton.Left);
        }

        private SectionHeading[] barHeadings() => Game.Toolbar.ChildrenOfType<SectionHeading>().ToArray();

        private Drawable columnHeading => Game.ChildrenOfType<BeatmapRankingArea>().Single().ChildrenOfType<SectionHeading>().Single().Parent!;
    }
}
