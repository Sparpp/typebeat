// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The setup screen's WPM chart: each bar gives its WPM, and clicking one opens the compose screen on the line typed
    /// there, over whatever line was selected before.
    /// </summary>
    public partial class TestSceneTypeBeatSetupPace : EditorTestScene
    {
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Pace";
            beatmap.BeatmapInfo.Metadata.AudioFile = "audio.mp3";

            // "third words" follows a break long enough to leave flat marks on the chart.
            add(0, "hello world", 1000, 3000, 3000);
            add(1, "second line", 3000, 4000, 20000);
            add(2, "third words", 20000, 22000, 22000);
            return beatmap;

            void add(int index, string text, double start, double sungEnd, double end) => beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Granularity = TimingGranularity.Line,
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = sungEnd,
                    Units = new[] { new TimedUnit { Text = text, StartTime = start, EndTime = sungEnd } },
                },
            });
        }

        [Test]
        public void TestClickingABarOpensItsLine()
        {
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true);
            AddStep("select the first line", () => state().SelectLine(lineAt(0)));
            AddUntilStep("it is active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(0)));
            AddUntilStep("its own pace is given", paceText, () => Is.EqualTo("66 WPM"));

            openSetup();

            clickBar("last", () => bars().Last());
            AddUntilStep("compose shows the last line", () => Editor.Mode.Value == EditorScreenMode.Compose && state().ActiveLine.Value == lineAt(2));
            AddUntilStep("at its start", () => EditorClock.CurrentTime, () => Is.EqualTo(20000).Within(1));
            AddAssert("nothing is left selected in the beatmap", () => EditorBeatmap.SelectedHitObjects, () => Is.Empty);

            openSetup();

            clickBar("first", () => bars().First());
            AddUntilStep("compose shows the first line", () => Editor.Mode.Value == EditorScreenMode.Compose && state().ActiveLine.Value == lineAt(0));
            AddUntilStep("at its start", () => EditorClock.CurrentTime, () => Is.EqualTo(1000).Within(1));
        }

        [Test]
        public void TestABarGivesItsOwnPace()
        {
            openSetup();

            AddAssert("the break has no bars", () => bars().Count, () => Is.InRange(1, LyricWpmCurve.DEFAULT_CURVE_POINTS - 1));
            AddAssert("each gives the pace of its own point", () => bars().Select(b => b.TooltipText.ToString()),
                () => Is.EqualTo(LyricWpmCurve.Compute(EditorBeatmap.HitObjects.Cast<TypeBeatHitObject>().Select(o => o.Line)).Curve.Where(w => w > 0).Select(w => $"{w:0}")));
            AddStep("point at the first bar", () => InputManager.MoveMouseTo(bars().First()));
            AddUntilStep("the tooltip is a number alone", () => tooltip() is string text && int.TryParse(text, out int wpm) && wpm > 0);
        }

        private void openSetup()
        {
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("the chart is drawn", () => Editor.ChildrenOfType<SetupScreen>().SingleOrDefault()?.IsPresent == true && bars().Count > 0);
            AddStep("scroll to it", () => section().FindClosestParent<OsuScrollContainer>()?.ScrollIntoView(section(), false));
            AddWaitStep("let it settle", 2);
        }

        private void clickBar(string description, Func<TypeBeatPaceSection.PaceBar> bar) => AddStep($"click the {description} bar", () =>
        {
            InputManager.MoveMouseTo(bar());
            InputManager.Click(MouseButton.Left);
        });

        private TypeBeatPaceSection section() => Editor.ChildrenOfType<TypeBeatPaceSection>().Single();

        /// <summary>The chart's bars from left to right, the flat marks left out.</summary>
        private List<TypeBeatPaceSection.PaceBar> bars() => section().ChildrenOfType<TypeBeatPaceSection.PaceBar>().OrderBy(b => b.X).ToList();

        private string? tooltip() => (InputManager.HoveredDrawables.OfType<IHasTooltip>().FirstOrDefault()?.TooltipText)?.ToString();

        private string paceText() => Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().ChildrenOfType<OsuSpriteText>()
                                           .Select(t => t.Text.ToString()).FirstOrDefault(t => t.EndsWith(" WPM", StringComparison.Ordinal)) ?? string.Empty;

        private LyricEditState state() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];
    }
}
