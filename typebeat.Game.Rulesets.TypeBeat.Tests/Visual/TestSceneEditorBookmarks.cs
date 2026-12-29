// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The editor's bookmarks are saved with the map, travel in its exported file, and are no change of the map itself.
    /// </summary>
    public partial class TestSceneEditorBookmarks : EditorTestScene
    {
        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        private Guid id;
        private bool reopening;

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            if (reopening)
                return stored();

            var ruleset = database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var created = manager.CreateNew(ruleset, API.LocalUser.Value);
            id = created.BeatmapInfo.ID;

            var map = new TypeBeatBeatmap { BeatmapInfo = created.BeatmapInfo };
            map.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "hello there",
                    StartTime = 1000,
                    EndTime = 4000,
                    SingEndTime = 3500,
                    Units = new[]
                    {
                        new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 2000, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "there", StartTime = 2000, EndTime = 3500, Source = TimingSource.Explicit },
                    },
                },
            });

            manager.Save(created.BeatmapInfo, map);

            database.Write(r =>
            {
                var saved = r.Find<BeatmapInfo>(id)!;
                saved.Status = BeatmapOnlineStatus.Ranked;
                saved.BeatmapSet!.Status = BeatmapOnlineStatus.Ranked;
            });

            return stored();
        }

        [Test]
        public void TestBookmarksAreSavedWithTheMap()
        {
            AddStep("seek to 1500", () => EditorClock.Seek(1500));
            AddUntilStep("there", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(1500));
            AddStep("add a bookmark", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.B);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddAssert("it is there", () => EditorBeatmap.Bookmarks, () => Is.EqualTo(new[] { 1500 }));
            AddAssert("there is something to save", () => Editor.HasUnsavedChanges);

            AddStep("save", () => Editor.Save());
            AddAssert("the stored map has it", () => stored().Beatmap.Bookmarks, () => Is.EqualTo(new[] { 1500 }));
            AddAssert("and is still ranked", () => database.Run(r => r.Find<BeatmapInfo>(id)!.Status), () => Is.EqualTo(BeatmapOnlineStatus.Ranked));

            AddStep("leave", () => Editor.Exit());
            AddUntilStep("left", () => !Editor.IsCurrentScreen());
            AddStep("open it again", () =>
            {
                reopening = true;
                LoadEditor();
                reopening = false;
            });
            AddUntilStep("editor open again", () => Editor.ReadyForUse);
            AddAssert("the bookmark is back", () => EditorBeatmap.Bookmarks, () => Is.EqualTo(new[] { 1500 }));
            AddAssert("nothing to save", () => !Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestBookmarksAreShownOnTheWaveform()
        {
            AddUntilStep("the waveform is there", () => Editor.ChildrenOfType<TimelineBookmarkDisplay>().Any(d => d.IsLoaded));
            AddStep("seek to 1500", () => EditorClock.Seek(1500));
            AddUntilStep("there", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(1500));
            AddAssert("no line", lines, () => Is.Empty);

            AddStep("add a bookmark", () => EditorBeatmap.Bookmarks.Add(1500));
            AddUntilStep("a line at the playhead", () => lines().SingleOrDefault(), () => Is.EqualTo(playhead()).Within(1));
            AddStep("and one after it", () => EditorBeatmap.Bookmarks.Add(2500));
            AddUntilStep("a line to its right", () => lines().Length == 2 && lines()[1] > playhead() + 1);

            AddStep("remove the first", () => EditorBeatmap.Bookmarks.Remove(1500));
            AddUntilStep("only the other is left", () => lines().Length == 1 && lines()[0] > playhead() + 1);

            float[] lines() => Editor.ChildrenOfType<TimelineBookmarkDisplay.BookmarkPiece>().Select(p => p.ScreenSpaceDrawQuad.Centre.X).ToArray();
            float playhead() => Editor.ChildrenOfType<Timeline>().Single().ScreenSpaceDrawQuad.Centre.X;
        }

        [Test]
        public void TestBookmarksTravelInTheExportedFile()
        {
            Task<int[]> imported = null!;

            AddStep("bookmark and save", () =>
            {
                EditorBeatmap.Bookmarks.Add(1500);
                EditorBeatmap.Bookmarks.Add(2500);
                Editor.Save();
            });
            AddStep("export, delete and import", () => imported = Task.Run(async () =>
            {
                var set = database.Run(r => r.Find<BeatmapInfo>(id)!.BeatmapSet!.ToLive(database));

                using var file = new MemoryStream();
                await new BeatmapExporter(storage).ExportToStreamAsync(set, file).ConfigureAwait(false);

                database.Write(r => r.Remove(r.Find<BeatmapSetInfo>(set.ID)!));

                var back = await manager.Import(new ImportTask(new MemoryStream(file.ToArray()), "map.typb")).ConfigureAwait(false);
                return manager.GetWorkingBeatmap(back!.PerformRead(s => s.Beatmaps.Single().Detach())).Beatmap.Bookmarks;
            }));
            AddUntilStep("done", () => imported.IsCompleted);
            AddAssert("the bookmarks came along", () => imported.GetAwaiter().GetResult(), () => Is.EqualTo(new[] { 1500, 2500 }));
        }

        private WorkingBeatmap stored() => manager.GetWorkingBeatmap(database.Run(r => r.Find<BeatmapInfo>(id)!.Detach()), true);
    }
}
