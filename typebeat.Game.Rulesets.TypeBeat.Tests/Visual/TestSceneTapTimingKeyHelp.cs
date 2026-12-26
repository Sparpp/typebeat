// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Components.Timelines.Summary;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The keys of a tap timing pass can all be read, however narrow the editor is.</summary>
    public partial class TestSceneTapTimingKeyHelp : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "hello",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 2800,
                    Units = new[] { new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 2800, Source = TimingSource.Explicit } },
                },
            });
            return beatmap;
        }

        [TestCase(1f)]
        [TestCase(0.6f)]
        [TestCase(0.35f)]
        public void EveryKeyIsOnTheBar(float width)
        {
            TapTimingOverlay bar = null!;

            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any(s => s.IsLoaded));
            AddStep("start a pass", () =>
            {
                InputManager.MoveMouseTo(Editor.ChildrenOfType<RulesetActionButton>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("recording", () => (bar = Editor.ChildrenOfType<LyricComposeScreen>().Single().TapTiming).Active);
            AddStep($"the bar has {width} of the width", () => bar.Width = width);
            AddUntilStep("the way out can be read", () => shown(bar, "esc = cancel"));
            AddAssert("and the way to keep the taps", () => shown(bar, "Finish = commit (one undo step)"));
            AddAssert("and the first key", () => shown(bar, "space / enter = tap the next syllable"));
            AddStep("cancel", () => InputManager.Key(Key.Escape));
        }

        private static bool shown(TapTimingOverlay bar, string text)
        {
            var key = bar.ChildrenOfType<SpriteText>().SingleOrDefault(t => t.Text.ToString() == text);

            if (key == null)
                return false;

            RectangleF area = key.ScreenSpaceDrawQuad.AABBFloat, all = bar.ScreenSpaceDrawQuad.AABBFloat;
            return area.Width > 0 && area.Left >= all.Left && area.Right <= all.Right + 1 && area.Top >= all.Top && area.Bottom <= all.Bottom + 1;
        }
    }
}
