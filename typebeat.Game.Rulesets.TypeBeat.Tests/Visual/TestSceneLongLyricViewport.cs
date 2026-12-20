// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Graphics.Containers;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneLongLyricViewport : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>(),
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Strip pan";

            for (int i = 0; i < 100; i++)
                addLine(beatmap, i, "hello", 1000 + i * 5000, 4000 + i * 5000);

            return beatmap;
        }

        private static void addLine(Beatmap beatmap, int index, string text, double start, double end)
        {
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = end,
                    Units = new[] { new TimedUnit { Text = text, StartTime = start, EndTime = end } },
                },
                Granularity = TimingGranularity.Line,
            });
        }

        [Test]
        public void ScrollAwayAndReturn()
        {
            AddUntilStep("strip ready", () => Editor.ChildrenOfType<LyricTimeline>().SingleOrDefault() is LyricTimeline s && s.IsLoaded && s.DrawWidth > 0);
            AddStep("pause", () => EditorClock.Stop());

            foreach (int index in new[] { 40, 80, 40 })
            {
                AddStep($"pan to line {index}", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.RequestViewSnap(line(index).StartTime));
                AddUntilStep("visible band mounted", () => strip().DrawnBandEndTime(line(index)).HasValue);
                AddAssert("distant band absent", () => !strip().DrawnBandEndTime(line(120 - index)).HasValue);
                AddStep("scroll list", () => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<OsuScrollContainer>().First().ScrollIntoView(row(index)));
                AddUntilStep("text populated", () => row(index).TextBox.Text == "hello");
            }

            LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();
            TypeBeatHitObject line(int i) => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().ElementAt(i);
            LineListPanel.LineRow row(int i) => Editor.ChildrenOfType<LineListPanel.LineRow>().First(r => r.HitObject == line(i));
        }
    }
}
