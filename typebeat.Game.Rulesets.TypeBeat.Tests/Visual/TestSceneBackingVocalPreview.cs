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
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit.GameplayTest;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The preview a dragged backing word's anchor brings up shows what a play of the map then shows: the lyric and the
    /// word in the same places on screen, whatever the player's "UI scaling" and "Screen scaling". Gameplay is not scaled
    /// by the first, so a preview that was put the word over other letters than a play did. The editor here saves for
    /// real, as a play is of the map as saved.
    /// </summary>
    public partial class TestSceneBackingVocalPreview : EditorTestScene
    {
        private const double line_start = 1000;

        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private OsuConfigManager settings { get; set; } = null!;

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        [TestCase(1f, 1f)]
        [TestCase(1.1f, 1f)]
        [TestCase(0.8f, 1f)]
        [TestCase(1f, 0.7f)]
        public void TestTheWordIsOverTheSameLettersInAPlay(float uiScale, float gameplaySize)
        {
            BackingVocalPreview preview = null!;
            float[] previewed = null!;
            float[] playing = Array.Empty<float>();

            AddUntilStep("the strip is there", () => strip()?.IsLoaded == true && lineObject() != null);
            AddStep("go to the word", () => EditorClock.Seek(3900));
            AddStep($"interface scaled by {uiScale}", () => settings.SetValue(OsuSetting.UIScale, uiScale));
            AddStep($"gameplay on {gameplaySize} of the screen", () =>
            {
                settings.SetValue(OsuSetting.Scaling, gameplaySize < 1 ? ScalingMode.Gameplay : ScalingMode.Off);
                settings.SetValue(OsuSetting.ScalingSizeX, gameplaySize);
                settings.SetValue(OsuSetting.ScalingSizeY, gameplaySize);
            });
            AddUntilStep("the word's anchor is on screen, at rest", () => anchorAtRest());

            AddStep("settle on it", () => InputManager.MoveMouseTo(anchor()));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("drag it", () => InputManager.MoveMouseTo(InputManager.CurrentState.Mouse.Position - new Vector2(30, 0)));
            AddUntilStep("the preview is up", () => Editor.PreviewShown && (preview = Editor.ChildrenOfType<BackingVocalPreview>().Single()).Display != null);
            AddUntilStep("settled in place", () => preview.Scale == Vector2.One && preview.Alpha == 1 && preview.Width == 1 && preview.Display!.BackingVocalText(0).Alpha == 1);
            AddStep("note where the letters and the word are", () => previewed = places(preview.Display!));
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("the editor is back", () => !Editor.PreviewShown && Editor.EditorContent.Alpha == 1);

            AddStep("save", () => Editor.Save());
            AddStep("test play", () => Editor.TestGameplay());
            AddUntilStep("everything is where the preview had it", () => played() is LyricLineDisplay line ? playing = places(line) : playing, () => Is.EqualTo(previewed).Within(1f));

            AddStep("leave it", () => Stack.CurrentScreen.Exit());
            AddUntilStep("back in the editor", () => Editor.IsCurrentScreen());
            AddStep("scaling back to normal", () =>
            {
                foreach (var setting in new[] { OsuSetting.UIScale, OsuSetting.ScalingSizeX, OsuSetting.ScalingSizeY })
                    settings.GetBindable<float>(setting).SetDefault();

                settings.SetValue(OsuSetting.Scaling, ScalingMode.Off);
            });

            // On screen, from the left: the line's first letter, its last, and the word.
            static float[] places(LyricLineDisplay display) => new[]
            {
                display.CellScreenPosition(0).X,
                display.CellScreenPosition(display.Line.Cells.Count - 1).X,
                display.BackingVocalText(0).ToScreenSpace(display.BackingVocalText(0).OriginPosition).X,
            };
        }

        private LyricTimeline? strip() => Editor.ChildrenOfType<LyricTimeline>().SingleOrDefault();

        private TypeBeatHitObject? lineObject() => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().SingleOrDefault();

        private osu.Framework.Graphics.Drawable anchor() => strip()!.BackingAnchorOf(lineObject()!, 0);

        private Vector2 anchorSeenAt;
        private int anchorSeenTimes;

        // On the strip and unmoved for a few frames: the strip has scrolled to it and the interface has finished scaling.
        private bool anchorAtRest()
        {
            var at = anchor().ScreenSpaceDrawQuad.Centre;

            anchorSeenTimes = Vector2.Distance(at, anchorSeenAt) < 0.01f ? anchorSeenTimes + 1 : 0;
            anchorSeenAt = at;

            return anchorSeenTimes > 5 && strip()!.ScreenSpaceDrawQuad.Contains(at) && anchor().Alpha > 0;
        }

        private LyricLineDisplay? played() => (Stack.CurrentScreen as EditorPlayer)?.ChildrenOfType<LyricLineDisplay>().FirstOrDefault(d => d.IsLoaded && d.Line.Source.StartTime == line_start);

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var ruleset = database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var info = manager.CreateNew(ruleset, API.LocalUser.Value).BeatmapInfo;
            info.Metadata.AudioFile = "audio.wav";

            using (var audio = new MemoryStream(silence(60)))
                manager.AddFile(info.BeatmapSet!, audio, "audio.wav");

            var map = new TypeBeatBeatmap { BeatmapInfo = info };
            map.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = line_start,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "hello there",
                    StartTime = line_start,
                    EndTime = 9000,
                    SingEndTime = 8000,
                    Units = new[]
                    {
                        new TimedUnit { Text = "hello", StartTime = line_start, EndTime = 4000, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "there", StartTime = 4000, EndTime = 8000, Source = TimingSource.Explicit },
                    },
                    BackingVocals = new[] { new BackingVocal("ooh", 3800, 4400) },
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
