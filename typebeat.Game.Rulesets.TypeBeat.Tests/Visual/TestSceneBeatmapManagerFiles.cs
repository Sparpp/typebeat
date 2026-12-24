// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Models;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// What <see cref="BeatmapManager"/> leaves in a set's files when a save fails and when a difficulty is deleted.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneBeatmapManagerFiles : OsuTestScene
    {
        private BeatmapManager beatmaps = null!;
        private BeatmapUpdater gameUpdater = null!;

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio, BeatmapDifficultyCache difficultyCache)
        {
            LyricBeatmapDecoder.Register();
            beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default);
            gameUpdater = new BeatmapUpdater(beatmaps, difficultyCache, API, LocalStorage);
        }

        /// <summary>
        /// A full disk or a locked file once left the editor's copy of the map with the hash of the file that was never stored,
        /// and every later save was refused for a difficulty name already used.
        /// </summary>
        [Test]
        public void TestAMapCanBeSavedAfterAFailedSave() => AddStep("save, fail to save, save", () =>
        {
            Guid id = createSet();
            var working = reload(id);
            var map = (Beatmap)working.Beatmap;

            working.Metadata.Tags = "changed";

            // A folder where the store wants to write the new file.
            string blocked = LocalStorage.GetFullPath(Path.Combine("files", new RealmFile { Hash = encodedHash(map, working.BeatmapInfo) }.GetStoragePath()));
            Directory.CreateDirectory(blocked);

            Assert.That(() => beatmaps.Save(working.BeatmapInfo, map), Throws.Exception);

            Directory.Delete(blocked);
            beatmaps.Save(working.BeatmapInfo, map);

            Assert.That(row(id, b => b.Metadata.Tags), Is.EqualTo("changed"));
            Assert.That(row(id, b => b.BeatmapSet!.Files.Count(f => f.Filename.EndsWith(".osu", StringComparison.Ordinal))), Is.EqualTo(1));
            Assert.That(reload(id).Beatmap.Metadata.Tags, Is.EqualTo("changed"));
        });

        [Test]
        public void TestFilesOnlyADeletedDifficultyUsedGoWithIt() => AddStep("delete a difficulty", () =>
        {
            Guid first = createSet();
            Guid second = copyOf(first);

            addFiles(first, "song.mp3", "other song.mp3", "bg.png", "other bg.png", "notes.txt");
            nameFiles(first, "song.mp3", "bg.png");
            nameFiles(second, "other song.mp3", "other bg.png");

            beatmaps.DeleteDifficultyImmediately(info(second));

            Assert.That(media(first), Is.EquivalentTo(new[] { "song.mp3", "bg.png", "notes.txt" }));
        });

        [Test]
        public void TestFilesAnotherDifficultyUsesStay() => AddStep("delete a difficulty", () =>
        {
            Guid first = createSet();
            Guid second = copyOf(first);

            // The video is the deleted difficulty's song, and only a video to the other.
            addFiles(first, "song.mp3", "Shared.png", "clip.mp4");
            nameFiles(first, "song.mp3", "shared.png", video: "clip.mp4");
            nameFiles(second, "clip.mp4", "Shared.png");

            beatmaps.DeleteDifficultyImmediately(info(second));

            Assert.That(media(first), Is.EquivalentTo(new[] { "song.mp3", "Shared.png", "clip.mp4" }));
        });

        /// <summary>
        /// The star rating and the other figures of every difficulty were worked out again on each save, which stopped the editor for
        /// longer with each difficulty in the set.
        /// </summary>
        [Test]
        public void TestASaveProcessesOnlyWhatChanged() => AddStep("save one of four", () =>
        {
            const double rated = 98.7;

            beatmaps.ProcessBeatmap = gameUpdater.Process;
            beatmaps.ProcessSavedBeatmaps = gameUpdater.ProcessDifficulties;

            Guid saved = createSet();
            Guid other = copyOf(saved);
            Guid unprocessed = copyOf(saved);
            Guid empty = copyOf(saved);

            // The set as the editor holds it, older than what is stored of the others since.
            var working = reload(saved);

            Realm.Write(r =>
            {
                r.Find<BeatmapInfo>(saved)!.StarRating = rated;
                r.Find<BeatmapInfo>(other)!.StarRating = rated;
                r.Find<BeatmapInfo>(other)!.TargetWpm = 123;
                r.Find<BeatmapInfo>(other)!.TotalObjectCount = 4;
                r.Find<BeatmapInfo>(other)!.Metadata.LyricFont = "since then";
                r.Find<BeatmapInfo>(unprocessed)!.StarRating = rated;
                r.Find<BeatmapInfo>(unprocessed)!.TargetWpm = StoredBeatmapFacts.UNPROCESSED;
                r.Find<BeatmapInfo>(unprocessed)!.TotalObjectCount = 4;
                r.Find<BeatmapInfo>(empty)!.StarRating = rated;
                r.Find<BeatmapInfo>(empty)!.TotalObjectCount = 0;
            });

            // As the setup screen does before it saves.
            working.BeatmapSetInfo.Beatmaps.Single(b => b.ID == other).Metadata.AudioGain = 0.5;

            var siblingBefore = beatmaps.GetWorkingBeatmap(info(other));

            working.Metadata.Tags = "changed";
            beatmaps.Save(working.BeatmapInfo, working.Beatmap);

            Assert.That(row(saved, b => b.StarRating), Is.Not.EqualTo(rated).And.GreaterThanOrEqualTo(0));
            Assert.That(row(other, b => (b.StarRating, b.TargetWpm)), Is.EqualTo((rated, 123)));
            Assert.That(row(other, b => (b.Metadata.LyricFont, b.Metadata.AudioGain)), Is.EqualTo(("since then", 0.5)));
            Assert.That(row(unprocessed, b => b.StarRating), Is.Not.EqualTo(rated).And.GreaterThanOrEqualTo(0));
            Assert.That(row(unprocessed, b => b.TargetWpm), Is.GreaterThanOrEqualTo(0));
            Assert.That(row(empty, b => b.StarRating), Is.Not.EqualTo(rated).And.GreaterThanOrEqualTo(0));

            // Its copy of the set is out of date all the same.
            Assert.That(beatmaps.GetWorkingBeatmap(info(other)), Is.Not.SameAs(siblingBefore));

            beatmaps.ProcessBeatmap = null;
            beatmaps.ProcessSavedBeatmaps = null;
        });

        private Guid createSet()
        {
            var ruleset = Realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var working = beatmaps.CreateNew(ruleset, new APIUser { Username = "mapper" });
            working.Metadata.Title = Guid.NewGuid().ToString();
            beatmaps.Save(working.BeatmapInfo, new TypeBeatBeatmap { BeatmapInfo = working.BeatmapInfo });
            return working.BeatmapInfo.ID;
        }

        private Guid copyOf(Guid id)
        {
            var working = reload(id);
            return beatmaps.CopyExistingDifficulty(working.BeatmapSetInfo, working).BeatmapInfo.ID;
        }

        private void addFiles(Guid id, params string[] names)
        {
            foreach (string name in names)
                beatmaps.AddFile(info(id).BeatmapSet!, new MemoryStream(Encoding.UTF8.GetBytes(name)), name);
        }

        private void nameFiles(Guid id, string audio, string background, string? video = null)
        {
            var working = reload(id);
            working.Metadata.AudioFile = audio;
            working.Metadata.BackgroundFile = background;

            var storyboard = new Storyboard();
            if (video != null)
                storyboard.GetLayer("Video").Add(new StoryboardVideo(StoryboardElementSource.Beatmap, video, 0));

            beatmaps.Save(working.BeatmapInfo, working.Beatmap, storyboard: storyboard);
        }

        private string encodedHash(IBeatmap map, BeatmapInfo info)
        {
            map.BeatmapInfo = info;

            using var stream = new MemoryStream();

            using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                TypeBeatBeatmapEncoder.Encode(map, writer);

            return stream.ComputeSHA2Hash();
        }

        private IEnumerable<string> media(Guid id) => row(id, b => b.BeatmapSet!.Files.Select(f => f.Filename).Where(f => !f.EndsWith(".osu", StringComparison.Ordinal)).ToArray());

        private T row<T>(Guid id, Func<BeatmapInfo, T> read) => Realm.Run(r => read(r.Find<BeatmapInfo>(id)!));

        private BeatmapInfo info(Guid id) => row(id, b => b.Detach());

        private WorkingBeatmap reload(Guid id) => beatmaps.GetWorkingBeatmap(info(id), true);
    }
}
