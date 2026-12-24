// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The line list keeps the line worked on in view, on a map with more lines than fit.</summary>
    public partial class TestSceneEditorLineListScroll : EditorTestScene
    {
        private const int line_count = 40;
        private const int left_at = 34;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Line list scroll";

            // Where the editor was left the last time.
            beatmap.BeatmapInfo.EditorTimestamp = startOf(left_at) + 100;

            for (int i = 0; i < line_count; i++)
            {
                double start = startOf(i);

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = start,
                    LineIndex = i,
                    Granularity = TimingGranularity.Line,
                    Line = new LyricLine
                    {
                        RawText = $"line {i}",
                        StartTime = start,
                        EndTime = start + 2000,
                        SingEndTime = start + 1500,
                        Units = new[] { new TimedUnit { Text = $"line {i}", StartTime = start, EndTime = start + 1500 } },
                    },
                });
            }

            return beatmap;
        }

        private static double startOf(int line) => 1000 + line * 2000;

        [SetUpSteps]
        public void SetUpRows()
        {
            AddUntilStep("the rows are there", () => Editor.ChildrenOfType<LineListPanel>().SingleOrDefault()?.ChildrenOfType<LineListPanel.LineRow>().Count() == line_count);
            AddStep("pause", () => EditorClock.Stop());
        }

        [Test]
        public void TestTheLineTheEditorOpensAtIsInView()
        {
            // The timeline comes last, and leaves less room for the list.
            AddUntilStep("the timeline is there", () => Editor.ChildrenOfType<Timeline>().SingleOrDefault()?.IsLoaded == true);
            AddWaitStep("settle", 5);
            AddUntilStep("it is the active one", () => state().ActiveLine.Value == lineAt(left_at));
            AddUntilStep("and in view", () => inView(left_at));
        }

        [Test]
        public void TestALineAddedBelowTheLastOneInViewIsInView()
        {
            int last = 0;

            scrollToTop();
            AddStep("select the last line in view", () =>
            {
                last = Enumerable.Range(0, line_count).Last(inView);
                state().SelectLine(lineAt(last));
            });
            AddWaitStep("settle", 3);
            AddAssert("the next one is not", () => !inView(last + 1));

            AddStep("add a line after it", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().DetailPanel.AddLineAt(startOf(last) + 1000));
            AddUntilStep("it is selected", () => state().ActiveLine.Value == lineAt(last + 1) && lineAt(last + 1).Line.RawText == "new line");
            AddUntilStep("and in view", () => inView(last + 1));
        }

        /// <summary>An undo replaces every line's object. The mapper stays where they scrolled to.</summary>
        [Test]
        public void TestAnUndoDoesNotScrollAwayFromTheRowCorrected()
        {
            AddUntilStep("opened at the line left at", () => inView(left_at));
            scrollToTop();
            AddStep("correct line 1", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(1), "line one"));
            AddStep("undo", () => Editor.Undo());
            AddUntilStep("undone", () => lineAt(1).Line.RawText == "line 1" && state().ActiveLine.Value == lineAt(left_at));
            AddWaitStep("settle", 10);
            AddAssert("still at the top", () => inView(1));
        }

        private void scrollToTop()
        {
            AddStep("scroll to the top", () => scroll().ScrollToStart(false));
            AddUntilStep("there", () => inView(0));
        }

        private bool inView(int index)
        {
            var row = Editor.ChildrenOfType<LineListPanel.LineRow>().SingleOrDefault(r => r.HitObject == lineAt(index));
            var list = scroll().ScreenSpaceDrawQuad;

            return row != null && row.ScreenSpaceDrawQuad.TopLeft.Y >= list.TopLeft.Y - 1 && row.ScreenSpaceDrawQuad.BottomLeft.Y <= list.BottomLeft.Y + 1;
        }

        private OsuScrollContainer scroll() => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<OsuScrollContainer>().First();

        private LyricEditState state() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];
    }
}
