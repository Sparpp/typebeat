// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays.Settings.Sections.Input;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The key configuration screen lists only the editor actions type!beat wires, by hand. An action missing from
    /// that list cannot be rebound, and another action takes its key without the conflict dialog.
    /// </summary>
    [TestFixture]
    public partial class TestSceneEditorKeyBindingRows : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        private KeyBindingPanel panel = null!;

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var line = new LyricLine
            {
                RawText = "hello",
                StartTime = 1000,
                EndTime = 3000,
                SingEndTime = 3000,
                Units = new[] { new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 3000 } },
            };

            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("open the key configuration panel", () =>
            {
                Add(panel = new KeyBindingPanel { Depth = float.MinValue });
                panel.Show();
            });

            AddUntilStep("panel loaded", () => rowFor(GlobalAction.EditorFind)?.IsLoaded == true);
        }

        [Test]
        public void TestEveryShortcutInTheEditorMenusHasARow()
        {
            AddAssert("menus show shortcuts", () => menuActions().Contains(GlobalAction.EditorAddBookmark));
            AddAssert("all of them have a row", () => menuActions().Where(a => rowFor(a) == null), () => Is.Empty);
        }

        /// <summary>
        /// The timing point seeks and the playback speed are in no menu, and submitting is only in one with a server to submit to.
        /// </summary>
        [Test]
        public void TestShortcutsOutsideTheMenusHaveARow()
        {
            AddAssert("previous timing point", () => rowFor(GlobalAction.EditorSeekToPreviousTimingPoint) != null);
            AddAssert("next timing point", () => rowFor(GlobalAction.EditorSeekToNextTimingPoint) != null);
            AddAssert("slower playback", () => rowFor(GlobalAction.EditorDecreasePlaybackSpeed) != null);
            AddAssert("faster playback", () => rowFor(GlobalAction.EditorIncreasePlaybackSpeed) != null);
            AddAssert("submit", () => rowFor(GlobalAction.EditorSubmitBeatmap) != null);
        }

        private KeyBindingRow? rowFor(GlobalAction action) => panel.ChildrenOfType<KeyBindingRow>().SingleOrDefault(r => r.Action is GlobalAction bound && bound == action);

        private IEnumerable<GlobalAction> menuActions() =>
            flatten(Editor.ChildrenOfType<EditorMenuBar>().Single().Items).OfType<OsuMenuItem>().Select(i => i.Hotkey.GlobalAction).OfType<GlobalAction>();

        private static IEnumerable<MenuItem> flatten(IEnumerable<MenuItem> items) => items.SelectMany(i => flatten(i.Items).Prepend(i));
    }
}
