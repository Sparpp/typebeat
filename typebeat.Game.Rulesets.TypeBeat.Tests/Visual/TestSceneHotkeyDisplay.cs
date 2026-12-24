// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Input.Bindings;
using osu.Framework.Testing;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The key beside a menu item or under a toolbar button is the one set now, not the one set when it was first shown.</summary>
    [HeadlessTest]
    public partial class TestSceneHotkeyDisplay : OsuTestScene
    {
        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Test]
        public void TestANewKeyIsShown()
        {
            HotkeyDisplay display = null!;
            KeyCombination before = default;

            AddStep("show the key of the settings", () => Child = display = new HotkeyDisplay { Hotkey = new Hotkey(GlobalAction.ToggleSettings) });
            AddUntilStep("a key is shown", () => shown().Length > 0 && shown() != "F9");

            AddStep("set another", () => realm.Write(r =>
            {
                var binding = settingsBinding(r);
                before = binding.KeyCombination;
                binding.KeyCombination = new KeyCombination(InputKey.F9);
            }));
            AddUntilStep("the new one is shown", shown, () => Is.EqualTo("F9"));

            AddStep("set the old one again", () => realm.Write(r => settingsBinding(r).KeyCombination = before));
            AddUntilStep("the old one is shown", () => shown() != "F9");

            string shown() => string.Join(' ', display.ChildrenOfType<OsuSpriteText>().Select(t => t.Text.ToString()));

            static RealmKeyBinding settingsBinding(Realms.Realm r) => r.All<RealmKeyBinding>().ToList()
                .First(b => string.IsNullOrEmpty(b.RulesetName) && b.ActionInt == (int)GlobalAction.ToggleSettings);
        }
    }
}
