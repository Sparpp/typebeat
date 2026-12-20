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
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's footer buttons as the whole game places them: mods and random beside each other above the hand of cards, and mods
    /// on the footer's bar while its overlay is open.
    /// </summary>
    public partial class TestSceneSongSelectFooterButtons : OsuGameTestScene
    {
        private FooterButtonMods modsButton => Game.ChildrenOfType<FooterButtonMods>().Single();

        private FooterButtonRandom randomButton => Game.ChildrenOfType<FooterButtonRandom>().Single();

        private ModSelectOverlay modOverlay => Game.ChildrenOfType<ModSelectOverlay>().Single();

        private ScreenFooter footer => Game.ChildrenOfType<ScreenFooter>().Single();

        private Box footerBackground => footer.ChildrenOfType<Box>().Single(b => b.Name == "Footer background");

        private BeatmapCarousel carousel => Game.ChildrenOfType<BeatmapCarousel>().Single();

        /// <summary>
        /// How far above the top of the hand's cards the bottom of a button is.
        /// </summary>
        private float heightAboveCards(Drawable button) => HandGeometry.MiddleTop(carousel.DrawSize) - carousel.ToLocalSpace(button.ScreenSpaceDrawQuad.BottomLeft).Y;

        private bool aboveCards(Drawable button) => Math.Abs(heightAboveCards(button) - HandGeometry.BUTTONS_LIFT) < 0.5f;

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
        public void TestButtonsSitAboveTheCards()
        {
            enterSongSelect();

            AddAssert("only the two buttons", () => footer.ChildrenOfType<ScreenFooterButton>().Count(), () => Is.EqualTo(2));
            AddUntilStep("both are above the cards", () => aboveCards(modsButton) && aboveCards(randomButton));
            AddUntilStep("mods where it was beside the back button", () => footer.ToLocalSpace(modsButton.ScreenSpaceDrawQuad.TopLeft).X, () => Is.EqualTo(312).Within(0.5f));
            AddUntilStep("random right of it", () => footer.ToLocalSpace(randomButton.ScreenSpaceDrawQuad.TopLeft).X - footer.ToLocalSpace(modsButton.ScreenSpaceDrawQuad.TopRight).X,
                () => Is.EqualTo(HandGeometry.TAB_SPACING).Within(0.5f));
            AddAssert("no bar", () => footerBackground.IsPresent, () => Is.False);

            AddStep("make the hand larger", () => Game.ChildrenOfType<SongSelectHand>().Single().HandSize.Value = 1);
            AddUntilStep("they are above the larger cards", () => carousel.HandScale == 1 && aboveCards(modsButton) && aboveCards(randomButton));

            float randomBefore = 0;

            AddStep("select a mod", () =>
            {
                randomBefore = randomButton.ScreenSpaceDrawQuad.TopLeft.X;
                Game.SelectedMods.Value = new Mod[] { new TypeBeatModHardRock() };
            });
            AddWaitStep("wait", 15);
            AddAssert("random did not move", () => randomButton.ScreenSpaceDrawQuad.TopLeft.X, () => Is.EqualTo(randomBefore).Within(0.5f));
        }

        [Test]
        public void TestModsButtonClosesItsOverlayFromTheBar()
        {
            enterSongSelect();
            AddUntilStep("mods is above the cards", () => aboveCards(modsButton));

            AddStep("click mods", () => click(modsButton));
            AddUntilStep("the mod overlay opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("the bar is shown", () => footerBackground.IsPresent && footerBackground.Alpha == 1);
            AddUntilStep("mods is level with the overlay's first button, and left of it", () =>
            {
                var first = footer.ChildrenOfType<DeselectAllModsButton>().Single().ScreenSpaceDrawQuad;
                return Math.Abs(first.Centre.Y - modsButton.ScreenSpaceDrawQuad.Centre.Y) < 1 && first.TopLeft.X > modsButton.ScreenSpaceDrawQuad.TopRight.X;
            });

            AddStep("click mods again", () => click(modsButton));
            AddUntilStep("the mod overlay closes", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the bar is gone", () => footerBackground.IsPresent, () => Is.False);
            AddUntilStep("both are above the cards again", () => aboveCards(modsButton) && aboveCards(randomButton) && randomButton.State.Value == Visibility.Visible);

            AddStep("press the mods key", () => InputManager.Key(Key.F1));
            AddUntilStep("the mod overlay opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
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
