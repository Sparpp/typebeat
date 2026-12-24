// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A signed-in player's map keeps its online id when a lookup gets no answer from the server (it is restarting, limiting requests or
    /// not reachable), so that a later lookup can go on from there. Only the server's own "not found" unlinks it.
    /// </summary>
    [TestFixture]
    public class FailedMetadataLookupTest
    {
        private const int set_id = 7;
        private const int beatmap_id = 1001;

        private string directory = null!;
        private NativeStorage storage = null!;
        private SynchronousRealmTestContext context = null!;
        private RealmAccess realm = null!;
        private BeatmapUpdaterMetadataLookup lookup = null!;
        private BeatmapImporter importer = null!;

        // What the server answers a lookup with; null for the map.
        private Exception? failure;

        private readonly List<(int id, string? file)> asked = new List<(int, string?)>();
        private Action? whileAsked;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "typebeat-failed-lookup-" + Guid.NewGuid().ToString("N"));
            storage = new NativeStorage(directory);
            failure = null;
            asked.Clear();
            whileAsked = null;
            LyricBeatmapDecoder.Register();

            context = new SynchronousRealmTestContext();
            realm = new RealmAccess(storage, "client.realm");
            realm.Write(r => r.Add(new RulesetInfo("typebeat", "type!beat", "typebeat.Game.Rulesets.TypeBeat.TypeBeatRuleset, typebeat.Game.Rulesets.TypeBeat", 0) { Available = true }));

            var api = new DummyAPIAccess
            {
                HandleRequest = req =>
                {
                    if (req is not GetBeatmapRequest get)
                        return false;

                    asked.Add((get.OnlineID, get.Filename));
                    whileAsked?.Invoke();

                    if (failure != null)
                        get.Fail(failure);
                    else
                        get.TriggerSuccess(new APIBeatmap { OnlineID = beatmap_id, OnlineBeatmapSetID = set_id, Checksum = "online", Status = BeatmapOnlineStatus.Ranked, LastUpdated = DateTimeOffset.Now });

                    return true;
                }
            };

            lookup = new BeatmapUpdaterMetadataLookup(api, storage);
            importer = new BeatmapImporter(storage, realm)
            {
                LookUpMetadata = (set, scope) => lookup.LookUpAhead(set, scope == MetadataLookupScope.OnlineFirst),
                ProcessBeatmap = (set, scope) => lookup.Update(set, scope == MetadataLookupScope.OnlineFirst),
            };
        }

        [TearDown]
        public void TearDown()
        {
            lookup.Dispose();
            realm.Dispose();
            context.Dispose();

            try { Directory.Delete(directory, true); } catch { }
        }

        private static readonly Exception[] no_answer =
        {
            new WebException("BadGateway"),
            new WebException("TooManyRequests"),
            new WebException("timeout", WebExceptionStatus.Timeout),
        };

        [TestCaseSource(nameof(no_answer))]
        public async Task AnInstalledMapKeepsItsOnlineId(Exception noAnswer)
        {
            await importer.Import(new ImportTask(package("one", (beatmap_id, "Normal")))).ConfigureAwait(false);
            assertLinked("one");

            failure = noAnswer;
            realm.Write(r => lookup.Update(current(r), true));
            assertLinked("one");

            failure = new APIException("not found", null, HttpStatusCode.NotFound);
            realm.Write(r => lookup.Update(current(r), true));
            Assert.That(realm.Run(r => current(r).Beatmaps.Single().OnlineID), Is.EqualTo(-1), "the server's own not found unlinks it");
        }

        /// <summary>The server can take seconds, and every other write waits for the one of the import.</summary>
        [Test]
        public async Task OtherWritesGoOnWhileTheServerIsAsked()
        {
            var writes = new List<bool>();
            whileAsked = () => writes.Add(Task.Run(() => realm.Write(_ => { })).Wait(3000));

            await importer.Import(new ImportTask(package("one", (beatmap_id, "Normal"), (beatmap_id + 1, "Hard")))).ConfigureAwait(false);

            Assert.That(writes, Is.EqualTo(new[] { true, true }), "asked once for each difficulty, with the database free");
            Assert.That(asked, Is.EqualTo(new[] { (beatmap_id, "Normal.osu"), (beatmap_id + 1, "Hard.osu") }));
            Assert.That(realm.Run(r => current(r).Beatmaps.Count(b => b.OnlineMD5Hash == "online")), Is.GreaterThan(0), "the answers are used");
        }

        /// <summary>A map that is here already is kept as it is.</summary>
        [Test]
        public async Task ImportingTheSameMapAgainAsksNothing()
        {
            string file = package("one", (beatmap_id, "Normal"));
            string again = file + ".typb";
            File.Copy(file, again);

            await importer.Import(new ImportTask(file)).ConfigureAwait(false);
            Assert.That(asked, Has.Count.EqualTo(1));

            await importer.Import(new ImportTask(again)).ConfigureAwait(false);
            Assert.That(asked, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task ADownloadedMapKeepsItsOnlineId()
        {
            failure = no_answer[0];
            await importer.Import(new ImportTask(package("one", (beatmap_id, "Normal")))).ConfigureAwait(false);

            assertLinked("one");
            assertLookedUpAgain();
        }

        [Test]
        public async Task AnUpdatedMapKeepsItsOnlineId()
        {
            await importer.Import(new ImportTask(package("one", (beatmap_id, "Normal")))).ConfigureAwait(false);

            failure = no_answer[0];
            var original = realm.Run(r => current(r).Detach());
            await importer.ImportAsUpdate(new ProgressNotification(), new ImportTask(package("two", (beatmap_id, "Normal"))), original).ConfigureAwait(false);

            assertLinked("two");
            assertLookedUpAgain();
        }

        [Test]
        public async Task IdsTheFilesGetWrongAreStillDropped()
        {
            failure = no_answer[0];

            // The same id on two difficulties.
            await importer.Import(new ImportTask(package("one", (beatmap_id, "Easy"), (beatmap_id, "Hard")))).ConfigureAwait(false);
            Assert.That(realm.Run(r => current(r).Beatmaps.All(b => b.OnlineID == -1)), Is.True);

            // An id another set holds, which stays installed.
            realm.Write(r =>
            {
                current(r).OnlineID = set_id + 1;
                current(r).Beatmaps[0].OnlineID = beatmap_id;
            });
            await importer.Import(new ImportTask(package("two", (beatmap_id, "Normal")))).ConfigureAwait(false);
            Assert.That(realm.Run(r => r.All<BeatmapSetInfo>().ToList().Single(s => s.Metadata.Title == "two").Beatmaps.Single().OnlineID), Is.EqualTo(-1));
            Assert.That(realm.Run(r => r.All<BeatmapInfo>().Where(b => b.OnlineID == beatmap_id).Count()), Is.EqualTo(1));
        }

        private static BeatmapSetInfo current(Realms.Realm r) => r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single();

        private void assertLinked(string title) => realm.Run(r =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(current(r).Metadata.Title, Is.EqualTo(title));
                Assert.That(current(r).OnlineID, Is.EqualTo(set_id));
                Assert.That(current(r).Beatmaps.Single().OnlineID, Is.EqualTo(beatmap_id));
            });
        });

        /// <summary>What the pass at the next start asks for (BackgroundDataStoreProcessor.processOnlineBeatmapSetsWithNoUpdate).</summary>
        private void assertLookedUpAgain() => Assert.That(realm.Run(r => r.All<BeatmapInfo>().Where(b => b.OnlineID > 0 && b.LastOnlineUpdate == null).Count()), Is.EqualTo(1));

        private string package(string title, params (int id, string name)[] difficulties)
        {
            string path = Path.Combine(directory, title + ".typb");

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

            foreach (var (id, name) in difficulties)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{name}.osu").Open());
                writer.Write($"osu file format v14\n\n[General]\nAudioFilename: audio.mp3\nMode: 0\n\n[Metadata]\nTitle:{title}\nArtist:a\nCreator:m\nVersion:{name}\nBeatmapID:{id}\nBeatmapSetID:{set_id}\n");
            }

            using (var writer = new StreamWriter(zip.CreateEntry("audio.mp3").Open()))
                writer.Write("x");

            return path;
        }
    }
}
