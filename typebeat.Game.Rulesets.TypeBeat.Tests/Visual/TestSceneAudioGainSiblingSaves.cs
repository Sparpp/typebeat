// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.IO;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Releasing the audio gain bar saves the open difficulty on the update thread and every sibling in the
    /// background, one release after another: whatever the order the saves finish in, every difficulty's file
    /// ends on the last gain released, every row still resolves its file, and the editor's own graph takes the
    /// siblings' new files so its next save does not write the old ones back.
    /// </summary>
    public partial class TestSceneAudioGainSiblingSaves : EditorTestScene
    {
        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        /// <summary>Every difficulty of the fixture, the opened one first.</summary>
        private Guid[] ids = Array.Empty<Guid>();

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        /// <summary>Three difficulties of ten lines, the editor opened on the second.</summary>
        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var ruleset = database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var first = manager.CreateNew(ruleset, API.LocalUser.Value);
            Guid firstId = first.BeatmapInfo.ID;

            var content = new TypeBeatBeatmap { BeatmapInfo = first.BeatmapInfo };

            for (int i = 0; i < 10; i++)
            {
                double start = 1000 + 2000 * i;
                var line = new LyricLine
                {
                    RawText = "over there", StartTime = start, EndTime = start + 2000, SingEndTime = start + 2000,
                    Units = new[]
                    {
                        new TimedUnit { Text = "over", StartTime = start, EndTime = start + 1000, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "there", StartTime = start + 1000, EndTime = start + 2000, Source = TimingSource.Explicit },
                    },
                };
                content.HitObjects.Add(new TypeBeatHitObject { StartTime = start, LineIndex = i, Line = line, Granularity = TimingGranularity.Word });
            }

            manager.Save(first.BeatmapInfo, content);

            var setOrder = new List<Guid> { firstId };

            for (int i = 0; i < 2; i++)
                setOrder.Add(manager.CopyExistingDifficulty(reload(firstId).BeatmapSetInfo, reload(firstId)).BeatmapInfo.ID);

            ids = setOrder.Skip(1).Take(1).Concat(setOrder.Where(id => id != setOrder[1])).ToArray();
            return reload(ids[0]);
        }

        [Test]
        public void OneReleaseWritesEveryDifficulty()
        {
            showSetup();

            AddStep("release the bar at 150%", () => gainBar().Current.Value = 1.5);
            waitForSiblingSaves();

            AddAssert("every file carries the gain", () => ids.All(id => savedGain(id) == 1.5));
            AddAssert("every row carries the gain", () => ids.All(id => savedRow(id).Metadata.AudioGain == 1.5));
            AddAssert("every row still resolves its file", () => ids.All(rowResolvesItsFile));
        }

        [Test]
        public void TheLastOfTwoQuickReleasesWins()
        {
            var earlierSave = new TaskCompletionSource();

            showSetup();

            AddStep("release twice while an earlier save is still running", () =>
            {
                typeof(ResourcesSection).GetField("siblingGainSaves", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                                        .SetValue(null, earlierSave.Task);

                try
                {
                    gainBar().Current.Value = 1.5;
                    gainBar().Current.Value = 2;
                    Assert.That(resources().LastSiblingGainSave.Wait(TimeSpan.FromSeconds(3)), Is.False, "the saves did not wait for the earlier one");
                }
                finally
                {
                    earlierSave.SetResult();
                }
            });
            waitForSiblingSaves();

            AddAssert("every file carries the second gain", () => ids.All(id => savedGain(id) == 2));
            AddAssert("every row still resolves its file", () => ids.All(rowResolvesItsFile));
        }

        /// <summary>
        /// The one window the background leaves: an editor save between a sibling's background write and the
        /// update thread taking its new file into the graph, whose copies still name the old, deleted files.
        /// Forced here by waiting for the writes inside the step and saving before the frame ends.
        /// </summary>
        [Test]
        public void AnEditorSaveInsideTheWindowKeepsTheNewFiles()
        {
            (double, double, double, int)[] before = null!;

            showSetup();
            AddStep("remember the figures", () => before = ids.Select(figures).ToArray());
            AddAssert("there are some", () => before.All(f => f.Item1 > 0 && f.Item2 > 0 && f.Item3 > 0 && f.Item4 == 10));

            AddStep("release, wait for the writes, save the editor at once", () =>
            {
                gainBar().Current.Value = 1.5;
                Assert.That(resources().LastSiblingGainSave.Wait(TimeSpan.FromSeconds(30)), Is.True, "background saves did not finish");
                Editor.Save();

                // Checked inside the same frame: the update thread takes the new files at the start of the next one.
                Assert.That(ids.All(rowResolvesItsFile), Is.True, "the save wrote a stale hash back");
                Assert.That(ids.Skip(1).Any(id => Beatmap.Value.BeatmapSetInfo.Beatmaps.Single(b => b.ID == id).Hash != savedRow(id).Hash), Is.True, "the save was not inside the window");
            });

            waitForSiblingSaves();

            AddAssert("every file carries the gain", () => ids.All(id => savedGain(id) == 1.5));
            AddAssert("every row keeps its figures", () => ids.Select(figures), () => Is.EqualTo(before));

            AddStep("save the editor again", () => Editor.Save());
            AddAssert("and it keeps them", () => ids.All(rowResolvesItsFile) && ids.All(id => savedGain(id) == 1.5));
        }

        /// <summary>
        /// The queue runs as one of realm's pending async operations, which realm's disposal on exit waits for,
        /// so quitting while siblings are still being written does not cut the later ones off.
        /// </summary>
        [Test]
        public void TheQueueIsAPendingRealmOperation()
        {
            showSetup();

            AddStep("release the bar", () =>
            {
                gainBar().Current.Value = 1.5;
                Assert.That(pendingRealmOperations(), Is.GreaterThan(0), "the sibling saves are not tracked by realm");
            });
            waitForSiblingSaves();
        }

        /// <summary>The set is read again for the new editor while the siblings are still being written.</summary>
        [Test]
        public void AReloadRightAfterAReleaseKeepsEveryDifficulty()
        {
            Editor before = null!;
            Task saves = null!;

            showSetup();

            AddStep("release the bar several times and reload the editor", () =>
            {
                before = Editor;

                for (int i = 1; i <= 8; i++)
                    gainBar().Current.Value = 1 + 0.1 * i;

                saves = resources().LastSiblingGainSave;
                Editor.SaveAndReload(withDialog: false);
            });
            AddUntilStep("a new editor is open", () => Editor != before && Editor.ReadyForUse);
            AddUntilStep("background saves done", () => saves.IsCompleted);

            AddStep("save the new editor", () => Editor.Save());
            AddAssert("every row still resolves its file", () => ids.All(rowResolvesItsFile));
            AddAssert("every file carries the gain", () => ids.All(id => savedGain(id) == 1.8));
        }

        /// <summary>A sibling save that read its difficulty before the picture changed must not write the old one back after it.</summary>
        [Test]
        public void APictureChosenRightAfterAReleaseStays()
        {
            string picture = null!;

            showSetup();

            AddStep("release several times, choose a picture at once", () =>
            {
                for (int i = 1; i <= 8; i++)
                    gainBar().Current.Value = 1 + 0.1 * i;

                picture = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
                using (var image = new Image<Rgba32>(4, 4, new Rgba32(255, 0, 0)))
                    image.SaveAsPng(picture);

                Assert.That(resources().ChangeBackgroundImage(new System.IO.FileInfo(picture), true), Is.True);
            });
            waitForSiblingSaves();

            AddAssert("every row names it", () => ids.All(id => savedRow(id).Metadata.BackgroundFile == "bg.png"));
            AddAssert("every file names it", () => ids.All(id => savedMap(id).BeatmapInfo.Metadata.BackgroundFile == "bg.png"));
            AddAssert("every file carries the last gain", () => ids.All(id => savedGain(id) == 1.8));
            AddStep("clean up", () => File.Delete(picture));
        }

        private int pendingRealmOperations()
            => ((System.Threading.CountdownEvent)typeof(RealmAccess).GetField("pendingAsyncOperations", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                                                                  .GetValue(database)!).CurrentCount;

        private void showSetup()
        {
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("resources ready", () => Editor.ChildrenOfType<ResourcesSection>().Any());
        }

        /// <summary>The background writes done, and the editor's graph holding each sibling's current file.</summary>
        private void waitForSiblingSaves()
        {
            AddUntilStep("background saves done", () => resources().LastSiblingGainSave.IsCompleted);
            AddUntilStep("editor graph took the new files", () => ids.Skip(1).All(id =>
                Beatmap.Value.BeatmapSetInfo.Beatmaps.Single(b => b.ID == id).Hash == savedRow(id).Hash && rowResolvesItsFile(id)));
        }

        private ResourcesSection resources() => Editor.ChildrenOfType<ResourcesSection>().Single();

        private FormSliderBar<double> gainBar() => resources().ChildrenOfType<FormSliderBar<double>>().Single(s => s.Caption.ToString() == "Audio gain");

        private BeatmapInfo savedRow(Guid id) => database.Run(r => r.Find<BeatmapInfo>(id)!.Detach());

        private (double, double, double, int) figures(Guid id)
        {
            var row = savedRow(id);
            return (row.StarRating, row.TargetWpm, row.Length, row.TotalObjectCount);
        }

        // Read on the managed row: a detached set carries no files to resolve against.
        private bool rowResolvesItsFile(Guid id) => database.Run(r => r.Find<BeatmapInfo>(id)!.File != null);

        private WorkingBeatmap reload(Guid id)
        {
            var info = database.Run(r => r.Find<BeatmapInfo>(id)!.Detach());
            ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
            return manager.GetWorkingBeatmap(info);
        }

        /// <summary>The gain the difficulty's .osu file itself states, decoded from what was written.</summary>
        private double savedGain(Guid id) => savedMap(id).BeatmapInfo.Metadata.AudioGain;

        private Beatmap savedMap(Guid id)
        {
            var working = reload(id);
            using var stream = working.GetStream(working.BeatmapSetInfo.GetPathForFile(working.BeatmapInfo.Path!));
            using var reader = new LineBufferedReader(stream);
            return Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
        }
    }
}
