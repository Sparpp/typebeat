// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Settings.Sections;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK.Input;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The experimental classic song select (<see cref="SongSelectChoice"/>): the song select from before the rework, with its list of
    /// panels and its own footer, back button included, which the overlays it opens use.
    /// </summary>
    public partial class TestSceneClassicSongSelect : OsuGameTestScene
    {
        private Classic.ScreenFooter classicFooter => Game.ChildrenOfType<Classic.ScreenFooter>().Single();

        private ScreenFooter footer => Game.ChildrenOfType<ScreenFooter>().Single();

        private ModSelectOverlay modOverlay => Game.ChildrenOfType<ModSelectOverlay>().Single();

        [Test]
        public void TestTheSettingChoosesTheSongSelect()
        {
            AddStep("turn it on", () => Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, true));
            AddAssert("the classic one is made", () => SongSelectChoice.Create(Game.LocalConfig), () => Is.InstanceOf<Classic.SoloSongSelect>());
            AddStep("turn it off", () => Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, false));
            AddAssert("the current one is made", () => SongSelectChoice.Create(Game.LocalConfig), () => Is.InstanceOf<SoloSongSelect>());
        }

        [Test]
        public void TestTurningItOnOrOffSwapsAnOpenSongSelect()
        {
            addMapsets();
            AddStep("classic off", () => Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, false));
            PushAndConfirm(() => SongSelectChoice.Create(Game.LocalConfig));

            AddStep("turn classic on", () => Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, true));
            AddUntilStep("the classic one is open in its place", () => Game.ScreenStack.CurrentScreen, () => Is.InstanceOf<Classic.SoloSongSelect>());
            AddUntilStep("with its list", () => Game.ChildrenOfType<Classic.PanelBeatmapSet>().Any());
            AddAssert("over the main menu, as from it", () => Game.ScreenStack.CurrentScreen.GetParentScreen(), () => Is.InstanceOf<MainMenu>());

            AddStep("turn classic off", () => Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, false));
            AddUntilStep("the current one is open again", () => Game.ScreenStack.CurrentScreen, () => Is.InstanceOf<SoloSongSelect>());
            AddUntilStep("with its cards", () => Game.ChildrenOfType<HandCard>().Any(c => c.IsPresent));
        }

        [Test]
        public void TestTurningTheRingOnOrOffSwapsAnOpenSongSelect()
        {
            Screens.Select.SongSelect current() => (Screens.Select.SongSelect)Game.ScreenStack.CurrentScreen;

            addMapsets();
            setRing(false);
            PushAndConfirm(() => SongSelectChoice.Create(Game.LocalConfig));
            AddAssert("its cards are in a row", () => !current().Ring);

            setRing(true);
            AddUntilStep("one with its cards in a ring is open in its place", () => Game.ScreenStack.CurrentScreen is SoloSongSelect { Ring: true });
            AddUntilStep("with its cards", () => current().ChildrenOfType<HandCard>().Any(h => h.IsPresent));
            AddAssert("over the main menu, as from it", () => Game.ScreenStack.CurrentScreen.GetParentScreen(), () => Is.InstanceOf<MainMenu>());

            setRing(false);
            AddUntilStep("the row is open again", () => Game.ScreenStack.CurrentScreen is SoloSongSelect { Ring: false });
            AddUntilStep("with its cards", () => current().ChildrenOfType<HandCard>().Any(h => h.IsPresent));
        }

        private void setRing(bool ring) => AddStep($"ring {(ring ? "on" : "off")}", () => Game.LocalConfig.SetValue(OsuSetting.SongSelectRing, ring));

        [Test]
        public void TestBothAreInTheSettings()
        {
            AddUntilStep("open the settings", () =>
            {
                var settings = Game.ChildrenOfType<SettingsOverlay>().SingleOrDefault();
                settings?.Show();
                return settings != null;
            });
            AddUntilStep("the classic song select can be turned on there",
                () => Game.ChildrenOfType<FormCheckBox>().Any(c => c.Caption.ToString() == SongSelectExperimentalSettings.CLASSIC_CAPTION));
            AddUntilStep("and the ring",
                () => Game.ChildrenOfType<FormCheckBox>().Any(c => c.Caption.ToString() == SongSelectExperimentalSettings.RING_CAPTION));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void TestEachSongSelect(bool classic, bool ring)
        {
            addMapsets();
            setRing(ring);
            AddStep($"classic {(classic ? "on" : "off")}", () => Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, classic));

            PushAndConfirm(() => SongSelectChoice.Create(Game.LocalConfig));

            if (classic)
            {
                // The classic song select, whatever the ring is set to: nothing of the carousel's in it.
                AddUntilStep("its list of panels", () => Game.ChildrenOfType<Classic.PanelBeatmapSet>().Any());
                AddAssert("no cards, wedges, sleeves or difficulty tops", () => !Game.ChildrenOfType<HandCard>().Any() && !Game.ChildrenOfType<HandWedge>().Any()
                                                                               && !Game.ChildrenOfType<HandDifficultyTab>().Any());
                AddUntilStep("the classic footer, with its options", () => classicFooter.ChildrenOfType<Classic.FooterButtonOptions>().SingleOrDefault() is { IsPresent: true });
            }
            else if (!ring)
            {
                AddUntilStep("the cards", () => Game.ChildrenOfType<HandCard>().Any(c => c.IsPresent));
                AddAssert("no wedges or difficulty tops", () => !Game.ChildrenOfType<HandWedge>().Any() && !Game.ChildrenOfType<HandDifficultyTab>().Any());
                AddUntilStep("the footer's mods, random and options", () => footer.ChildrenOfType<ScreenFooterButton>()
                                                                                     .Where(b => b is FooterButtonMods or FooterButtonRandom or FooterButtonOptions)
                                                                                     .Count(b => b.IsPresent), () => Is.EqualTo(3));
            }
            else
            {
                AddUntilStep("the cards", () => Game.ChildrenOfType<HandCard>().Any(c => c.IsPresent));
                AddUntilStep("the four wedges", () => Game.ChildrenOfType<HandWedge>().Count(w => w.Shown), () => Is.EqualTo(4));
                AddAssert("in place of the footer's mods and random", () => footerButtonsHidden());
                AddUntilStep("the difficulty tops behind", () => Game.ChildrenOfType<HandDifficultyTab>().Any(t => t.IsPresent));
            }
        }

        private bool footerButtonsHidden()
            => footer.ChildrenOfType<FooterButtonMods>().Concat<Drawable>(footer.ChildrenOfType<FooterButtonRandom>()).All(b => b.Alpha == 0);

        private void addMapsets() => AddStep("add mapsets", () => Game.Realm.Write(r =>
        {
            var ruleset = r.Find<RulesetInfo>("typebeat")!;

            for (int m = 0; m < 6; m++)
            {
                var set = new BeatmapSetInfo();

                for (int i = 0; i < 2; i++)
                    set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"each {m}", Artist = "test" }) { DifficultyName = $"{i}", BeatmapSet = set });

                r.Add(set);
            }
        }));

        [Test]
        public void TestTheClassicSongSelectWithItsFooter()
        {
            AddStep("add mapsets", () => Game.Realm.Write(r =>
            {
                var ruleset = r.Find<RulesetInfo>("typebeat")!;

                for (int m = 0; m < 6; m++)
                {
                    var set = new BeatmapSetInfo();

                    for (int i = 0; i < 2; i++)
                        set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"classic {m}", Artist = "test" }) { DifficultyName = $"{i}", BeatmapSet = set });

                    r.Add(set);
                }
            }));

            // Chosen, or the game would swap it for the current one.
            AddStep("classic on", () => Game.LocalConfig.SetValue(OsuSetting.ClassicSongSelect, true));
            PushAndConfirm(() => new Classic.SoloSongSelect());

            AddUntilStep("its list of panels", () => Game.ChildrenOfType<Classic.PanelBeatmapSet>().Any());
            AddAssert("and no hand of cards", () => !Game.ChildrenOfType<HandCard>().Any());
            AddUntilStep("the rows packed one under the other, the selected map's mapset row on screen", () =>
            {
                var rows = Game.ChildrenOfType<Classic.Panel>().Where(p => p.IsPresent).OrderBy(p => p.ScreenSpaceDrawQuad.TopLeft.Y).ToArray();
                int selected = Array.FindIndex(rows, p => p is Classic.PanelBeatmap && p.Selected.Value);
                var header = selected > 0 ? rows.Take(selected).LastOrDefault(p => p is Classic.PanelBeatmapSet) : null;

                return header != null && header.ScreenSpaceDrawQuad.TopLeft.Y >= Game.ScreenSpaceDrawQuad.TopLeft.Y
                       && rows.Zip(rows.Skip(1)).All(pair => pair.Second.ScreenSpaceDrawQuad.TopLeft.Y - pair.First.ScreenSpaceDrawQuad.BottomLeft.Y < 20);
            });
            AddUntilStep("the classic footer is up, with its back button and buttons", () => classicFooter.State.Value == Visibility.Visible && classicFooter.BackButton.IsPresent
                                                                                          && classicFooter.ChildrenOfType<Classic.FooterButtonMods>().SingleOrDefault() is { IsLoaded: true });
            AddAssert("the game's footer is not", () => footer.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the logo sits in the footer's corner, to start the map", () =>
            {
                var logo = Game.ChildrenOfType<OsuLogo>().Single().ScreenSpaceDrawQuad.Centre;
                var corner = classicFooter.ScreenSpaceDrawQuad.BottomRight;
                return logo.X > corner.X - 150 && logo.Y > corner.Y - 100;
            });

            AddStep("click mods", () =>
            {
                InputManager.MoveMouseTo(classicFooter.ChildrenOfType<Classic.FooterButtonMods>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the mod selection opens", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddAssert("on the classic footer", () => classicFooter.ActiveOverlay == modOverlay && footer.ActiveOverlay == null);
            AddAssert("sheared, as it was", () => modOverlay.StraightEdges, () => Is.False);
            AddAssert("the game's footer stays down", () => footer.State.Value, () => Is.EqualTo(Visibility.Hidden));

            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("the mod selection closes", () => modOverlay.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddAssert("song select stays", () => Game.ScreenStack.CurrentScreen, () => Is.InstanceOf<Classic.SoloSongSelect>());

            AddStep("click the back button", () =>
            {
                InputManager.MoveMouseTo(classicFooter.BackButton);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("song select is left", () => Game.ScreenStack.CurrentScreen is not Classic.SoloSongSelect);
            AddUntilStep("and the classic footer goes", () => classicFooter.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the logo is back behind the overlays", () => Game.ChildrenOfType<OsuLogo>().Single().Parent!.Depth, () => Is.EqualTo(0));
            AddUntilStep("the footer is gone", () => classicFooter.IsPresent, () => Is.False);
        }
    }
}
