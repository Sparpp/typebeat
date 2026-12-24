// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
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
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// What <see cref="BeatmapManager"/> leaves in a set's files when a save fails.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneBeatmapManagerFiles : OsuTestScene
    {
        private BeatmapManager beatmaps = null!;

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            LyricBeatmapDecoder.Register();
            beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default);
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

        private Guid createSet()
        {
            var ruleset = Realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var working = beatmaps.CreateNew(ruleset, new APIUser { Username = "mapper" });
            working.Metadata.Title = Guid.NewGuid().ToString();
            beatmaps.Save(working.BeatmapInfo, new TypeBeatBeatmap { BeatmapInfo = working.BeatmapInfo });
            return working.BeatmapInfo.ID;
        }

        private string encodedHash(IBeatmap map, BeatmapInfo info)
        {
            map.BeatmapInfo = info;

            using var stream = new MemoryStream();

            using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                TypeBeatBeatmapEncoder.Encode(map, writer);

            return stream.ComputeSHA2Hash();
        }

        private T row<T>(Guid id, Func<BeatmapInfo, T> read) => Realm.Run(r => read(r.Find<BeatmapInfo>(id)!));

        private BeatmapInfo info(Guid id) => row(id, b => b.Detach());

        private WorkingBeatmap reload(Guid id) => beatmaps.GetWorkingBeatmap(info(id), true);
    }
}
