// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Overlays.Toolbar;
using typebeat.Game.Database;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's footer buttons as the whole game places them: mods, random and options in a column down the left edge of the
    /// screen, turned a quarter turn clockwise with their icons and text upright, in until the mouse comes near.
    /// </summary>
    public partial class TestSceneSongSelectFooterButtons : OsuGameTestScene
    {
        private FooterButtonMods modsButton => Game.ChildrenOfType<FooterButtonMods>().Single();

        private FooterButtonRandom randomButton => Game.ChildrenOfType<FooterButtonRandom>().Single();

        private FooterButtonOptions optionsButton => Game.ChildrenOfType<FooterButtonOptions>().Single();

        private ScreenFooterButton[] allButtons => new ScreenFooterButton[] { modsButton, randomButton, optionsButton };

        private ModSelectOverlay modOverlay => Game.ChildrenOfType<ModSelectOverlay>().Single();

        private ScreenFooter footer => Game.ChildrenOfType<ScreenFooter>().Single();

        private Box footerBackground => footer.ChildrenOfType<Box>().Single(b => b.Name == "Footer background");

        /// <summary>
        /// The screen as the footer lays itself out on it, in UI units.
        /// </summary>
        private Drawable screen => footer.Parent!;

        private Vector2[] corners(Drawable drawable)
        {
            var quad = drawable.ScreenSpaceDrawQuad;
            return new[] { quad.TopLeft, quad.TopRight, quad.BottomLeft, quad.BottomRight }.Select(c => screen.ToLocalSpace(c)).ToArray();
        }

        /// <summary>
        /// How far a button reaches into the screen from its left edge.
        /// </summary>
        private float widthInView(Drawable button) => corners(button).Max(c => c.X);

        private float top(Drawable button) => corners(button).Min(c => c.Y);

        private float bottom(Drawable button) => corners(button).Max(c => c.Y);

        /// <summary>
        /// Drawn the right way up on screen: its own across runs left to right and its own down runs down, whatever its size.
        /// </summary>
        private static bool upright(Drawable drawable)
        {
            var m = drawable.DrawInfo.Matrix;
            return m.M11 > 0 && m.M22 > 0 && Math.Abs(m.M12) < 1e-3f * m.M11 && Math.Abs(m.M21) < 1e-3f * m.M22;
        }

        private void moveMouseTo(string description, Func<Vector2> position) => AddStep($"move the mouse {description}", () =>
            InputManager.MoveMouseTo(screen.ToScreenSpace(position())));

        /// <param name="dropdownOpen">Whether the tags and the typing pace are dropped down, which sends the buttons to the right edge.</param>
        private void enterSongSelect(bool dropdownOpen = false)
        {
            AddStep($"{(dropdownOpen ? "open" : "close")} the details", () => Game.LocalConfig.SetValue(OsuSetting.SongSelectMetadataExpanded, dropdownOpen));
            PushAndConfirm(() => new SoloSongSelect());

            moveMouseTo("to the middle of the screen", () => screen.DrawSize / 2);
            AddUntilStep("the footer buttons are there", () => Game.ChildrenOfType<FooterButtonMods>().SingleOrDefault() is { IsLoaded: true }
                                                               && Game.ChildrenOfType<FooterButtonRandom>().SingleOrDefault() is { IsLoaded: true }
                                                               && Game.ChildrenOfType<FooterButtonOptions>().SingleOrDefault() is { IsLoaded: true });
            AddWaitStep("let them come in", 10);
        }

        [Test]
        public void TestButtonsPeekOutOfTheLeftEdge()
        {
            enterSongSelect();

            AddAssert("the three buttons", () => footer.ChildrenOfType<ScreenFooterButton>().Count(), () => Is.EqualTo(3));
            AddUntilStep("mods above random above options, the spacing between them", () => top(randomButton) - bottom(modsButton) is > 6.5f and < 7.5f
                                                                                          && top(optionsButton) - bottom(randomButton) is > 6.5f and < 7.5f);
            AddUntilStep("as tall as they are wide", () => bottom(modsButton) - top(modsButton), () => Is.EqualTo(ScreenFooterButton.BUTTON_WIDTH).Within(0.5f));
            AddAssert("the column starts where the column of two, 116 each, started", () => top(modsButton), () => Is.EqualTo(screen.DrawHeight / 2 - (2 * 116 + 7) / 2f).Within(0.5f));
            AddAssert("the three take little more than those two did", () => bottom(optionsButton) - top(modsButton), () => Is.LessThan(2 * 116 + 7 + 36));
            AddAssert("no bar behind them", () => footerBackground.IsPresent, () => Is.False);
            AddUntilStep("all in, with their tops out of the left edge", () => allButtons.All(b => widthInView(b) is > 20 and < 45));
            AddAssert("their icons and text upright", () => allButtons.All(b => b.ChildrenOfType<SpriteIcon>().All(upright) && b.ChildrenOfType<SpriteText>().All(upright)));

            foreach (var (name, position) in new (string, Func<Vector2>)[]
                     {
                         ("right of mods", () => new Vector2(100, (top(modsButton) + bottom(modsButton)) / 2)),
                         ("above mods", () => new Vector2(30, top(modsButton) - 40)),
                         ("below options", () => new Vector2(30, bottom(optionsButton) + 40)),
                     })
            {
                moveMouseTo(name, position);
                AddUntilStep("all come out", () => allButtons.All(b => widthInView(b) > 60));
                AddAssert("their icons and text still upright", () => allButtons.All(b => b.ChildrenOfType<SpriteText>().All(upright)));

                moveMouseTo("away", () => screen.DrawSize / 2);
                AddUntilStep("all go back in", () => allButtons.All(b => widthInView(b) < 45));
            }

            moveMouseTo("well above them", () => new Vector2(30, top(modsButton) - 150));
            AddWaitStep("wait", 10);
            AddAssert("all stay in", () => allButtons.All(b => widthInView(b) < 45));

            moveMouseTo("near them again", () => new Vector2(100, (top(modsButton) + bottom(modsButton)) / 2));
            AddUntilStep("both come out", () => widthInView(randomButton), () => Is.GreaterThan(60));
            AddStep("move the mouse onto random", () => InputManager.MoveMouseTo(randomButton.ToScreenSpace(new Vector2(randomButton.DrawWidth / 2, 20))));
            AddWaitStep("wait", 10);
            AddAssert("it stays out", () => widthInView(randomButton), () => Is.GreaterThan(60));
        }

        /// <summary>
        /// A finger cannot come near the buttons to bring them out, so on a touch screen they are out all the time, under the panels,
        /// and as large as the rest of the height allows.
        /// </summary>
        [TestCase(1)]
        [TestCase(1.6f)]
        public void TestTheColumnIsOutUnderThePanelsOnATouchScreen(float uiScale)
        {
            AddStep($"interface scaled by {uiScale}", () => Game.LocalConfig.SetValue(OsuSetting.UIScale, uiScale));
            enterSongSelect();

            AddStep("touch", () => Game.Dependencies.Get<SessionStatics>().SetValue(Static.TouchInputActive, true));
            AddUntilStep("all out, in front", () => footerInFront() && allButtons.All(b => widthInView(b) > 60 * scaleOf(b)));
            AddUntilStep("under the panels", () => top(modsButton) - Game.ChildrenOfType<BeatmapDetailsArea>().Single().ToSpaceOfOtherDrawable(Vector2.Zero, screen).Y,
                () => Is.GreaterThan(0));
            AddAssert("on the screen", () => bottom(optionsButton), () => Is.LessThanOrEqualTo(screen.DrawHeight - OsuGame.SCREEN_EDGE_MARGIN + 0.5f));

            float size = 0;
            AddStep("open the mods", () =>
            {
                size = scaleOf(modsButton);
                modOverlay.Show();
            });
            AddWaitStep("wait", 10);
            AddAssert("mods is no larger alone", () => scaleOf(modsButton), () => Is.EqualTo(size).Within(0.001f));
            AddStep("close the mods", () => modOverlay.Hide());

            AddStep("back to the mouse", () => Game.Dependencies.Get<SessionStatics>().SetValue(Static.TouchInputActive, false));
            AddUntilStep("in, where they were", () => allButtons.All(b => widthInView(b) < 45) && Math.Abs(top(modsButton) - (screen.DrawHeight - (2 * 116 + 7)) / 2) < 0.5f);

            float scaleOf(Drawable button) => (bottom(button) - top(button)) / ScreenFooterButton.BUTTON_WIDTH;
        }

        /// <summary>
        /// While the buttons are in, they are drawn behind song select's panels (in front of the rest of it, as when out), so the
        /// details panel covers them; they come in front while out, which the mouse makes happen over the panel too.
        /// </summary>
        [Test]
        public void TestColumnSitsBehindSongSelectUntilItComesOut()
        {
            enterSongSelect();

            AddUntilStep("behind the screen while in", footerInFront, () => Is.False);
            AddAssert("drawn inside song select", () => ((OsuScreen)Game.ScreenStack.CurrentScreen).FooterButtonsBehindContent!.Children.SingleOrDefault()?.IsProxy == true);

            moveMouseTo("onto the top of mods, where the details panel covers it", () => new Vector2(15, (top(modsButton) + bottom(modsButton)) / 2));
            AddUntilStep("both come out", () => widthInView(modsButton) > 60 && widthInView(randomButton) > 60);
            AddAssert("in front while out", footerInFront);

            moveMouseTo("away", () => screen.DrawSize / 2);
            AddUntilStep("both go back in", () => widthInView(modsButton) < 45 && widthInView(randomButton) < 45);
            AddUntilStep("behind the screen again", footerInFront, () => Is.False);

            AddStep("open the mods", () => modOverlay.Show());
            AddUntilStep("in front while the overlay is open", footerInFront);
            AddStep("close the mods", () => modOverlay.Hide());
            AddUntilStep("behind once the button is back in", footerInFront, () => Is.False);

            AddStep("leave song select", () => Game.ScreenStack.CurrentScreen.Exit());
            AddUntilStep("in front on a screen that did not ask", footerInFront);
        }

        /// <summary>
        /// The dropdown with the typing pace covers the column, which then stands at the right edge at the same height.
        /// </summary>
        [Test]
        public void TestTheColumnMovesToTheRightEdgeWhileTheDropdownCoversIt()
        {
            AddStep("a map", () =>
            {
                var ruleset = Game.Realm.Run(r => r.Find<RulesetInfo>(new TypeBeatRuleset().RulesetInfo.ShortName)!.Detach());
                var working = Game.BeatmapManager.CreateNew(ruleset, API.LocalUser.Value);
                working.BeatmapInfo.Metadata.Tags = string.Join(' ', Enumerable.Range(0, 60).Select(i => $"averylongtag{i}"));
                Game.BeatmapManager.Save(working.BeatmapInfo, working.Beatmap);
            });

            enterSongSelect();

            float[] tops = [];
            AddUntilStep("in at the left edge", () => allButtons.All(b => widthInView(b) is > 20 and < 45));
            AddStep("select a mod", () =>
            {
                tops = allButtons.Select(top).ToArray();
                Game.SelectedMods.Value = new Mod[] { new TypeBeatModHardRock() };
            });

            AddStep("open the dropdown", () => Game.LocalConfig.SetValue(OsuSetting.SongSelectMetadataExpanded, true));
            AddUntilStep("they go out at the left", () => allButtons.All(b => widthInView(b) < 1));
            AddUntilStep("and come in at the right", () => allButtons.All(b => widthFromRight(b) is > 20 and < 45));
            AddAssert("at the same height", () => allButtons.Select(top).Zip(tops).All(t => Math.Abs(t.First - t.Second) < 0.5f));
            AddUntilStep("icons and text can be read", () => allButtons.All(b => b.ChildrenOfType<SpriteIcon>().All(upright) && b.ChildrenOfType<SpriteText>().All(upright)));
            AddUntilStep("the mods are left of their button", () =>
                corners(modsButton.ChildrenOfType<ModDisplay>().Single()).Max(c => c.X) < corners(modsButton).Min(c => c.X));

            moveMouseTo("near them", () => new Vector2(screen.DrawWidth - 100, (top(modsButton) + bottom(modsButton)) / 2));
            AddUntilStep("they come out", () => allButtons.All(b => widthFromRight(b) > 60));

            AddUntilStep("options can be used", () => optionsButton.Enabled.Value);
            AddStep("open the options", () => optionsButton.TriggerClick());
            AddUntilStep("the list is left of the button, on the screen", () => Game.ChildrenOfType<FooterButtonOptions.Popover>().SingleOrDefault() is { State.Value: Visibility.Visible } l
                                                                               && corners(l.ChildrenOfType<OsuScrollContainer>().Single()).Max(c => c.X) < corners(optionsButton).Min(c => c.X)
                                                                               && corners(l.ChildrenOfType<OsuScrollContainer>().Single()).Min(c => c.X) > 0);
            AddStep("close it", () => optionsButton.TriggerClick());
            moveMouseTo("away", () => screen.DrawSize / 2);

            AddStep("open the mods", () => modsButton.TriggerClick());
            AddUntilStep("the overlay is open", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddWaitStep("wait", 20);
            AddAssert("mods is still at the right edge, out", () => widthFromRight(modsButton) is > 60 and < 80);
            AddStep("scroll to the last column", () => modOverlay.ChildrenOfType<ModSelectOverlay.ColumnScrollContainer>().Single().ScrollToEnd(false));
            AddUntilStep("which it does not cover", () => modOverlay.ChildrenOfType<ModColumn>().Max(c => corners(c).Max(p => p.X)) - corners(modsButton).Min(c => c.X), () => Is.LessThanOrEqualTo(0));
            AddStep("close them", () => modOverlay.Hide());
            AddUntilStep("all in at the right", () => allButtons.All(b => widthFromRight(b) is > 20 and < 45));

            AddStep("close the dropdown", () => Game.LocalConfig.SetValue(OsuSetting.SongSelectMetadataExpanded, false));
            AddUntilStep("back at the left", () => allButtons.All(b => widthInView(b) is > 20 and < 45));

            float widthFromRight(Drawable button) => screen.DrawWidth - corners(button).Min(c => c.X);
        }

        /// <summary>
        /// Whether the buttons are drawn in front of the screen, rather than behind its content.
        /// </summary>
        private bool footerInFront() => !footer.ButtonsBehindScreen;

        [Test]
        public void TestOptionsListOpensTheEditorFromTheKeyboard()
        {
            AddStep("a map", () =>
            {
                var ruleset = Game.Realm.Run(r => r.Find<RulesetInfo>(new TypeBeatRuleset().RulesetInfo.ShortName)!.Detach());
                var working = Game.BeatmapManager.CreateNew(ruleset, API.LocalUser.Value);
                Game.BeatmapManager.Save(working.BeatmapInfo, working.Beatmap);
            });

            enterSongSelect();

            AddUntilStep("it is selected", () => Game.Beatmap.IsDefault, () => Is.False);
            AddUntilStep("options can be used", () => optionsButton.Enabled.Value);
            AddStep("press the options key", () => InputManager.Key(Key.F3));
            AddUntilStep("its list is open", () => Game.ChildrenOfType<FooterButtonOptions.Popover>().SingleOrDefault()?.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddStep("press 4, edit", () => InputManager.Key(Key.Number4));
            AddUntilStep("the editor opens", () => Game.ScreenStack.CurrentScreen is Editor);
        }

        /// <summary>
        /// A phone held sideways is no taller than this.
        /// </summary>
        [Test]
        public void TestOptionsListFitsAShortScreen()
        {
            AddStep("interface scaled up", () => Game.LocalConfig.SetValue(OsuSetting.UIScale, 1.6f));
            AddStep("a map", () =>
            {
                var ruleset = Game.Realm.Run(r => r.Find<RulesetInfo>(new TypeBeatRuleset().RulesetInfo.ShortName)!.Detach());
                var working = Game.BeatmapManager.CreateNew(ruleset, API.LocalUser.Value);
                Game.BeatmapManager.Save(working.BeatmapInfo, working.Beatmap);
            });

            enterSongSelect();

            AddUntilStep("options can be used", () => optionsButton.Enabled.Value);
            AddStep("press the options key", () => InputManager.Key(Key.F3));
            AddUntilStep("the list is on the screen", () => list() is { State.Value: Visibility.Visible } l
                                                           && top(l.ChildrenOfType<OsuScrollContainer>().Single()) > 0
                                                           && bottom(l.ChildrenOfType<OsuScrollContainer>().Single()) < screen.DrawHeight);
            // By more than rounding: a list as tall as its content is left with a sliver of its own.
            AddAssert("the rest can be scrolled to", () => list()!.ChildrenOfType<OsuScrollContainer>().Single().ScrollableExtent, () => Is.GreaterThan(1));

            FooterButtonOptions.Popover? list() => Game.ChildrenOfType<FooterButtonOptions.Popover>().SingleOrDefault();
        }

        /// <summary>
        /// The ring and the classic song select have lists of their own.
        /// </summary>
        [Test]
        public void TestTheOtherOptionsListsFitToo([Values] bool classic, [Values(1.4f, 1.6f)] float uiScale)
        {
            AddStep("interface scaled up", () =>
            {
                Game.LocalConfig.SetValue(OsuSetting.UIScale, uiScale);
                Game.LocalConfig.SetValue(OsuSetting.SongSelectRing, !classic);
                Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, classic);
            });
            // An online map has the longest list.
            AddStep("a map", () => Game.Realm.Write(r =>
            {
                var set = new BeatmapSetInfo { OnlineID = 7100, Status = BeatmapOnlineStatus.Ranked };
                set.Beatmaps.Add(new BeatmapInfo(r.Find<RulesetInfo>("typebeat")!, new BeatmapDifficulty(), new BeatmapMetadata { Title = "options", Artist = "test" })
                {
                    OnlineID = 71000,
                    Status = BeatmapOnlineStatus.Ranked,
                    BeatmapSet = set,
                });
                r.Add(set);
            }));

            PushAndConfirm(() => SongSelectChoice.Create(Game.LocalConfig));

            AddUntilStep("a map is selected", () => Game.Beatmap.IsDefault, () => Is.False);
            AddUntilStep("open the options", () =>
            {
                if (list() == null)
                    InputManager.Key(Key.F3);
                return list() != null;
            });
            AddWaitStep("let it come in", 10);
            AddUntilStep("its first button is on the screen", () => top(list()!.ChildrenOfType<OsuButton>().First()), () => Is.GreaterThan(0));
            AddStep("turn the wheel", () =>
            {
                InputManager.MoveMouseTo(list()!.ChildrenOfType<OsuButton>().ElementAt(2));
                InputManager.ScrollVerticalBy(-20);
            });
            AddUntilStep("then its last is", () => bottom(list()!.ChildrenOfType<OsuButton>().Last()), () => Is.LessThan(screen.DrawHeight));

            AddStep("close it", () => list()!.Hide());
            AddStep("leave song select", () => Game.ScreenStack.CurrentScreen.Exit());
            AddUntilStep("in the main menu", () => Game.ScreenStack.CurrentScreen is MainMenu);

            OsuPopover? list() => Game.ChildrenOfType<OsuPopover>().SingleOrDefault(p => p is HandWedgeOptions.OptionsPopover or Screens.Select.Legacy.FooterButtonOptions.Popover);
        }

        /// <summary>
        /// Nor do a column's mods all fit there.
        /// </summary>
        [Test]
        public void TestModColumnsAreDraggedOnAShortScreen()
        {
            AddStep("interface scaled up", () => Game.LocalConfig.SetValue(OsuSetting.UIScale, 1.6f));
            enterSongSelect();
            AddStep("open the mods", () => modOverlay.Show());

            OsuScrollContainer? column = null;
            // PopIn slides each column by 700 pixels. A moving target can cancel the 60-pixel drag.
            AddUntilStep("a scrollable column has finished sliding in", () =>
            {
                column = modOverlay.ChildrenOfType<ModColumn>()
                                   .Where(c => c.Active.Value && c.TopLevelContent is { Y: 0, Alpha: 1 })
                                   .SelectMany(c => c.ChildrenOfType<OsuScrollContainer>())
                                   .FirstOrDefault(s => s.ScrollableExtent > 0);
                return column != null;
            });
            AddStep("press on it", () =>
            {
                InputManager.MoveMouseTo(column!);
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep("drag it up", () => InputManager.MoveMouseTo(column!, new Vector2(0, -60)));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("the rest comes up", () => column!.Current, () => Is.GreaterThan(0));
        }

        [Test]
        public void TestSelectedModsShowUprightBesideTheModsButton()
        {
            enterSongSelect();

            float randomTop = 0;

            AddStep("select a mod", () =>
            {
                randomTop = top(randomButton);
                Game.SelectedMods.Value = new Mod[] { new TypeBeatModHardRock() };
            });
            AddWaitStep("wait", 15);
            AddAssert("random did not move", () => top(randomButton), () => Is.EqualTo(randomTop).Within(0.5f));

            AddAssert("the selected mods are upright, right of the button's top, level with it", () =>
            {
                var bar = modsButton.ChildrenOfType<ModDisplay>().Single().Parent!.Parent!;
                return upright(bar) && Math.Abs(top(bar) - top(modsButton)) < 0.5f && corners(bar).Min(c => c.X) > widthInView(modsButton);
            });
        }

        [Test]
        public void TestModsButtonStaysOutBesideTheOverlaysControls()
        {
            enterSongSelect();

            float modsTop = 0;

            AddStep("click the top of the mods button", () =>
            {
                modsTop = top(modsButton);
                InputManager.MoveMouseTo(modsButton.ToScreenSpace(new Vector2(modsButton.DrawWidth / 2, 10)));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the mod overlay opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));

            moveMouseTo("away", () => screen.DrawSize / 2);
            AddUntilStep("the bar is shown", () => footerBackground.IsPresent && footerBackground.Alpha == 1);
            AddUntilStep("mods stays out", () => widthInView(modsButton), () => Is.GreaterThan(60));
            AddAssert("where it was", () => top(modsButton), () => Is.EqualTo(modsTop).Within(0.5f));
            AddUntilStep("the overlay's first button is right of it", () =>
            {
                var first = footer.ChildrenOfType<DeselectAllModsButton>().Single();
                return corners(first).Min(c => c.X) - widthInView(modsButton);
            }, () => Is.GreaterThan(0));

            AddStep("press the mods key", () => InputManager.Key(Key.F1));
            AddUntilStep("the mod overlay closes", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the bar is gone", () => footerBackground.IsPresent, () => Is.False);
            AddUntilStep("all are in again", () => allButtons.All(b => widthInView(b) is > 20 and < 45));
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
            // Not Local, which the leaderboard shows from the start.
            AddStep("click Global", () => click(scopeItems()[(int)BeatmapLeaderboardScope.Global]));
            AddUntilStep("the leaderboard shows Global", () => leaderboard.Scope.Value, () => Is.EqualTo(BeatmapLeaderboardScope.Global));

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

        /// <summary>
        /// On a phone, or with a large interface, the song info takes all of the height above the cards. The details are reached by
        /// scrolling both. Where there is height for them, only the details scroll.
        /// </summary>
        [TestCase(1)]
        [TestCase(1.6f)]
        public void TestTheDetailsCanBeReachedUnderTheSongInfo(float uiScale)
        {
            float infoTop = 0;
            float infoBottom = 0;

            AddStep($"interface scaled by {uiScale}", () => Game.LocalConfig.SetValue(OsuSetting.UIScale, uiScale));
            PushAndConfirm(() => new SoloSongSelect());
            AddUntilStep("the panels came in", () => songInfo.X == 0 && songInfo.Alpha == 1 && details.X == 0 && details.Alpha == 1 && details.ContentHeight > 50);
            AddWaitStep("let them settle", 10);

            AddStep("turn the wheel over the song info", () =>
            {
                infoTop = top(songInfo);
                infoBottom = bottom(songInfo);
                InputManager.MoveMouseTo(songInfo);
                InputManager.ScrollVerticalBy(-20);
            });

            if (uiScale == 1)
            {
                AddWaitStep("wait", 10);
                AddAssert("it stays where it is", () => top(songInfo), () => Is.EqualTo(infoTop).Within(0.5f));
                AddAssert("all of the details fit or scroll under it", () => details.DrawHeight, () => Is.GreaterThan(Math.Min(80, details.ContentHeight) - 1));
                return;
            }

            AddUntilStep("the last of the details comes up", () => bottom(details.ChildrenOfType<BeatmapMetadataWedge>().Single()), () => Is.LessThan(infoBottom + 10));
            AddAssert("none of them is cut off", () => details.DrawHeight, () => Is.EqualTo(details.ContentHeight).Within(1));

            AddStep("turn it back over the details", () =>
            {
                InputManager.MoveMouseTo(details);
                InputManager.ScrollVerticalBy(20);
            });
            AddUntilStep("the song info is back", () => top(songInfo), () => Is.EqualTo(infoTop).Within(0.5f));
        }

        private BeatmapTitleWedge songInfo => Game.ChildrenOfType<BeatmapTitleWedge>().Single();

        private BeatmapDetailsArea details => Game.ChildrenOfType<BeatmapDetailsArea>().Single();

        /// <summary>
        /// Drawn larger, as it is on a phone, the bar's own buttons reach into the header.
        /// </summary>
        [TestCase(1)]
        [TestCase(1.6f)]
        public void TestTheEyeIsBetweenTheHeadingAndTheBarsButtons(float uiScale)
        {
            AddStep($"interface scaled by {uiScale}", () => Game.LocalConfig.SetValue(OsuSetting.UIScale, uiScale));
            PushAndConfirm(() => new SoloSongSelect());

            AddUntilStep("the header is on the bar", () => barHeader?.IsLoaded == true);
            AddUntilStep("the eye is left of the buttons", () => eye.ScreenSpaceDrawQuad.TopRight.X <= Game.Toolbar.ChildrenOfType<ToolbarMusicButton>().Single().ScreenSpaceDrawQuad.TopLeft.X + 0.5f);
            AddAssert("and right of the heading", () => eye.ChildrenOfType<SpriteIcon>().Single().ScreenSpaceDrawQuad.TopLeft.X > barHeadings().Single().ScreenSpaceDrawQuad.TopRight.X);
            AddUntilStep("the heading is not over the scope", () => !barHeadings().Single().IsPresent
                                                                 || barHeader!.ChildrenOfType<BeatmapRankingArea.ScopeDropdown.TextHeader>().Single().ScreenSpaceDrawQuad.TopRight.X <= barHeadings().Single().ScreenSpaceDrawQuad.TopLeft.X);

            if (uiScale == 1)
                AddAssert("and it is there", () => barHeadings().Single().IsPresent);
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
