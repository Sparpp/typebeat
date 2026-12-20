// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Space held in the editor plays the song for as long as it is held: the playhead stays where it is, another one goes with the song,
    /// and everything is back at the playhead when it is let go. Pressed shortly, it plays and pauses as ever.
    /// </summary>
    public partial class TestSceneEditorHoldToListen : EditorTestScene
    {
        private const double start = 1500;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Hold to listen";

            for (int i = 0; i < 6; i++)
            {
                double lineStart = 1000 + i * 800;

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = lineStart,
                    LineIndex = i,
                    Granularity = TimingGranularity.Line,
                    Line = new LyricLine
                    {
                        RawText = $"line {i}",
                        StartTime = lineStart,
                        EndTime = lineStart + 800,
                        SingEndTime = lineStart + 800,
                        Units = new[] { new TimedUnit { Text = $"line {i}", StartTime = lineStart, EndTime = lineStart + 800 } },
                    },
                });
            }

            return beatmap;
        }

        private LyricEditState state => this.ChildrenOfType<LyricComposeScreen>().Single().EditState;

        private LyricTimeline strip => this.ChildrenOfType<LyricTimeline>().Single();

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddUntilStep("the lyric strip is there", () => this.ChildrenOfType<LyricTimeline>().SingleOrDefault()?.IsLoaded == true);
            AddStep("pause", () => EditorClock.Stop());
            AddStep("go to 1.5 s", () => EditorClock.Seek(start));
            AddUntilStep("there", () => EditorClock.CurrentTime == start);
        }

        [Test]
        public void TestHoldingGoesBackToThePlayhead()
        {
            for (int i = 0; i < 3; i++)
            {
                AddStep("hold space", () => InputManager.PressKey(Key.Space));
                AddUntilStep("the song plays, a while in", () => EditorClock.IsRunning && EditorClock.CurrentTime > start + EditorClock.HOLD_DELAY + 300);

                AddAssert("the playhead stayed", () => EditorClock.PlayheadTime, () => Is.EqualTo(start));
                AddUntilStep("the strip shows both, the song's fainter and later", () =>
                {
                    var (playhead, phantom) = strip.Playheads;
                    return playhead.Alpha > phantom.Alpha && phantom.Alpha > 0 && phantom.X > playhead.X + 1;
                });
                AddAssert("so does the waveform", () =>
                {
                    var markers = this.ChildrenOfType<Timeline>().First().ChildrenOfType<CentreMarker>().Where(m => m.Alpha > 0).OrderBy(m => m.ScreenSpaceDrawQuad.Centre.X).ToArray();
                    return markers.Length == 2 && markers[0].Alpha > markers[1].Alpha;
                });

                AddStep("let go", () => InputManager.ReleaseKey(Key.Space));
                AddAssert("the song stopped", () => EditorClock.IsRunning, () => Is.False);
                AddUntilStep("it is back at the playhead, exactly", () => EditorClock.CurrentTime, () => Is.EqualTo(start));
                AddUntilStep("the strip is too, with its one playhead in the middle", () =>
                {
                    var (playhead, phantom) = strip.Playheads;
                    return phantom.Alpha == 0 && playhead.Alpha > 0 && Math.Abs(playhead.X - strip.DrawWidth / 2) < 1;
                });
            }
        }

        [Test]
        public void TestHoldingKeepsTheSelectedLine()
        {
            TypeBeatHitObject selected = null!;

            AddStep("select a later line", () => state.SelectedLine.Value = selected = EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single(o => o.LineIndex == 4));
            AddUntilStep("it is the active one", () => state.ActiveLine.Value, () => Is.EqualTo(selected));

            AddStep("hold space", () => InputManager.PressKey(Key.Space));
            AddUntilStep("the song is past the next line's start", () => EditorClock.CurrentTime > 1900);
            AddAssert("it is still selected", () => state.SelectedLine.Value, () => Is.EqualTo(selected));
            AddAssert("and active", () => state.ActiveLine.Value, () => Is.EqualTo(selected));
            AddStep("let go", () => InputManager.ReleaseKey(Key.Space));
            AddWaitStep("wait", 3);
            AddAssert("it still is", () => state.SelectedLine.Value == selected && state.ActiveLine.Value == selected);
        }

        [Test]
        public void TestAShortPressPlaysOn()
        {
            AddStep("press space", () => InputManager.Key(Key.Space));
            AddUntilStep("the song plays on, taking the playhead along", () => EditorClock.IsRunning && EditorClock.CurrentTime > start + EditorClock.HOLD_DELAY + 300 && EditorClock.PlayheadTime == EditorClock.CurrentTime);
            AddAssert("with no other one", () => strip.Playheads.Phantom.Alpha, () => Is.Zero);

            AddStep("hold space", () => InputManager.PressKey(Key.Space));
            AddAssert("that pauses it", () => EditorClock.IsRunning, () => Is.False);
            AddWaitStep("wait", 15);
            AddAssert("however long it is held", () => EditorClock.IsRunning, () => Is.False);

            double paused = 0;

            AddStep("let go", () =>
            {
                paused = EditorClock.CurrentTime;
                InputManager.ReleaseKey(Key.Space);
            });
            AddWaitStep("wait", 3);
            AddAssert("it stays paused there", () => EditorClock.CurrentTime, () => Is.EqualTo(paused));
        }

        [TearDownSteps]
        public void ReleaseTheKey() => AddStep("let go of space", () => InputManager.ReleaseKey(Key.Space));
    }
}
