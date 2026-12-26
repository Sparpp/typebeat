// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>What a player chose for a map is still there after the map is updated.</summary>
    [TestFixture]
    public class UpdateKeepsUserDataTest
    {
        private static readonly DateTimeOffset played = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        private string directory = null!;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "typebeat-update-user-data-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            LyricBeatmapDecoder.Register();
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(directory, true); } catch { }
        }

        [Test]
        public async Task ChoicesSurviveAnUpdate()
        {
            var set = await update(new[] { ("Easy", "hello world"), ("Normal", "hello world again"), ("Hard", "good night") },
                new[] { ("Easy", "hello world"), ("Normal", "hello world again"), ("Hard", "good nights") }, hidden: "Easy").ConfigureAwait(false);

            Assert.That(set.IntroPoolInclusion, Is.False);
            Assert.That(set.AlignerVocalMode, Is.EqualTo(AlignerVocalMode.Estimated));

            foreach (var beatmap in set.Beatmaps)
            {
                Assert.That(beatmap.Hidden, Is.EqualTo(beatmap.DifficultyName == "Easy"), beatmap.DifficultyName);
                Assert.That(beatmap.LastPlayed, Is.EqualTo(played), beatmap.DifficultyName);
                Assert.That(beatmap.EditorTimestamp, Is.EqualTo(1500), beatmap.DifficultyName);
                // Hard's file changed, so its timing may have moved.
                Assert.That(beatmap.UserSettings.Offset, Is.EqualTo(beatmap.DifficultyName == "Hard" ? 0 : 35), beatmap.DifficultyName);
            }
        }

        [Test]
        public async Task AnUpdateNeverLeavesEveryDifficultyHidden()
        {
            var set = await update(new[] { ("Easy", "hello world"), ("Hard", "good night") }, new[] { ("Easy", "hello world") }, hidden: "Easy").ConfigureAwait(false);

            Assert.That(set.Beatmaps.Single().Hidden, Is.False);
        }

        private async Task<BeatmapSetInfo> update((string name, string text)[] before, (string name, string text)[] after, string hidden)
        {
            using var context = new SynchronousRealmTestContext();
            var storage = new NativeStorage(Path.Combine(directory, "data"));

            using var realm = new RealmAccess(storage, "client.realm");
            realm.Write(r => r.Add(new RulesetInfo("typebeat", "type!beat", "typebeat.Game.Rulesets.TypeBeat.TypeBeatRuleset, typebeat.Game.Rulesets.TypeBeat", 0) { Available = true }));

            var importer = new BeatmapImporter(storage, realm);
            Assert.That(await importer.Import(new ImportTask(makePackage("old.typb", before))).ConfigureAwait(false), Is.Not.Null);

            realm.Write(r =>
            {
                var set = r.All<BeatmapSetInfo>().Single();
                set.IntroPoolInclusion = false;
                set.AlignerVocalMode = AlignerVocalMode.Estimated;

                foreach (var beatmap in set.Beatmaps)
                {
                    beatmap.UserSettings.Offset = 35;
                    beatmap.LastPlayed = played;
                    beatmap.EditorTimestamp = 1500;
                    beatmap.Hidden = beatmap.DifficultyName == hidden;
                }
            });

            var original = realm.Run(r => r.All<BeatmapSetInfo>().Single().Detach());
            Assert.That(await importer.ImportAsUpdate(new ProgressNotification(), new ImportTask(makePackage("new.typb", after)), original).ConfigureAwait(false), Is.Not.Null);

            return realm.Run(r =>
            {
                var set = r.All<BeatmapSetInfo>().ToList().Single(s => !s.DeletePending);
                var detached = set.Detach();
                // Neither is copied when detaching.
                detached.IntroPoolInclusion = set.IntroPoolInclusion;
                detached.AlignerVocalMode = set.AlignerVocalMode;
                return detached;
            });
        }

        private string makePackage(string name, (string name, string text)[] difficulties)
        {
            string path = Path.Combine(directory, name);

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

            for (int i = 0; i < difficulties.Length; i++)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"Synth Rider - Neon Nights (mapper) [{difficulties[i].name}].osu").Open(), new UTF8Encoding(false));
                writer.Write(encode(difficulties[i].name, 11 + i, difficulties[i].text));
            }

            using (var writer = new StreamWriter(zip.CreateEntry("audio.mp3").Open()))
                writer.Write("fake audio");

            return path;
        }

        private static string encode(string difficulty, int onlineId, string text)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.BeatmapInfo.DifficultyName = difficulty;
            beatmap.BeatmapInfo.OnlineID = onlineId;
            beatmap.Metadata.Artist = "Synth Rider";
            beatmap.Metadata.Title = "Neon Nights";
            beatmap.Metadata.AudioFile = "audio.mp3";

            var line = new LyricLine
            {
                RawText = text,
                StartTime = 1000,
                EndTime = 4000,
                SingEndTime = 4000,
                Units = text.Split(' ').Select((word, i) => new TimedUnit { Text = word, StartTime = 1000 + i * 900, EndTime = 1900 + i * 900, Source = TimingSource.Explicit }).ToArray(),
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });

            var sb = new StringBuilder();
            using (var sw = new StringWriter(sb))
                TypeBeatBeatmapEncoder.Encode(beatmap, null, sw);
            return sb.ToString();
        }
    }
}
