// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Platform;
using Realms;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Metadata;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual.Metadata;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// One account, two devices. Device A submits a set through the editor, device B downloads it through the game,
    /// edits it and submits again, and device A, still holding its own unedited upload, must then be offered UPDATE.
    /// Each device runs the real importer, the real metadata lookup and the real submission exporter; the server is
    /// a stand-in that answers the way the live one does.
    /// </summary>
    [TestFixture]
    public partial class CrossDeviceResubmitUpdateTest
    {
        private const string osu_filename = "Synth Rider - Neon Nights (mapper) [Normal].osu";

        private string directory = null!;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "typebeat-cross-device-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            LyricBeatmapDecoder.Register();
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch
            {
                // a leftover temp directory is not worth failing a test over.
            }
        }

        [Test]
        public async Task ALookupAfterAnotherDeviceResubmitsOffersTheUpdate()
        {
            using var context = new SynchronousRealmTestContext();
            var server = new Server();

            using var a = new Device(Path.Combine(directory, "a"), server);
            using var b = new Device(Path.Combine(directory, "b"), server);
            using var c = new Device(Path.Combine(directory, "c"), server);

            await runScenario(server, a, b, c).ConfigureAwait(false);

            // The metadata lookup an installed set gets again: the startup pass, "Update all beatmaps", an import.
            foreach (var device in new[] { a, c })
            {
                device.MetadataLookup();
                device.Log("after the metadata lookup");
            }

            Assert.Multiple(() =>
            {
                foreach (var device in new[] { a, c })
                {
                    var beatmap = device.Set().Beatmaps.Single();

                    Assert.That(beatmap.OnlineID, Is.EqualTo(Server.BEATMAP_ID), $"{device.Name}: the lookup unlinked the difficulty");
                    Assert.That(beatmap.OnlineMD5Hash, Is.EqualTo(server.CurrentChecksum(Server.BEATMAP_ID)), $"{device.Name}: the lookup did not report B's version");
                    Assert.That(device.Set().AllBeatmapsUpToDate, Is.False, $"{device.Name} is not offered B's version");
                }
            });

            // A accepts the offer: the current package lands and the offer clears.
            await a.ImportAsUpdate(server.Download(Server.SET_ID), $"{Server.SET_ID}.typb", a.Set().ID).ConfigureAwait(false);
            a.Log("after A updates");

            Assert.Multiple(() =>
            {
                Assert.That(a.Set().Beatmaps.Single().MD5Hash, Is.EqualTo(server.CurrentChecksum(Server.BEATMAP_ID)));
                Assert.That(a.Set().AllBeatmapsUpToDate, Is.True);
            });
        }

        [Test]
        public async Task ACopyAnOlderServerUnlinkedRecoversThroughItsFilename()
        {
            using var context = new SynchronousRealmTestContext();
            var server = new Server();

            using var a = new Device(Path.Combine(directory, "a"), server);
            using var b = new Device(Path.Combine(directory, "b"), server);
            using var c = new Device(Path.Combine(directory, "c"), server);

            await runScenario(server, a, b, c).ConfigureAwait(false);

            // What every lookup of an outdated copy did before: a 404 for the old checksum, and the copy unlinked.
            server.ChecksumOrIdOnly = true;
            a.MetadataLookup();
            a.Log("after a lookup against the older server");

            Assert.Multiple(() =>
            {
                Assert.That(a.Set().Beatmaps.Single().OnlineID, Is.EqualTo(-1));
                Assert.That(a.Set().AllBeatmapsUpToDate, Is.True, "unlinked, the copy reads as up to date");
            });

            server.ChecksumOrIdOnly = false;
            a.MetadataLookup();
            a.Log("after a lookup against the current server");

            Assert.Multiple(() =>
            {
                var beatmap = a.Set().Beatmaps.Single();

                Assert.That(a.LastLookupOnlineID, Is.LessThanOrEqualTo(0), "an unlinked copy sends no online id");
                Assert.That(beatmap.OnlineID, Is.EqualTo(Server.BEATMAP_ID), "found again by its filename");
                Assert.That(beatmap.OnlineMD5Hash, Is.EqualTo(server.CurrentChecksum(Server.BEATMAP_ID)));
                Assert.That(a.Set().AllBeatmapsUpToDate, Is.False, "and offered B's version");
            });
        }

        [Test]
        public async Task AFilenameTwoLiveDifficultiesShareIsSettledByTheOnlineID()
        {
            using var context = new SynchronousRealmTestContext();
            var server = new Server();

            using var a = new Device(Path.Combine(directory, "a"), server);
            using var b = new Device(Path.Combine(directory, "b"), server);
            using var c = new Device(Path.Combine(directory, "c"), server);

            await runScenario(server, a, b, c).ConfigureAwait(false);

            // The same mapper's second live set of the song, with a difficulty of the same name.
            server.AddLiveDifficulty(setId: Server.SET_ID + 1, id: Server.BEATMAP_ID + 100, filename: a.Set().Beatmaps.Single().Path!);

            a.MetadataLookup();
            a.Log("after the metadata lookup");

            Assert.Multiple(() =>
            {
                var beatmap = a.Set().Beatmaps.Single();

                Assert.That(a.LastLookupOnlineID, Is.EqualTo(Server.BEATMAP_ID), "a linked copy sends its online id");
                Assert.That(beatmap.OnlineID, Is.EqualTo(Server.BEATMAP_ID), "the lookup unlinked the difficulty");
                Assert.That(a.Set().OnlineID, Is.EqualTo(Server.SET_ID), "and not moved to the other set");
                Assert.That(beatmap.OnlineMD5Hash, Is.EqualTo(server.CurrentChecksum(Server.BEATMAP_ID)));
                Assert.That(a.Set().AllBeatmapsUpToDate, Is.False);
            });
        }

        [Test]
        public async Task TheChangeFeedOffersTheUploaderTheUpdate_AfterARestart_WithoutASelection()
        {
            using var context = new SynchronousRealmTestContext();
            var server = new Server();

            using var a = new Device(Path.Combine(directory, "a"), server);
            using var b = new Device(Path.Combine(directory, "b"), server);
            using var c = new Device(Path.Combine(directory, "c"), server);

            var feed = a.ListenToChangeFeed();

            await runScenario(server, a, b, c, afterAsSubmission: async () =>
            {
                server.PollChanges();

                // A's game connects once after its own submission, then closes: no position yet, so it asks for the head.
                using var firstLaunch = a.OpenConfig();
                await OnlineMetadataClient.CatchUpAsync(firstLaunch.GetBindable<int>(OsuSetting.BeatmapUpdateQueuePosition), server.ChangesSince, feed.Arrive)
                                          .ConfigureAwait(false);
            }).ConfigureAwait(false);

            // B's upload is announced while A's game is closed: A hears nothing.
            server.PollChanges();
            Assert.That(a.Set().AllBeatmapsUpToDate, Is.True, "nothing has told A yet");

            // A's game starts again and catches up from the position it kept.
            using (var relaunch = a.OpenConfig())
            {
                var position = relaunch.GetBindable<int>(OsuSetting.BeatmapUpdateQueuePosition);
                Assert.That(position.Value, Is.GreaterThan(0), "the first launch kept a position");

                await OnlineMetadataClient.CatchUpAsync(position, server.ChangesSince, feed.Arrive).ConfigureAwait(false);
            }

            a.Log("after the catch-up");

            Assert.Multiple(() =>
            {
                var beatmap = a.Set().Beatmaps.Single();

                Assert.That(beatmap.OnlineMD5Hash, Is.EqualTo(server.CurrentChecksum(Server.BEATMAP_ID)), "the feed's lookup saw B's version");
                Assert.That(a.Set().AllBeatmapsUpToDate, Is.False, "and A is offered it, with no selection and no lookup of its own");
            });
        }

        [Test]
        public async Task TheChangeFeedOffersTheUpdate_ToAGameThatIsRunning()
        {
            using var context = new SynchronousRealmTestContext();
            var server = new Server();

            using var a = new Device(Path.Combine(directory, "a"), server);
            using var b = new Device(Path.Combine(directory, "b"), server);
            using var c = new Device(Path.Combine(directory, "c"), server);

            var aFeed = a.ListenToChangeFeed();
            var cFeed = c.ListenToChangeFeed();

            await runScenario(server, a, b, c, afterAsSubmission: () =>
            {
                server.PollChanges();
                return Task.CompletedTask;
            }).ConfigureAwait(false);

            // The hub's broadcast of B's upload reaches both running games.
            var told = server.PollChanges();
            Assert.That(told, Is.Not.Null);

            await aFeed.Arrive(told!.BeatmapSetIDs).ConfigureAwait(false);
            await cFeed.Arrive(told.BeatmapSetIDs).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(a.Set().AllBeatmapsUpToDate, Is.False, "the uploader is offered B's version");
                Assert.That(c.Set().AllBeatmapsUpToDate, Is.False, "and so is any other player holding it");
            });
        }

        [Test]
        public async Task SelectingTheSetOffersTheUpdate()
        {
            using var context = new SynchronousRealmTestContext();
            var server = new Server();

            using var a = new Device(Path.Combine(directory, "a"), server);
            using var b = new Device(Path.Combine(directory, "b"), server);
            using var c = new Device(Path.Combine(directory, "c"), server);

            await runScenario(server, a, b, c).ConfigureAwait(false);

            // Song select's fetch of the selected set, by its online id.
            a.SongSelectFetch(server.SetResponse(Server.SET_ID));
            a.Log("after the song select fetch");

            Assert.That(a.Set().AllBeatmapsUpToDate, Is.False);
        }

        /// <summary>
        /// Edits that went online are no longer local ones: the next upload from the other device is an ordinary update of the
        /// copy they were made in, and nothing asks about overwriting them.
        /// </summary>
        [Test]
        public async Task SubmittedEditsAreNotLocalOnes()
        {
            using var context = new SynchronousRealmTestContext();
            var server = new Server();

            using var a = new Device(Path.Combine(directory, "a"), server);
            using var b = new Device(Path.Combine(directory, "b"), server);
            using var c = new Device(Path.Combine(directory, "c"), server);

            await runScenario(server, a, b, c).ConfigureAwait(false);

            // A holds the outdated version and edits it: an update would take the edit.
            a.EditAndSave(encode("hello again", onlineId: Server.BEATMAP_ID, onlineSetId: Server.SET_ID));
            a.MetadataLookup();

            Assert.That(a.Set().AllBeatmapsUpToDate, Is.False);
            Assert.That(a.Set().HasLocalEdits, Is.True);

            // It submits that instead.
            var put = server.PutBeatmapSet(Server.SET_ID, new[] { Server.BEATMAP_ID }, create: 0);
            byte[] upload = await a.Export(a.Set().ID, put).ConfigureAwait(false);
            server.Ingest(Server.SET_ID, upload);
            await a.ImportAsUpdate(upload, $"{Server.SET_ID}.typb", a.Set().ID).ConfigureAwait(false);
            a.MetadataLookup();
            b.MetadataLookup();

            Assert.Multiple(() =>
            {
                Assert.That(a.Set().Beatmaps.Single().LastLocalUpdate, Is.Null);
                Assert.That(a.Set().HasLocalEdits, Is.False);
                Assert.That(b.Set().AllBeatmapsUpToDate, Is.False, "B is offered it");
                Assert.That(b.Set().HasLocalEdits, Is.False, "and what it submitted before is not in the way");
            });
        }

        /// <summary>
        /// A submits from the editor, C downloads that upload, then B (A's account on another device) downloads it,
        /// edits and submits again. A and C are left holding the same, now outdated, version.
        /// </summary>
        private static async Task runScenario(Server server, Device a, Device b, Device c, Func<Task>? afterAsSubmission = null)
        {
            // ---- device A: the editor map, then its submission ----
            await a.Import(package(encode("hello world", onlineId: 0, onlineSetId: -1)), "new.typb").ConfigureAwait(false);
            a.Log("editor map before submission");

            Guid original = a.Set().ID;

            var created = server.PutBeatmapSet(setId: null, keep: Array.Empty<int>(), create: 1);
            a.Write(r => r.Find<BeatmapSetInfo>(original)!.OnlineID = (int)created.BeatmapSetId);

            byte[] uploadA = await a.Export(original, created).ConfigureAwait(false);
            server.Ingest((int)created.BeatmapSetId, uploadA);

            await a.ImportAsUpdate(uploadA, $"{created.BeatmapSetId}.typb", original).ConfigureAwait(false);
            a.Log("after its own submission");

            if (afterAsSubmission != null)
                await afterAsSubmission().ConfigureAwait(false);

            // ---- device C: any other player downloading that upload ----
            await c.Import(server.Download(Server.SET_ID), $"{Server.SET_ID}.typb").ConfigureAwait(false);
            c.Log("after the download");

            Assert.Multiple(() =>
            {
                var uploader = a.Set().Beatmaps.Single();
                var downloader = c.Set().Beatmaps.Single();

                Assert.That(a.Set().OnlineID, Is.EqualTo(Server.SET_ID));
                Assert.That(uploader.OnlineID, Is.EqualTo(Server.BEATMAP_ID));
                Assert.That(uploader.MD5Hash, Is.EqualTo(server.CurrentChecksum(Server.BEATMAP_ID)), "A holds exactly what it uploaded");
                Assert.That(a.Set().AllBeatmapsUpToDate, Is.True);

                // The uploader's copy is linked exactly as a downloader's is.
                Assert.That(downloader.OnlineID, Is.EqualTo(uploader.OnlineID));
                Assert.That(downloader.MD5Hash, Is.EqualTo(uploader.MD5Hash));
                Assert.That(downloader.OnlineMD5Hash, Is.EqualTo(uploader.OnlineMD5Hash));
                Assert.That(downloader.Status, Is.EqualTo(uploader.Status));
                Assert.That(downloader.Path, Is.EqualTo(uploader.Path));
            });

            // ---- device B: download through the game, edit, submit ----
            await b.Import(server.Download(Server.SET_ID), $"{Server.SET_ID}.typb").ConfigureAwait(false);
            b.Log("after the download");

            Assert.Multiple(() =>
            {
                var set = b.Set();
                Assert.That(set.OnlineID, Is.EqualTo(Server.SET_ID));
                Assert.That(set.Beatmaps.Single().OnlineID, Is.EqualTo(Server.BEATMAP_ID), "B carries A's online id");
                Assert.That(set.Beatmaps.Single().MD5Hash, Is.EqualTo(a.Set().Beatmaps.Single().MD5Hash), "and A's md5");
            });

            b.EditAndSave(encode("goodbye world", onlineId: Server.BEATMAP_ID, onlineSetId: Server.SET_ID));
            b.Log("after the edit");

            int[] keep = b.Set().Beatmaps.Where(m => m.OnlineID > 0).Select(m => m.OnlineID).ToArray();
            Assert.That(keep, Is.EqualTo(new[] { Server.BEATMAP_ID }), "B keeps the difficulty it downloaded");

            var updatedPut = server.PutBeatmapSet(Server.SET_ID, keep, create: 0);
            byte[] uploadB = await b.Export(b.Set().ID, updatedPut).ConfigureAwait(false);
            server.Ingest(Server.SET_ID, uploadB);

            await b.ImportAsUpdate(uploadB, $"{Server.SET_ID}.typb", b.Set().ID).ConfigureAwait(false);
            b.Log("after its submission");

            Assert.That(server.CurrentChecksum(Server.BEATMAP_ID), Is.Not.EqualTo(a.Set().Beatmaps.Single().MD5Hash), "the server now serves B's version");
            Assert.That(server.LiveIds(Server.SET_ID), Is.EqualTo(new[] { Server.BEATMAP_ID }), "under the same difficulty id");

            a.Log("before its next check");
            c.Log("before its next check");
        }

        // ---- the map ----

        private static byte[] package(string osu)
        {
            using var output = new MemoryStream();

            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                using (var writer = new StreamWriter(zip.CreateEntry(osu_filename).Open(), new UTF8Encoding(false)))
                    writer.Write(osu);

                using (var writer = new StreamWriter(zip.CreateEntry("audio.mp3").Open()))
                    writer.Write("fake audio");
            }

            return output.ToArray();
        }

        private static string encode(string lyric, int onlineId, int onlineSetId)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.BeatmapInfo.DifficultyName = "Normal";
            beatmap.BeatmapInfo.OnlineID = onlineId;
            beatmap.BeatmapInfo.BeatmapSet = new BeatmapSetInfo { OnlineID = onlineSetId };
            beatmap.Metadata.Artist = "Synth Rider";
            beatmap.Metadata.Title = "Neon Nights";
            beatmap.Metadata.Author = new RealmUser { Username = "mapper" };
            beatmap.Metadata.AudioFile = "audio.mp3";

            string[] words = lyric.Split(' ');

            var line = new LyricLine
            {
                RawText = lyric,
                StartTime = 1000,
                EndTime = 3000,
                SingEndTime = 2800,
                Units = new[]
                {
                    new TimedUnit { Text = words[0], StartTime = 1000, EndTime = 1900, Source = TimingSource.Explicit },
                    new TimedUnit { Text = words[1], StartTime = 1900, EndTime = 2800, Source = TimingSource.Explicit },
                },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = line.StartTime,
                LineIndex = 0,
                Line = line,
                Granularity = TimingGranularity.Word,
            });

            var sb = new StringBuilder();
            using (var sw = new StringWriter(sb))
                TypeBeatBeatmapEncoder.Encode(beatmap, null, sw);
            return sb.ToString();
        }

        // ---- the server ----

        /// <summary>
        /// Answers as typebeat-web does: BSS keeps the difficulty ids the client keeps and overwrites the row's
        /// checksum in place on every upload; <c>beatmaps/lookup</c> resolves the current checksum, then the one live
        /// difficulty with that filename, then the live difficulty with that id (Endpoints/BeatmapLookupEndpoints.cs);
        /// the set GET serves the live difficulties with their current checksums.
        /// </summary>
        private class Server
        {
            public const int SET_ID = 7;
            public const int BEATMAP_ID = 11;

            /// <summary>The lookup before osu-web's order was restored: the checksum, or the id when no checksum is sent.</summary>
            public bool ChecksumOrIdOnly;

            private readonly Dictionary<int, Row> rows = new Dictionary<int, Row>();
            private readonly Dictionary<int, byte[]> packages = new Dictionary<int, byte[]>();
            private DateTimeOffset setUpdated = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            private bool published;

            private class Row
            {
                public int SetId = SET_ID;
                public string Checksum = string.Empty;
                public string? Filename;
            }

            public PutBeatmapSetResponse PutBeatmapSet(int? setId, int[] keep, int create)
            {
                if (setId != null)
                {
                    foreach (var (id, row) in rows.Where(r => r.Value.SetId == setId))
                    {
                        if (!keep.Contains(id))
                            row.Filename = null;
                    }
                }

                var newIds = new List<uint>();

                for (int i = 0; i < create; i++)
                {
                    int id = rows.Count == 0 ? BEATMAP_ID : rows.Keys.Max() + 1;
                    rows[id] = new Row { Checksum = Guid.NewGuid().ToString("N") };
                    newIds.Add((uint)id);
                }

                bump();

                return new PutBeatmapSetResponse
                {
                    BeatmapSetId = SET_ID,
                    BeatmapIds = newIds.Concat(keep.Select(k => (uint)k)).ToArray(),
                };
            }

            /// <summary>The change feed's rows, the queue position being the index plus one (every version cut writes one).</summary>
            private readonly List<int> changes = new List<int>();

            /// <summary>The position the metadata hub has announced up to.</summary>
            private int feedHead;

            /// <summary>The metadata hub's poll: the sets changed since the last one, as broadcast to every connected game.</summary>
            public BeatmapUpdates? PollChanges()
            {
                if (changes.Count == feedHead)
                    return null;

                var updates = new BeatmapUpdates(changes.Skip(feedHead).Distinct().ToArray(), changes.Count);
                feedHead = changes.Count;
                return updates;
            }

            /// <summary>The metadata hub's GetChangesSince: the head for no position, else the sets changed after it, up to the head.</summary>
            public Task<BeatmapUpdates> ChangesSince(int queueId)
            {
                if (queueId < 0 || queueId >= feedHead)
                    return Task.FromResult(new BeatmapUpdates(Array.Empty<int>(), feedHead));

                return Task.FromResult(new BeatmapUpdates(changes.Skip(queueId).Take(feedHead - queueId).Distinct().ToArray(), feedHead));
            }

            public void Ingest(int setId, byte[] package)
            {
                using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);

                foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)))
                {
                    byte[] content;

                    using (var stream = entry.Open())
                    using (var buffer = new MemoryStream())
                    {
                        stream.CopyTo(buffer);
                        content = buffer.ToArray();
                    }

                    int id = int.Parse(Regex.Match(Encoding.UTF8.GetString(content), @"^BeatmapID:(\d+)", RegexOptions.Multiline).Groups[1].Value);

                    rows[id].Checksum = Convert.ToHexStringLower(MD5.HashData(content));
                    rows[id].Filename = entry.FullName;
                }

                packages[setId] = package;
                changes.Add(setId);
                published = true;
                bump();
            }

            /// <summary>A live difficulty of another set, uploaded elsewhere.</summary>
            public void AddLiveDifficulty(int setId, int id, string filename)
                => rows[id] = new Row { SetId = setId, Checksum = Guid.NewGuid().ToString("N"), Filename = filename };

            public byte[] Download(int setId) => packages[setId];

            public string CurrentChecksum(int id) => rows[id].Checksum;

            public int[] LiveIds(int setId) => rows.Where(r => r.Value.SetId == setId && r.Value.Filename != null).Select(r => r.Key).ToArray();

            /// <summary>GET beatmaps/lookup.</summary>
            public APIBeatmap? Lookup(string? checksum, int id, string? filename)
            {
                if (!published)
                    return null;

                var found = resolve(checksum, id, filename);

                if (found is not { } row)
                    return null;

                var set = setResponse(row.Value.SetId);
                var beatmap = beatmapResponse(row.Key, row.Value, set);
                beatmap.BeatmapSet = set;
                return beatmap;
            }

            private KeyValuePair<int, Row>? resolve(string? checksum, int id, string? filename)
            {
                if (!string.IsNullOrEmpty(checksum))
                {
                    var current = rows.Where(r => r.Value.Checksum == checksum).ToList();

                    if (current.Count > 0)
                        return current[0];

                    if (ChecksumOrIdOnly)
                        return null;
                }

                if (!ChecksumOrIdOnly && filename != null)
                {
                    var named = rows.Where(r => r.Value.Filename == filename).ToList();

                    if (named.Count == 1)
                        return named[0];
                }

                if (id > 0 && rows.TryGetValue(id, out var byId) && (ChecksumOrIdOnly || byId.Filename != null))
                    return new KeyValuePair<int, Row>(id, byId);

                return null;
            }

            /// <summary>GET beatmapsets/{id}.</summary>
            public APIBeatmapSet SetResponse(int setId)
            {
                var set = setResponse(setId);
                set.Beatmaps = rows.Where(r => r.Value.SetId == setId && r.Value.Filename != null).Select(r => beatmapResponse(r.Key, r.Value, set)).ToArray();
                return set;
            }

            private APIBeatmapSet setResponse(int setId) => new APIBeatmapSet
            {
                OnlineID = setId,
                Status = BeatmapOnlineStatus.Pending,
                LastUpdated = setUpdated,
                Title = "Neon Nights",
                Artist = "Synth Rider",
                FileManifest = SetFileManifest.EMPTY,
            };

            private APIBeatmap beatmapResponse(int id, Row row, APIBeatmapSet set) => new APIBeatmap
            {
                OnlineID = id,
                OnlineBeatmapSetID = row.SetId,
                Status = BeatmapOnlineStatus.Pending,
                Checksum = row.Checksum,
                DifficultyName = "Normal",
                LastUpdated = setUpdated,
                BeatmapSet = set,
            };

            private void bump() => setUpdated = setUpdated.AddHours(1);
        }

        // ---- a device ----

        private class Device : IDisposable
        {
            private readonly Storage storage;
            private readonly RealmAccess realm;
            private readonly BeatmapImporter importer;
            private readonly DummyAPIAccess api;

            public Device(string path, Server server)
            {
                Name = Path.GetFileName(path).ToUpperInvariant();
                storage = new NativeStorage(path);
                realm = new RealmAccess(storage, "client.realm");
                realm.Write(r => r.Add(new RulesetInfo("typebeat", "type!beat", "typebeat.Game.Rulesets.TypeBeat.TypeBeatRuleset, typebeat.Game.Rulesets.TypeBeat", 0) { Available = true }));

                api = new DummyAPIAccess
                {
                    HandleRequest = request =>
                    {
                        if (request is not GetBeatmapRequest lookup)
                            return false;

                        LastLookupOnlineID = lookup.OnlineID;

                        var found = server.Lookup(lookup.MD5Hash, lookup.OnlineID, lookup.Filename);

                        if (found != null)
                            lookup.TriggerSuccess(found);
                        else
                            lookup.TriggerFailure(new WebException(nameof(HttpStatusCode.NotFound)));

                        return true;
                    }
                };

                importer = new BeatmapImporter(storage, realm)
                {
                    // BeatmapUpdater.Process's lookup half, with the live metadata source.
                    ProcessBeatmap = (set, scope) =>
                    {
                        if (scope == MetadataLookupScope.None)
                            return;

                        using var lookup = newLookup();
                        lookup.Update(set, scope == MetadataLookupScope.OnlineFirst);
                    }
                };
            }

            private BeatmapUpdaterMetadataLookup newLookup() => new BeatmapUpdaterMetadataLookup(new APIBeatmapMetadataSource(api), new UnavailableSource());

            public string Name { get; }

            /// <summary>The online id the last <c>beatmaps/lookup</c> carried (none when not positive).</summary>
            public int LastLookupOnlineID { get; private set; }

            public BeatmapSetInfo Set() => realm.Run(r => r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single().Detach());

            public void Write(Action<Realm> action) => realm.Write(action);

            public async Task Import(byte[] package, string filename)
            {
                var imported = await importer.Import(new ImportTask(new MemoryStream(package), filename)).ConfigureAwait(false);
                Assert.That(imported, Is.Not.Null, $"{Name}: the import failed");
            }

            public async Task ImportAsUpdate(byte[] package, string filename, Guid original)
            {
                var updated = await importer.ImportAsUpdate(new ProgressNotification(), new ImportTask(new MemoryStream(package), filename),
                    realm.Run(r => r.Find<BeatmapSetInfo>(original)!.Detach())).ConfigureAwait(false);
                Assert.That(updated, Is.Not.Null, $"{Name}: the update import failed");
            }

            public async Task<byte[]> Export(Guid setId, PutBeatmapSetResponse response)
            {
                using var output = new MemoryStream();
                var live = realm.Run(r => r.Find<BeatmapSetInfo>(setId)!.ToLive(realm));
                await new SubmissionBeatmapExporter(storage, response).ExportToStreamAsync(live, output).ConfigureAwait(false);
                return output.ToArray();
            }

            /// <summary>What <see cref="BeatmapManager"/>'s save does to the row: the file replaced, its hashes, a local edit.</summary>
            public void EditAndSave(string osu)
            {
                var files = new ModelManager<BeatmapSetInfo>(storage, realm);

                realm.Write(r =>
                {
                    var set = r.All<BeatmapSetInfo>().Single(s => !s.DeletePending);
                    var beatmap = set.Beatmaps.Single();
                    var usage = set.Files.Single(f => f.Filename == beatmap.Path);

                    byte[] bytes = new UTF8Encoding(false).GetBytes(osu);

                    files.ReplaceFile(usage, new MemoryStream(bytes), r);

                    beatmap.MD5Hash = Convert.ToHexStringLower(MD5.HashData(bytes));
                    beatmap.Hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    beatmap.LastLocalUpdate = DateTimeOffset.Now;
                    beatmap.Status = BeatmapOnlineStatus.LocallyModified;
                    set.Status = BeatmapOnlineStatus.LocallyModified;
                    set.Hash = importer.ComputeHash(set);
                });
            }

            /// <summary>The metadata lookup an already installed set gets (BeatmapUpdater.Process, online first).</summary>
            public void MetadataLookup()
            {
                realm.Write(r =>
                {
                    using var lookup = newLookup();
                    lookup.Update(r.All<BeatmapSetInfo>().Single(s => !s.DeletePending), preferOnlineFetch: true);
                });
            }

            /// <summary>Song select's set fetch, applied as RealmPopulatingOnlineLookupSource applies it.</summary>
            public void SongSelectFetch(APIBeatmapSet response)
            {
                foreach (var beatmap in response.Beatmaps)
                    beatmap.BeatmapSet = response;

                var apply = typeof(RealmPopulatingOnlineLookupSource).GetMethod("updateRealmBeatmapSet", BindingFlags.NonPublic | BindingFlags.Static)!;
                realm.Write(r => apply.Invoke(null, new object[] { r, response }));
            }

            public void Log(string step)
            {
                var set = Set();
                var b = set.Beatmaps.Single();
                TestContext.Out.WriteLine($"[{Name}, {step}] set OnlineID={set.OnlineID} Status={set.Status} | diff OnlineID={b.OnlineID} Status={b.Status} "
                                          + $"MD5={b.MD5Hash[..8]} OnlineMD5={(b.OnlineMD5Hash.Length > 0 ? b.OnlineMD5Hash[..8] : "(none)")} "
                                          + $"LastOnlineUpdate={b.LastOnlineUpdate?.ToString("u") ?? "null"} MatchesOnlineVersion={b.MatchesOnlineVersion} "
                                          + $"AllBeatmapsUpToDate={set.AllBeatmapsUpToDate}");
            }

            /// <summary>The game's settings, as one launch of it holds them.</summary>
            public OsuConfigManager OpenConfig() => new OsuConfigManager(storage);

            /// <summary>
            /// What the game wires the feed into (OsuGameBase): <see cref="BeatmapOnlineChangeIngest"/> listening to the
            /// metadata client, queueing an online-first update of every set it holds that a change names.
            /// </summary>
            public FeedClient ListenToChangeFeed()
            {
                var client = new FeedClient();
                _ = new BeatmapOnlineChangeIngest(new LookupOnlyUpdater(this), realm, client);
                return client;
            }

            public void Dispose() => realm.Dispose();

            /// <summary>BeatmapUpdater's queue, run at once and reduced to its lookup half.</summary>
            private class LookupOnlyUpdater : IBeatmapUpdater
            {
                private readonly Device device;

                public LookupOnlyUpdater(Device device) => this.device = device;

                public void Queue(Live<BeatmapSetInfo> beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst)
                    => beatmapSet.PerformWrite(set =>
                    {
                        using var lookup = device.newLookup();
                        lookup.Update(set, lookupScope == MetadataLookupScope.OnlineFirst);
                    });

                public void Process(BeatmapSetInfo beatmapSet, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst)
                    => throw new NotSupportedException();

                public void ProcessObjectCounts(BeatmapInfo beatmapInfo, MetadataLookupScope lookupScope = MetadataLookupScope.LocalCacheFirst)
                    => throw new NotSupportedException();

                public void Dispose()
                {
                }
            }
        }

        /// <summary>A metadata client whose incoming changes the test delivers: a broadcast, or a catch-up page.</summary>
        private partial class FeedClient : TestMetadataClient
        {
            public Task Arrive(int[] beatmapSetIds) => ProcessChanges(beatmapSetIds);
        }

        private class UnavailableSource : IOnlineBeatmapMetadataSource
        {
            public bool Available => false;

            public bool TryLookup(BeatmapInfo beatmapInfo, out OnlineBeatmapMetadata? onlineMetadata)
            {
                onlineMetadata = null;
                return false;
            }

            public void Dispose()
            {
            }
        }
    }
}
