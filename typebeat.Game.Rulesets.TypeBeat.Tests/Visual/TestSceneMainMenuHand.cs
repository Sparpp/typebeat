// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The main menu's buttons are a hand of cards below the logo, in two steps: play leads to solo and multi, the latter straight into
    /// the lounge. In between, the lyrics of the song that is playing are typed out.
    /// </summary>
    public partial class TestSceneMainMenuHand : OsuManualInputManagerTestScene
    {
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
            AddAssert("which holds only back, solo and multi", () => inHand().Length, () => Is.EqualTo(3));
            AddStep("press M for multi", () => InputManager.Key(Key.M));
            AddAssert("multiplayer opened once", () => multiplayerCount == 1 && soloCount == 0);
        }

        [Test]
        public void TestMovingTheMouseWakesTheMenu()
        {
            AddAssert("no cards", () => inHand(), () => Is.Empty);
            AddStep("move the mouse", () => InputManager.MoveMouseTo(screen, new Vector2(-300, -200)));
            AddStep("and again", () => InputManager.MoveMouseTo(screen, new Vector2(-310, -200)));
            AddAssert("at the top level", () => buttons.State == ButtonSystemState.TopLevel);
        }

        [Test]
        public void TestTheLogoIsNotAButton()
        {
            AddStep("deal the cards", () => buttons.State = ButtonSystemState.TopLevel);
            AddStep("click the logo", () =>
            {
                InputManager.MoveMouseTo(logo);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("nothing happened", () => buttons.State == ButtonSystemState.TopLevel);
            AddAssert("nor does it light up", () => !logo.IsHovered);
        }

        [Test]
        public void TestThroughTheHandAndBack()
        {
            AddStep("deal the cards", () => buttons.State = ButtonSystemState.TopLevel);
            clickCard(Key.L);
            AddAssert("in the play submenu", () => buttons.State == ButtonSystemState.Play);
            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddAssert("back at the top level", () => buttons.State == ButtonSystemState.TopLevel);
            AddStep("press escape again", () => InputManager.Key(Key.Escape));
            AddAssert("still there", () => buttons.State == ButtonSystemState.TopLevel);
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddAssert("in the play submenu", () => buttons.State == ButtonSystemState.Play);
            clickCard(Key.P);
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
                AddStep($"deal for {state}", () => buttons.State = state);
                AddUntilStep("logo in place", () => !logo.Transforms.Any(t => t.TargetMember is nameof(Position) or nameof(Scale)));
                AddUntilStep("all dealt", () => inHand().Length > 0 && inHand().All(c => c.Position == c.HandPosition));

                AddAssert("lyrics below the logo", () => lyricsBounds().Top - screen.ToLocalSpace(logo.ScreenSpaceDrawQuad).AABBFloat.Bottom, () => Is.GreaterThanOrEqualTo(0));

                AddAssert("cards below the lyrics, lifted or not", () =>
                {
                    float highest = inHand().Min(c => screen.ToLocalSpace(c.ScreenSpaceDrawQuad).AABBFloat.Top);
                    return highest - MainMenuCard.HOVER_LIFT * 1.12f * buttons.ChildrenOfType<MainMenuHand>().Single().Scale.Y - lyricsBounds().Bottom;
                }, () => Is.GreaterThanOrEqualTo(0));

                AddAssert("lyrics within the sides", () => lyricsBounds().Left >= 0 && lyricsBounds().Right <= width);

                AddAssert("within the sides", () => inHand().All(c =>
                {
                    var bounds = screen.ToLocalSpace(c.ScreenSpaceDrawQuad).AABBFloat;
                    return bounds.Left >= 0 && bounds.Right <= width;
                }));
            }
        }

        private RectangleF lyricsBounds() => screen.ToLocalSpace(buttons.ChildrenOfType<MenuLyrics>().Single().ScreenSpaceDrawQuad).AABBFloat;

        private MainMenuCard[] inHand() => buttons.ChildrenOfType<MainMenuCard>().Where(c => c.InHand).ToArray();

        private void clickCard(Key key)
        {
            AddUntilStep("wait for the cards", () => inHand().All(c => c.Position == c.HandPosition));
            AddStep($"click the card for {key}", () =>
            {
                InputManager.MoveMouseTo(inHand().Single(c => c.TriggerKeys.Contains(key)));
                InputManager.Click(MouseButton.Left);
            });
        }
    }
}
