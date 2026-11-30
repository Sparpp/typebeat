// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The main menu's play submenu offers multiplayer next to solo: one "multi" button (M) straight into the lounge, with
    /// none of upstream's multi submenu (quick play, ranked play), playlists or daily challenge.
    /// </summary>
    public partial class TestSceneMainMenuMultiplayerButton : OsuManualInputManagerTestScene
    {
        private ButtonSystem buttons = null!;
        private int soloCount;
        private int multiplayerCount;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("create buttons", () =>
            {
                soloCount = multiplayerCount = 0;

                OsuLogo logo;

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
                };

                buttons.SetOsuLogo(logo);
            });
        }

        [Test]
        public void TestPlaySubmenuHasSoloAndMulti()
        {
            AddStep("open the play submenu", () => buttons.State = ButtonSystemState.Play);
            AddAssert("play submenu is solo and multi only", () =>
            {
                var playButtons = buttons.ChildrenOfType<MainMenuButton>()
                                         .Where(b => b.VisibleStateMin == ButtonSystemState.Play && b.VisibleStateMax == ButtonSystemState.Play)
                                         // The submenu's back button shows in the same state.
                                         .Where(b => !hasLabel(b, "back"))
                                         .ToArray();

                return playButtons.Length == 2
                       && playButtons.Any(b => hasLabel(b, "solo"))
                       && playButtons.Any(b => hasLabel(b, "multi"));
            });
        }

        private static bool hasLabel(MainMenuButton button, string label)
            => button.ChildrenOfType<SpriteText>().Any(t => t.Text.ToString().Equals(label, System.StringComparison.OrdinalIgnoreCase));

        [Test]
        public void TestMultiShortcutOpensMultiplayer()
        {
            AddStep("wake the menu", () => InputManager.Key(Key.P));
            AddAssert("at the top level", () => buttons.State == ButtonSystemState.TopLevel);
            AddStep("press M for play", () => InputManager.Key(Key.M));
            AddAssert("in the play submenu", () => buttons.State == ButtonSystemState.Play);
            AddStep("press M for multi", () => InputManager.Key(Key.M));
            AddAssert("multiplayer opened once", () => multiplayerCount == 1 && soloCount == 0);
        }
    }
}
