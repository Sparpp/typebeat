// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using osuTK;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Where a hold starts or ends on its word's edge, a drag there moves the word's edge and a double click removes the hold.
    /// </summary>
    public partial class TestSceneTypeBeatEditorHoldEdges : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Hold edges";

            addLine(beatmap, 0, 1000, 3000, new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 2800 });

            // "You" and "are" touch, with a hold on either side of the edge they share.
            addLine(beatmap, 1, 3000, 6000,
                held("oh", 3000, 3400, new WordHold(0, 3000, 3250)),
                held("You", 3500, 4400, new WordHold(2, 4000, 4400)),
                held("are", 4400, 5200, new WordHold(0, 4400, 4800)));

            return beatmap;
        }

        private static TimedUnit held(string text, double start, double end, WordHold hold)
        {
            var unit = new TimedUnit { Text = text, StartTime = start, EndTime = end, Source = TimingSource.Explicit };
            return unit.WithObjects(unit.Objects with { Holds = new[] { hold } });
        }

        private static void addLine(Beatmap beatmap, int index, double start, double end, params TimedUnit[] words) => beatmap.HitObjects.Add(new TypeBeatHitObject
        {
            StartTime = start,
            LineIndex = index,
            Granularity = TimingGranularity.Word,
            Line = new LyricLine
            {
                RawText = string.Join(" ", words.Select(w => w.Text)),
                StartTime = start,
                EndTime = end,
                SingEndTime = words[^1].EndTime,
                Units = words,
            },
        });

        public override void SetUpSteps()
        {
            base.SetUpSteps();
            AddUntilStep("compose shown", () => Editor.ChildrenOfType<LyricComposeScreen>().Any());
            AddStep("view the second line", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(2500);
            });
            // Clear of the line list panel, which overlaps the strip's left side in the test window.
            AddUntilStep("its words are on screen", () => strip().IsLoaded && strip().DrawWidth > 0 && at(3000).X > 700 && strip().PositionOf(5200) < strip().DrawWidth);
        }

        [Test]
        public void TestDraggingAWordsStartWhereItsHoldStarts()
        {
            drag(4400, 3, 4600);
            AddAssert("the word starts there", () => word(2).StartTime, () => Is.EqualTo(4600).Within(1));
            AddAssert("its hold too", () => hold(2).StartTime, () => Is.EqualTo(word(2).StartTime));
            AddAssert("which ends where it did", () => hold(2).EndTime, () => Is.EqualTo(4800));
            AddAssert("the word before is as it was", () => word(1).EndTime == 4400 && hold(1).EndTime == 4400);

            AddStep("undo", () => Editor.Undo());
            AddAssert("one undo puts it back", () => word(2).StartTime == 4400 && hold(2).StartTime == 4400);
        }

        [Test]
        public void TestDraggingAWordsEndWhereItsHoldEnds()
        {
            drag(4400, -3, 4250);
            AddAssert("the word ends there", () => word(1).EndTime, () => Is.EqualTo(4250).Within(1));
            AddAssert("its hold too", () => hold(1).EndTime, () => Is.EqualTo(word(1).EndTime));
            AddAssert("the word after is as it was", () => word(2).StartTime == 4400 && hold(2).StartTime == 4400);
        }

        [Test]
        public void TestDraggingJustInsideTheEndShortensTheHoldAlone()
        {
            drag(4400, -10, 4250);
            AddAssert("the hold ends there", () => hold(1).EndTime, () => Is.EqualTo(4250).Within(1));
            AddAssert("the word ends where it did", () => word(1).EndTime, () => Is.EqualTo(4400));
        }

        [Test]
        public void TestDraggingBesideAWordThatStartsWithAHoldMovesTheLine()
        {
            drag(3000, -3, 2900);
            AddAssert("the line starts there", () => line().StartTime, () => Is.EqualTo(2900).Within(1));
        }

        [TestCase(4400, -3, 1)]
        [TestCase(4400, 3, 2)]
        [TestCase(3000, 3, 0)]
        public void TestDoubleClickingAWordsEdgeRemovesTheHoldOnIt(double time, float pixels, int from)
        {
            double playhead = 0;

            AddStep("note the playhead", () => playhead = EditorClock.CurrentTime);
            doubleClick(time, pixels);
            AddAssert("that word's hold is gone, the others stay", () => Enumerable.Range(0, 3).Select(i => word(i).Objects.Holds.Count),
                () => Is.EqualTo(Enumerable.Range(0, 3).Select(i => i == from ? 0 : 1)));
            AddAssert("the playhead stays", () => EditorClock.CurrentTime, () => Is.EqualTo(playhead));
        }

        [Test]
        public void TestDoubleClickingAnEdgeWithoutAHoldMovesThePlayhead()
        {
            doubleClick(5200, -3);
            AddUntilStep("the playhead is there", () => EditorClock.CurrentTime, () => Is.EqualTo(5200).Within(30));
            AddAssert("every hold stays", () => Enumerable.Range(0, 3).All(i => word(i).Objects.Holds.Count == 1));
        }

        private void drag(double from, float pixels, double to)
        {
            AddStep($"press {pixels} px from {from}", () =>
            {
                InputManager.MoveMouseTo(at(from, pixels));
                InputManager.PressButton(MouseButton.Left);
            });
            AddStep($"drag to {to}", () => InputManager.MoveMouseTo(at(to)));
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));
        }

        private void doubleClick(double time, float pixels) => AddStep($"double click {pixels} px from {time}", () =>
        {
            InputManager.MoveMouseTo(at(time, pixels));
            InputManager.Click(MouseButton.Left);
            InputManager.Click(MouseButton.Left);
        });

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        /// <summary>At the height of the word blocks and the holds on them.</summary>
        private Vector2 at(double time, float pixels = 0)
        {
            var s = strip();
            float y = s.ToLocalSpace(s.HoldRegionAt(0).ScreenSpaceDrawQuad.Centre).Y;
            return s.ToScreenSpace(new Vector2(s.PositionOf(time) + pixels, y));
        }

        private LyricLine line() => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.StartTime).ElementAt(1).Line;

        private TimedUnit word(int index) => line().Units[index];

        private WordHold hold(int index) => word(index).Objects.Holds.Single();
    }
}
