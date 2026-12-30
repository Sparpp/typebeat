// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Input;
using typebeat.Game.Online.Chat;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneMenuDiscordButton : OsuGameTestScene
    {
        [Test]
        public void TestClickOffersTheInvite()
        {
            MenuDiscordButton button = null!;

            AddStep("no idling", () => Game.ChildrenOfType<GameIdleTracker>().ToArray().ForEach(t => t.Expire()));
            AddStep("open the menu", () => Game.ChildrenOfType<ButtonSystem>().Single().State = ButtonSystemState.TopLevel);
            AddUntilStep("button there", () => (button = Game.ChildrenOfType<MenuDiscordButton>().Single()).State.Value, () => Is.EqualTo(Visibility.Visible));

            AddStep("click", () =>
            {
                InputManager.MoveMouseTo(button);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("asked about the invite", () => Game.ChildrenOfType<DialogOverlay>().Single().CurrentDialog is ExternalLinkOpener.ExternalLinkDialog dialog
                                                         && dialog.BodyText.ToString().Contains(MenuTipDisplay.DISCORD_URL));
        }
    }
}
