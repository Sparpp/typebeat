// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Screens.Edit.GameplayTest;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The zooms of the waveform and of the lyric strip are the mapper's own: the same after a test play, on the
    /// editor's other screens, after leaving without saving, and on a map of another length.
    /// </summary>
    public partial class TestSceneEditorRemembersZoom : EditorTestScene
    {
        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private OsuConfigManager settings { get; set; } = null!;

        private int songSeconds = 180;

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        public override void SetUpSteps()
        {
            AddStep("a three minute song", () => songSeconds = 180);
            base.SetUpSteps();
        }

        [TestCase(5)]
        [TestCase(-2)]
        public void TestZoomIsKept(int notches)
        {
            double waveform = 0, lyrics = 0;

            untilReady();
            AddAssert("both start at six seconds", () => (Math.Round(timeline().VisibleRange), Math.Round(strip().VisibleRange)), () => Is.EqualTo((6000d, 6000d)));
            AddStep("zoom the waveform", () =>
            {
                InputManager.MoveMouseTo(timeline());
                InputManager.PressKey(Key.AltLeft);
                InputManager.ScrollVerticalBy(notches);
                InputManager.ReleaseKey(Key.AltLeft);
            });
            AddStep("zoom the strip", () =>
            {
                InputManager.MoveMouseTo(strip());
                InputManager.ScrollVerticalBy(notches);
            });
            AddUntilStep("zoom has settled", () => Math.Abs(timeline().CurrentZoom.Value - timeline().Zoom) < 0.001f);
            AddStep("note both", () => (waveform, lyrics) = (timeline().VisibleRange, strip().VisibleRange));
            AddAssert("both moved", () => Math.Abs(waveform - 6000) > 500 && Math.Abs(lyrics - 6000) > 500);

            AddStep("test play", () => Editor.TestGameplay());
            AddUntilStep("playing", () => (Stack.CurrentScreen as EditorPlayer)?.IsLoaded == true);
            AddStep("leave it", () => Stack.CurrentScreen.Exit());
            AddUntilStep("back in the editor", () => Editor.IsCurrentScreen());
            untilReady();
            assertKept("after the test play");

            AddStep("to the timing screen", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("its waveform has the zoom too", () => near(Editor.ChildrenOfType<TimingScreen>().SingleOrDefault()?.ChildrenOfType<Timeline>().SingleOrDefault()?.VisibleRange, waveform));

            AddStep("leave without saving", () => Editor.Exit());
            AddUntilStep("left", () => Stack.CurrentScreen is not typebeat.Game.Screens.Edit.Editor and not EditorLoader);
            AddStep("open a shorter song", () =>
            {
                songSeconds = 90;
                LoadEditor();
            });
            AddUntilStep("editor is open", () => Editor?.ReadyForUse == true);
            untilReady();
            assertKept("on another map");

            void assertKept(string when)
            {
                AddAssert($"waveform zoom kept {when}", () => near(timeline().VisibleRange, waveform));
                AddAssert($"strip zoom kept {when}", () => near(strip().VisibleRange, lyrics));
            }
        }

        /// <summary>A timeline that is not on screen takes up a zoom made on another when it is next shown.</summary>
        [Test]
        public void TestZoomFollowsBetweenScreens()
        {
            untilReady();
            AddStep("to the timing screen", () => Editor.Mode.Value = EditorScreenMode.Timing);
            AddUntilStep("its waveform is there", () => Editor.ChildrenOfType<TimingScreen>().SingleOrDefault()?.ChildrenOfType<Timeline>().SingleOrDefault()?.VisibleRange < 7000);
            AddStep("zoom in there", () => Editor.ChildrenOfType<TimingScreen>().Single().ChildrenOfType<Timeline>().Single().AdjustZoomRelatively(10));
            AddStep("back to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddUntilStep("the same zoom", () => near(timeline().VisibleRange, 6000 / settings.Get<float>(OsuSetting.EditorTimelineZoom)) && timeline().VisibleRange < 3000);
        }

        private static bool near(double? value, double expected) => value is double v && Math.Abs(v - expected) < expected * 0.005;

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();
        private Timeline timeline() => compose().ChildrenOfType<Timeline>().Single();
        private LyricTimeline strip() => compose().ChildrenOfType<LyricTimeline>().Single();

        private void untilReady() => AddUntilStep("compose and the song are loaded", () =>
            Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault() is LyricComposeScreen screen
            && screen.ChildrenOfType<LyricTimeline>().Any(s => s.IsLoaded)
            && screen.ChildrenOfType<Timeline>().Any(t => t.IsLoaded && t.VisibleRange <= 10001)
            && Math.Abs(EditorClock.TrackLength - songSeconds * 1000) < 100);

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var ruleset = database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var info = manager.CreateNew(ruleset, API.LocalUser.Value).BeatmapInfo;
            info.Metadata.AudioFile = "audio.wav";

            using (var audio = new MemoryStream(silence(songSeconds)))
                manager.AddFile(info.BeatmapSet!, audio, "audio.wav");

            var map = new TypeBeatBeatmap { BeatmapInfo = info };
            map.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                Granularity = TimingGranularity.Line,
                Line = new LyricLine
                {
                    RawText = "hello",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 2800,
                    Units = new[] { new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 2800 } },
                },
            });

            manager.Save(info, map);
            return manager.GetWorkingBeatmap(database.Run(r => r.Find<BeatmapInfo>(info.ID)!.Detach()), true);
        }

        private static byte[] silence(int seconds)
        {
            const int rate = 8000;
            int bytes = rate * seconds * 2;
            var wav = new MemoryStream();
            var w = new BinaryWriter(wav);
            w.Write("RIFF".ToCharArray());
            w.Write(36 + bytes);
            w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray());
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(rate);
            w.Write(rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write("data".ToCharArray());
            w.Write(bytes);
            w.Write(new byte[bytes]);
            w.Flush();
            return wav.ToArray();
        }
    }
}
