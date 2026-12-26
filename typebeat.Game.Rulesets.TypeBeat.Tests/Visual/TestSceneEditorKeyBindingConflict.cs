// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Input;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Input;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays.Settings.Sections.Input;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Giving an editor action the key of another one asks first. Only the actions with a row on the key
    /// configuration screen are checked, so Add bookmark used to lose Ctrl+B without a word.
    /// </summary>
    [TestFixture]
    public partial class TestSceneEditorKeyBindingConflict : OsuManualInputManagerTestScene
    {
        [Resolved]
        private ReadableKeyCombinationProvider keyCombinationProvider { get; set; } = null!;

        private KeyBindingPanel panel = null!;

        [Test]
        public void TestTakingTheBookmarkKeyAsksFirst()
        {
            AddStep("open the key configuration panel", () =>
            {
                new RealmKeyBindingStore(Realm, keyCombinationProvider).Register(new GlobalActionContainer(null), Array.Empty<RulesetInfo>());

                Child = new PopoverContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = panel = new KeyBindingPanel(),
                };
                panel.Show();
            });
            AddUntilStep("panel loaded", () => findRow()?.IsLoaded == true);
            AddWaitStep("let it settle", 20);

            AddStep("scroll to find", () => panel.SectionsContainer.ScrollTo(findRow()!));
            AddWaitStep("let it scroll", 30);
            AddStep("click its key", () =>
            {
                InputManager.MoveMouseTo(findRow()!.ChildrenOfType<KeyBindingRow.KeyButton>().First());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("waiting for a key", () => findRow()!.HasFocus);

            AddStep("press Ctrl+B", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.B);
                InputManager.ReleaseKey(Key.ControlLeft);
            });

            AddUntilStep("the conflict dialog opens", () => this.ChildrenOfType<KeyBindingConflictPopover>().Count(), () => Is.EqualTo(1));
        }

        private KeyBindingRow? findRow() => panel.ChildrenOfType<KeyBindingRow>().SingleOrDefault(r => r.Action is GlobalAction.EditorFind);
    }
}
