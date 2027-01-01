// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The main menu's buttons are a row below the lyrics, in two steps: play leads to solo and multi, the latter straight into
    /// the lounge. In between, the lyrics of the song that is playing are typed out.
    /// </summary>
    public partial class TestSceneMainMenuTiles : OsuManualInputManagerTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        private Container screen = null!;
        private ButtonSystem buttons = null!;
        private OsuLogo logo = null!;
        private int soloCount;
        private int multiplayerCount;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("create buttons", () =>
            {
                soloCount = multiplayerCount = 0;

                Child = screen = new Container
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(1366, 768),
                    Children = new Drawable[]
                    {
                        buttons = new ButtonSystem
                        {
                            OnSolo = () => soloCount++,
                            OnMultiplayer = () => multiplayerCount++,
                        },
                        logo = new OsuLogo
                        {
                            RelativePositionAxes = Axes.Both,
                            Position = new Vector2(0.5f)
                        }
                    }
                };

                buttons.SetOsuLogo(logo);
            });
        }

        [Test]
        public void TestMultiShortcutOpensMultiplayer()
        {
            AddStep("wake the menu", () => InputManager.Key(Key.P));
            AddAssert("at the top level", () => buttons.State == ButtonSystemState.TopLevel);
            AddStep("press M for play", () => InputManager.Key(Key.M));
            AddAssert("in the play submenu", () => buttons.State == ButtonSystemState.Play);
            AddAssert("which holds only back, solo and multi", () => inRow().Length, () => Is.EqualTo(3));
            AddStep("press M for multi", () => InputManager.Key(Key.M));
            AddAssert("multiplayer opened once", () => multiplayerCount == 1 && soloCount == 0);
        }

        [Test]
        public void TestMovingTheMouseWakesTheMenu()
        {
            AddAssert("no buttons", () => inRow(), () => Is.Empty);
            AddStep("move the mouse", () => InputManager.MoveMouseTo(screen, new Vector2(-300, -200)));
            AddStep("and again", () => InputManager.MoveMouseTo(screen, new Vector2(-310, -200)));
            AddAssert("at the top level", () => buttons.State == ButtonSystemState.TopLevel);
        }

        [Test]
        public void TestTheLogoIsNotAButton()
        {
            AddStep("bring out the buttons", () => buttons.State = ButtonSystemState.TopLevel);
            AddStep("click the logo", () =>
            {
                InputManager.MoveMouseTo(logo);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("nothing happened", () => buttons.State == ButtonSystemState.TopLevel);
            AddAssert("nor does it light up", () => !logo.IsHovered);
        }

        [Test]
        public void TestTheLogoComesAndGoesWithTheButtons()
        {
            float place = 0;

            AddUntilStep("logo in place", () => logo.Scale.X < 1 && !buttons.Transforms.Any());
            AddStep("note the place", () => place = logo.Y);

            AddStep("arrive with the logo away", () =>
            {
                buttons.SetOsuLogo(null);

                logo.FinishTransforms();
                logo.Hide();
                logo.Position = new Vector2(0.5f);
                logo.Scale = Vector2.One;
                logo.Wordmark = false;
                logo.FinishTransitions();

                buttons.SetOsuLogo(logo);

                Assert.That(logo.Y, Is.EqualTo(place - MainMenuTile.RISE / 768).Within(0.0001f));
                Assert.That(logo.Scale.X, Is.LessThan(1));
                Assert.That(logo.LogoElements.Alpha, Is.Zero);
            });
            AddUntilStep("down in its place", () => logo.Y, () => Is.EqualTo(place).Within(0.0001f));
            AddStep("close the game", () => buttons.State = ButtonSystemState.Exit);
            AddUntilStep("up again", () => logo.Y, () => Is.EqualTo(place - MainMenuTile.RISE / 768).Within(0.0001f));
        }

        [Test]
        public void TestThroughTheRowsAndBack()
        {
            AddStep("bring out the buttons", () => buttons.State = ButtonSystemState.TopLevel);
            clickTile(Key.L);
            AddAssert("in the play submenu", () => buttons.State == ButtonSystemState.Play);
            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddAssert("back at the top level", () => buttons.State == ButtonSystemState.TopLevel);
            AddStep("press escape again", () => InputManager.Key(Key.Escape));
            AddAssert("still there", () => buttons.State == ButtonSystemState.TopLevel);
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddAssert("in the play submenu", () => buttons.State == ButtonSystemState.Play);
            clickTile(Key.P);
            AddAssert("solo opened once", () => soloCount == 1 && multiplayerCount == 0);
        }

        [Test]
        public void TestLyricsAreTypedAsTheyAreSung()
        {
            AddStep("play a song", () =>
            {
                Beatmap.Value = CreateWorkingBeatmap(MenuLyricsTest.Map(
                    new[] { word("paper", 10000, 10500), word("boats", 11000, 11500) },
                    new[] { word("sail", 12000, 12500) }));
                MusicController.Play();
                MusicController.CurrentTrack.Stop();
            });

            typedAt(9000, string.Empty);
            typedAt(10900, "paper ");
            typedAt(11900, "paper boats");
            typedAt(12900, "sail");
            typedAt(20000, string.Empty);
            typedAt(10900, "paper ");

            AddStep("play a song without lyrics", () => Beatmap.Value = CreateWorkingBeatmap(new Beatmap()));
            AddUntilStep("nothing left", () => buttons.ChildrenOfType<MenuLyrics>().Single().TypedText, () => Is.Empty);

            static TimedUnit word(string text, double start, double end) => new TimedUnit { Text = text, StartTime = start, EndTime = end };

            void typedAt(double time, string text)
            {
                AddStep($"seek to {time}", () => MusicController.CurrentTrack.Seek(time));
                AddUntilStep($"typed \"{text}\"", () => buttons.ChildrenOfType<MenuLyrics>().Single().TypedText, () => Is.EqualTo(text));
            }
        }

        [Test]
        public void TestLyricsAreInTheMapsFont()
        {
            AddStep("let maps choose their font", () => mapFonts(true));

            play("a song without a font of its own", null);
            AddUntilStep("typed", () => lyrics().TypedText, () => Is.EqualTo("paper"));
            AddAssert("in the game's own font", () => lyrics().FontFamily, () => Is.Null);

            play("a song with its own font", LyricFontManager.OPEN_DYSLEXIC);
            AddUntilStep("in the map's font", () => lyrics().FontFamily, () => Is.EqualTo(LyricFontManager.OPEN_DYSLEXIC));
            AddUntilStep("typed", () => lyrics().TypedText, () => Is.EqualTo("paper"));
            AddUntilStep("the backing vocal popped up", () => lyrics().ShownBacking, () => Is.EqualTo(new[] { "ooh" }));
            AddAssert("its letters and backing vocal are in it", () => lyrics().ChildrenOfType<OsuSpriteText>().Where(t => t.Text.ToString().Length > 0).Select(t => t.Font.Family),
                () => Is.Not.Empty.And.All.EqualTo(LyricFontManager.OPEN_DYSLEXIC));

            AddStep("keep maps from choosing their font", () => mapFonts(false));
            play("it again", LyricFontManager.OPEN_DYSLEXIC);
            AddUntilStep("in the game's own font", () => lyrics().FontFamily, () => Is.Null);
            AddUntilStep("typed", () => lyrics().TypedText, () => Is.EqualTo("paper"));

            AddStep("let maps choose their font again", () => mapFonts(true));

            MenuLyrics lyrics() => buttons.ChildrenOfType<MenuLyrics>().Single();

            void mapFonts(bool on) => ((TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!).SetValue(TypeBeatRulesetSetting.UseMapFonts, on);

            void play(string which, string? font)
            {
                AddStep($"play {which}", () =>
                {
                    var map = MenuLyricsTest.WithBacking(MenuLyricsTest.Map(new[] { new TimedUnit { Text = "paper", StartTime = 10000, EndTime = 10500 } }),
                        0, new BackingVocal("ooh", 10200, 10600));

                    if (font != null)
                        map.BeatmapInfo.Metadata.LyricFont = font;

                    Beatmap.Value = CreateWorkingBeatmap(map);
                    MusicController.Play();
                    MusicController.CurrentTrack.Stop();
                    MusicController.CurrentTrack.Seek(10900);
                });
            }
        }

        [Test]
        public void TestTheSpectrumIsThereWithoutLyrics()
        {
            AddStep("play a song", () =>
            {
                Beatmap.Value = CreateWorkingBeatmap(MenuLyricsTest.Map(
                    new[] { word("paper", 10000, 10500) },
                    new[] { word("boats", 14000, 14500) },
                    new[] { word("sail", 30000, 30500) }));
                MusicController.Play();
                MusicController.CurrentTrack.Stop();
            });

            spectrumAt(5000, true);
            spectrumAt(9900, false);
            spectrumAt(10200, false);
            spectrumAt(13000, false);
            spectrumAt(16000, false);
            spectrumAt(20000, true);
            spectrumAt(30200, false);
            spectrumAt(40000, true);
            spectrumAt(30200, false);

            AddStep("play a song without lyrics", () => Beatmap.Value = CreateWorkingBeatmap(new Beatmap()));
            AddUntilStep("spectrum shown", () => buttons.ChildrenOfType<MenuSpectrum>().Single().Alpha, () => Is.EqualTo(1));

            static TimedUnit word(string text, double start, double end) => new TimedUnit { Text = text, StartTime = start, EndTime = end };

            void spectrumAt(double time, bool shown)
            {
                AddStep($"seek to {time}", () => MusicController.CurrentTrack.Seek(time));
                AddWaitStep("wait", 5);
                AddUntilStep(shown ? "spectrum shown" : "no spectrum", () => buttons.ChildrenOfType<MenuSpectrum>().Single().Alpha, () => Is.EqualTo(shown ? 1 : 0));
            }
        }

        [Test]
        public void TestFreestyleCharactersChangeUntilTheyAreTyped()
        {
            char? letter = null;
            float place = 0;

            AddStep("play a song", () =>
            {
                Beatmap.Value = CreateWorkingBeatmap(MenuLyricsTest.Map(new[]
                {
                    new TimedUnit { Text = "la", StartTime = 10000, EndTime = 10500 },
                    new TimedUnit { Text = "&&", StartTime = 11000, EndTime = 11500 },
                    new TimedUnit { Text = "la", StartTime = 12000, EndTime = 12500 },
                }));
                MusicController.Play();
                MusicController.CurrentTrack.Stop();
            });

            AddStep("seek to the first word", () => MusicController.CurrentTrack.Seek(10900));
            AddUntilStep("two freestyle characters", () => characters().Length, () => Is.EqualTo(2));
            AddUntilStep("with a letter", () => (letter = characters()[0].Letter) != null);
            AddStep("note the place", () => place = characters()[0].X);
            AddUntilStep("which changes", () => characters()[0].Letter, () => Is.Not.EqualTo(letter));

            AddStep("seek past them", () => MusicController.CurrentTrack.Seek(11900));
            AddUntilStep("typed", () => characters().All(c => c.Typed && c.Letter is char l && char.IsAsciiLetterLower(l)));
            AddStep("note the letter", () => letter = characters()[0].Letter);
            AddRepeatStep("which stays", () => Assert.That((characters()[0].Letter, characters()[0].X), Is.EqualTo((letter, place))), 20);

            MenuFreestyleCharacter[] characters() => buttons.ChildrenOfType<MenuFreestyleCharacter>().ToArray();
        }

        [Test]
        public void TestLyricsAreFromTheHighestDifficulty()
        {
            Guid easy = default;
            Guid hard = default;

            AddStep("save a set of two difficulties", () =>
            {
                var ruleset = Realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());

                var first = beatmaps.CreateNew(ruleset, api.LocalUser.Value);
                easy = save(first, "easy");
                hard = save(beatmaps.CreateNewDifficulty(first.BeatmapSetInfo, first, ruleset), "hard");
            });

            play("the lower one", () => easy, 2, 5);
            AddUntilStep("lyrics of the higher one", () => buttons.ChildrenOfType<MenuLyrics>().Single().TypedText, () => Is.EqualTo("hard"));

            play("the higher one", () => hard, 2, 5);
            AddUntilStep("the same lyrics", () => buttons.ChildrenOfType<MenuLyrics>().Single().TypedText, () => Is.EqualTo("hard"));

            play("the other, now lower", () => hard, 5, 2);
            AddUntilStep("lyrics of the first", () => buttons.ChildrenOfType<MenuLyrics>().Single().TypedText, () => Is.EqualTo("easy"));

            Guid save(WorkingBeatmap working, string lyrics)
            {
                var content = MenuLyricsTest.Map(new[] { new TimedUnit { Text = lyrics, StartTime = 2000, EndTime = 6000 } });

                content.BeatmapInfo = working.BeatmapInfo;
                beatmaps.Save(working.BeatmapInfo, content);
                return working.BeatmapInfo.ID;
            }

            void play(string which, Func<Guid> id, double easyStars, double hardStars)
            {
                AddStep($"play {which}", () =>
                {
                    Realm.Write(r =>
                    {
                        r.Find<BeatmapInfo>(easy)!.StarRating = easyStars;
                        r.Find<BeatmapInfo>(hard)!.StarRating = hardStars;
                    });

                    Beatmap.SetDefault();
                    Beatmap.Value = beatmaps.GetWorkingBeatmap(Realm.Run(r => r.Find<BeatmapInfo>(id())!.Detach()));
                    MusicController.Play();
                    MusicController.CurrentTrack.Stop();
                    MusicController.CurrentTrack.Seek(4000);
                });
            }
        }

        [Test]
        public void TestBackingVocalsAreAsFarApartAsInAPlay()
        {
            playBacking(new BackingVocal("ooh", 10000, 10500, 0.4), new BackingVocal("ah", 10000, 10500, 0.55));

            AddAssert("as far apart for their size", () => (words()[1].X - words()[0].X) / (words()[0].Font.Size * words()[0].Scale.X),
                () => Is.EqualTo(0.15f * LyricLineDisplay.DESIGN_WIDTH / (TypeBeatStyle.LYRIC_FONT_SIZE * LyricLineDisplay.BACKING_FONT_RATIO)).Within(1).Percent);
        }

        [Test]
        public void TestBackingVocalsStayOnTheScreen()
        {
            playBacking(new BackingVocal("ooh", 10000, 10500, 0.05), new BackingVocal("ah", 10000, 10500, 0.95));

            AddAssert("on it", () => words().All(w => buttons.ScreenSpaceDrawQuad.AABBFloat.Contains(w.ScreenSpaceDrawQuad.Centre)));
        }

        private OsuSpriteText[] words() => buttons.ChildrenOfType<MenuLyrics>().Single().ChildrenOfType<OsuSpriteText>().Where(t => t.Text == "ooh" || t.Text == "ah").ToArray();

        private void playBacking(params BackingVocal[] words)
        {
            AddStep("play a song", () =>
            {
                Beatmap.Value = CreateWorkingBeatmap(MenuLyricsTest.WithBacking(MenuLyricsTest.Map(new[] { new TimedUnit { Text = "paper", StartTime = 10000, EndTime = 10500 } }), 0, words));
                MusicController.Play();
                MusicController.CurrentTrack.Stop();
                MusicController.CurrentTrack.Seek(11000);
            });
            AddUntilStep("they popped up", () => buttons.ChildrenOfType<MenuLyrics>().Single().ShownBacking.Count(), () => Is.EqualTo(words.Length));
        }

        [Test]
        public void TestBackingVocalsPopUpAsTheyAreSung()
        {
            AddStep("play a song", () =>
            {
                Beatmap.Value = CreateWorkingBeatmap(MenuLyricsTest.WithBacking(MenuLyricsTest.Map(
                    new[] { new TimedUnit { Text = "paper", StartTime = 10000, EndTime = 10500 } },
                    new[] { new TimedUnit { Text = "sail", StartTime = 14000, EndTime = 14500 } }), 0, new BackingVocal("ooh", 11000, 11500), new BackingVocal("ah", 12000, 12500)));
                MusicController.Play();
                MusicController.CurrentTrack.Stop();
            });

            shownAt(10900);
            shownAt(11900, "ooh");
            shownAt(13900, "ooh", "ah");
            shownAt(14400);
            shownAt(11900, "ooh");

            void shownAt(double time, params string[] words)
            {
                AddStep($"seek to {time}", () => MusicController.CurrentTrack.Seek(time));
                AddUntilStep($"{words.Length} shown", () => buttons.ChildrenOfType<MenuLyrics>().Single().ShownBacking, () => Is.EqualTo(words));
            }
        }

        [TestCase(1366, 768)]
        [TestCase(854, 480)]
        [TestCase(1024, 768)]
        [TestCase(1707, 960)]
        public void TestNothingOverlaps(float width, float height)
        {
            AddStep("set the size", () => screen.Size = new Vector2(width, height));

            foreach (var state in new[] { ButtonSystemState.TopLevel, ButtonSystemState.Play })
            {
                AddStep($"bring out {state}", () => buttons.State = state);
                AddUntilStep("logo in place", () => !logo.Transforms.Any(t => t.TargetMember is nameof(Position) or nameof(Scale)));
                AddUntilStep("all out", () => inRow().Length > 0 && inRow().All(t => t.Y == 0 && t.Alpha == 1));

                AddAssert("lyrics below the logo", () => lyricsBounds().Top - screen.ToLocalSpace(logo.ScreenSpaceDrawQuad).AABBFloat.Bottom, () => Is.GreaterThanOrEqualTo(0));

                AddAssert("buttons below the lyrics, lifted or not", () =>
                {
                    float highest = inRow().Min(t => screen.ToLocalSpace(t.ScreenSpaceDrawQuad).AABBFloat.Top);
                    return highest - MainMenuTile.HOVER_LIFT * buttons.ChildrenOfType<MainMenuTileRow>().Single().Scale.Y - lyricsBounds().Bottom;
                }, () => Is.GreaterThanOrEqualTo(0));

                AddAssert("lyrics within the sides", () => lyricsBounds().Left >= 0 && lyricsBounds().Right <= width);

                AddAssert("within the sides", () => inRow().All(c =>
                {
                    var bounds = screen.ToLocalSpace(c.ScreenSpaceDrawQuad).AABBFloat;
                    return bounds.Left >= 0 && bounds.Right <= width;
                }));
            }
        }

        /// <summary>
        /// The space of the lyrics, and of the spectrum which takes their place.
        /// </summary>
        private RectangleF lyricsBounds() => RectangleF.Union(
            screen.ToLocalSpace(buttons.ChildrenOfType<MenuLyrics>().Single().ScreenSpaceDrawQuad).AABBFloat,
            screen.ToLocalSpace(buttons.ChildrenOfType<MenuSpectrum>().Single().ScreenSpaceDrawQuad).AABBFloat);

        private MainMenuTile[] inRow() => buttons.ChildrenOfType<MainMenuTile>().Where(t => t.InRow).ToArray();

        private void clickTile(Key key)
        {
            AddUntilStep("wait for the buttons", () => inRow().All(t => t.Y == 0 && t.Alpha == 1));
            AddStep($"click the button for {key}", () =>
            {
                InputManager.MoveMouseTo(inRow().Single(t => t.TriggerKeys.Contains(key)));
                InputManager.Click(MouseButton.Left);
            });
        }
    }
}
