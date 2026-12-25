// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Going back to an uploaded version of a set (<see cref="VersionRestore"/>), against a server that keeps difficulties,
    /// ids and versions as the real one does: the files, the online ids through every later lookup, and what a submit
    /// sends then.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneVersionRestore : OsuTestScene
    {
        private const int set_id = (int)SET_ID;

        private BeatmapManager beatmaps = null!;
        private Server server = null!;
        private Task scenario = null!;

        private DummyAPIAccess dummy => (DummyAPIAccess)API;

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            LyricBeatmapDecoder.Register();
            beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default);
            beatmaps.ProcessBeatmap = (set, scope) =>
            {
                if (scope == MetadataLookupScope.None)
                    return;

                using var lookup = newLookup();
                lookup.Update(set, scope == MetadataLookupScope.OnlineFirst);
            };
        }

        private BeatmapUpdaterMetadataLookup newLookup() => new BeatmapUpdaterMetadataLookup(new APIBeatmapMetadataSource(API), new NoCache());

        private void run(string what, Func<Task> body)
        {
            AddStep("clean slate", () =>
            {
                Realm.Write(r =>
                {
                    r.RemoveAll<BeatmapInfo>();
                    r.RemoveAll<BeatmapSetInfo>();
                });
                server = new Server();
                dummy.SetState(APIState.Online);
                dummy.HandleRequest = server.Answer;
            });
            AddStep(what, () => scenario = Task.Run(body));
            AddUntilStep("finished", () => scenario.IsCompleted);
            AddStep("without a failure", () => scenario.GetAwaiter().GetResult());
        }

        private static string file(string name) => $"Synth Rider - Neon Nights (mapper) [{name}].osu";

        private static (string, byte[]) chart(int id, string name, string word, string? filename = null) => (filename ?? file(name), Encoding.UTF8.GetPreamble().Concat(Bytes(Chart(id, name, word))).ToArray());

        private static (string, byte[])[] media(params (string, byte[])[] more) => Media().Concat(more).ToArray();

        private BeatmapSetInfo local() => Realm.Run(r => r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single().Detach());

        private bool flagged() => Realm.Run(r => r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single().KeepsOnlineIds);

        private async Task import(int version)
        {
            var imported = await beatmaps.Import(new ImportTask(new MemoryStream(server.Package(version)), $"{set_id}.typb")).ConfigureAwait(false);
            Assert.That(imported, Is.Not.Null);
        }

        private Task<Live<BeatmapSetInfo>> goBack(int version, string creator = "mapper", CancellationToken token = default, Action<float>? progress = null)
        {
            var files = new VersionFiles(API, Realm, LocalStorage, set_id);
            return new VersionRestore(files, beatmaps, null).RunAsync(local(), server.Listed(version), version == server.Versions.Count, creator, progress ?? (_ => { }), token);
        }

        /// <summary>
        /// What the submit screen does, step for step.
        /// </summary>
        private async Task submit()
        {
            var set = local();
            int[] keep = set.Beatmaps.Where(b => b.OnlineID > 0).Select(b => b.OnlineID).ToArray();
            var response = server.Put(keep, set.Beatmaps.Count(b => b.OnlineID <= 0));

            using var output = new MemoryStream();
            await new SubmissionBeatmapExporter(LocalStorage, response).ExportToStreamAsync(Realm.Run(r => r.Find<BeatmapSetInfo>(set.ID)!.ToLive(Realm)), output).ConfigureAwait(false);
            byte[] package = output.ToArray();
            server.Ingest(package);

            var updated = await beatmaps.ImportAsUpdate(new ProgressNotification(), new ImportTask(new MemoryStream(package), $"{set_id}.typb"), set).ConfigureAwait(false);
            Assert.That(updated, Is.Not.Null);
        }

        /// <summary>
        /// Song select's update button.
        /// </summary>
        private async Task update()
        {
            var updated = await beatmaps.ImportAsUpdate(new ProgressNotification(), new ImportTask(new MemoryStream(server.Package(server.Versions.Count)), $"{set_id}.typb"), local()).ConfigureAwait(false);
            Assert.That(updated, Is.Not.Null);
        }

        private void songSelect()
        {
            var response = server.SetResponse();
            var apply = typeof(RealmPopulatingOnlineLookupSource).GetMethod("updateRealmBeatmapSet", BindingFlags.NonPublic | BindingFlags.Static)!;
            Realm.Write(r => apply.Invoke(null, new object[] { r, response }));
        }

        private void backgroundLookup() => Realm.Write(r =>
        {
            using var lookup = newLookup();
            lookup.Update(r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single(), true);
        });

        private void checkIds(string when, params (int Id, string Name)[] expected)
        {
            var set = local();
            Assert.That(set.OnlineID, Is.EqualTo(set_id), $"{when}: the set's id");
            Assert.That(set.Beatmaps.Select(b => (b.OnlineID, b.DifficultyName)).OrderBy(b => b.OnlineID).ToArray(), Is.EqualTo(expected.OrderBy(e => e.Id).ToArray()), $"{when}: the ids");
        }

        private void checkFiles(string when, int version)
        {
            var mine = Realm.Run(r => r.All<BeatmapSetInfo>().Where(s => !s.DeletePending).ToList().Single().Files.ToList()
                                       .Select(f => $"{f.Filename} {f.File.Hash}").Order(StringComparer.Ordinal).ToArray());
            var theirs = server.Versions[version - 1].Select(f => $"{f.Name} {SHA256(f.Content)}").Order(StringComparer.Ordinal).ToArray();
            Assert.That(mine, Is.EqualTo(theirs), $"{when}: the files");
        }

        [Test]
        public void TestDeletedRenamedAndUnchanged() => run("deleted, renamed, unchanged", async () =>
        {
            server.Upload(media(chart(11, "Normal", "hello"), chart(12, "Hard", "hard"), chart(13, "Easy", "easy")));
            server.Upload(media(chart(11, "Normal", "hello"), chart(12, "Harder", "other")));

            await import(2).ConfigureAwait(false);
            checkIds("installed", (11, "Normal"), (12, "Harder"));

            await goBack(1).ConfigureAwait(false);
            checkIds("went back", (11, "Normal"), (12, "Hard"), (13, "Easy"));
            checkFiles("went back", 1);
            Assert.That(flagged(), Is.True);
            Assert.That(local().Status, Is.EqualTo(BeatmapOnlineStatus.LocallyModified));

            backgroundLookup();
            checkIds("background lookup", (11, "Normal"), (12, "Hard"), (13, "Easy"));

            songSelect();
            checkIds("song select", (11, "Normal"), (12, "Hard"), (13, "Easy"));

            await submit().ConfigureAwait(false);
            checkIds("submitted", (11, "Normal"), (12, "Hard"), (13, "Easy"));
            Assert.That(flagged(), Is.False);
            Assert.That(local().Beatmaps.All(b => b.Status == BeatmapOnlineStatus.Pending), Is.True, "every difficulty is the online one again");
            Assert.That(local().Status, Is.EqualTo(BeatmapOnlineStatus.Pending));
            Assert.That(server.Live(), Is.EqualTo(new[] { (11, file("Normal")), (12, file("Hard")), (13, file("Easy")) }));
            Assert.That(server.Versions[2].Select(f => f.Name + SHA256(f.Content)).Order(), Is.EqualTo(server.Versions[0].Select(f => f.Name + SHA256(f.Content)).Order()), "v3 is v1, byte for byte");
        });

        [Test]
        public void TestNamesSwapped() => run("swapped names", async () =>
        {
            server.Upload(media(chart(11, "Normal", "hello"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Hard", "hello"), chart(12, "Normal", "hard")));

            await import(2).ConfigureAwait(false);
            checkIds("installed", (11, "Hard"), (12, "Normal"));

            await goBack(1).ConfigureAwait(false);
            checkIds("went back", (11, "Normal"), (12, "Hard"));

            await submit().ConfigureAwait(false);
            checkIds("submitted", (11, "Normal"), (12, "Hard"));
            Assert.That(flagged(), Is.False);
        });

        [Test]
        public void TestLookupsFailing([Values] bool offline) => run("lookups failing", async () =>
        {
            server.Upload(media(chart(11, "Normal", "hello"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "changed")));

            await import(2).ConfigureAwait(false);

            server.LookupsFail = true;
            if (offline) dummy.SetState(APIState.Offline);

            // every file is in the local store or served
            await goBack(1).ConfigureAwait(false);
            checkIds("went back", (11, "Normal"), (12, "Hard"));
            Assert.That(flagged(), Is.True);

            server.LookupsFail = false;
            dummy.SetState(APIState.Online);
            await submit().ConfigureAwait(false);
            checkIds("submitted", (11, "Normal"), (12, "Hard"));
            Assert.That(flagged(), Is.False);
        });

        [Test]
        public void TestLatestWithLookupsFailing() => run("the latest, lookups failing", async () =>
        {
            server.Upload(media(chart(11, "Normal", "hello"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "changed"), chart(12, "Hard", "hard")));

            await import(1).ConfigureAwait(false);

            server.LookupsFail = true;
            await goBack(2).ConfigureAwait(false);
            checkIds("went to the latest", (11, "Normal"), (12, "Hard"));

            server.LookupsFail = false;
            await update().ConfigureAwait(false);
            checkIds("updated", (11, "Normal"), (12, "Hard"));
            Assert.That(flagged(), Is.False);
        });

        [Test]
        public void TestLatestOverLocalEdits() => run("the latest over local edits", async () =>
        {
            server.Upload(media(chart(11, "Normal", "hello"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "changed"), chart(12, "Hard", "hard")));
            await import(2).ConfigureAwait(false);

            edit(11, "edited");

            await goBack(2).ConfigureAwait(false);
            checkIds("back to the latest", (11, "Normal"), (12, "Hard"));
            checkFiles("back to the latest", 2);
            Assert.That(flagged(), Is.False);
            Assert.That(local().Status, Is.EqualTo(BeatmapOnlineStatus.Pending));

            // the very same again: nothing to change.
            var before = local().ID;
            await goBack(2).ConfigureAwait(false);
            Assert.That(local().ID, Is.EqualTo(before));
            Assert.That(flagged(), Is.False);
            Assert.That(local().Status, Is.EqualTo(BeatmapOnlineStatus.Pending));
        });

        [Test]
        public void TestBackAndForth() => run("back and forth", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two")));
            server.Upload(media(chart(11, "Normal", "three"), chart(14, "Hard", "another")));
            await import(3).ConfigureAwait(false);

            foreach (int version in new[] { 1, 2, 1, 1, 3, 1, 2, 3 })
            {
                await goBack(version).ConfigureAwait(false);
                checkFiles($"v{version}", version);

                switch (version)
                {
                    case 1:
                        checkIds("v1", (11, "Normal"), (12, "Hard"));
                        break;

                    case 2:
                        checkIds("v2", (11, "Normal"));
                        break;

                    case 3:
                        checkIds("v3", (11, "Normal"), (14, "Hard"));
                        break;
                }

                Assert.That(flagged(), Is.EqualTo(version != 3), $"v{version} flagged");
            }

            Assert.That(local().Status, Is.EqualTo(BeatmapOnlineStatus.Pending));

            // v1's Hard is 12, v3's is 14: going back and submitting must bring back 12 and drop 14.
            await goBack(1).ConfigureAwait(false);
            await submit().ConfigureAwait(false);
            checkIds("v1 as v4", (11, "Normal"), (12, "Hard"));
            Assert.That(server.Live().Select(l => l.Item1), Is.EqualTo(new[] { 11, 12 }));
        });

        [Test]
        public void TestUpdateButtonAfterGoingBack() => run("update after going back", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);
            await goBack(1).ConfigureAwait(false);
            songSelect();
            Assert.That(local().AllBeatmapsUpToDate, Is.False, "the update is offered");

            await update().ConfigureAwait(false);
            checkIds("updated", (11, "Normal"));
            Assert.That(flagged(), Is.False);
            Assert.That(local().Status, Is.EqualTo(BeatmapOnlineStatus.Pending));
        });

        [Test]
        public void TestAwkwardFileNames() => run("awkward file names", async () =>
        {
            var odd = new[]
            {
                ("vocals.ogg", new byte[] { 1, 2, 3 }),
                ("sb/図 é ñ.png", new byte[] { 4, 5 }),
                ("sb/deep/er/絵文字😀.png", new byte[] { 6 }),
                ("fonts/my font (1).ttf", new byte[] { 7 }),
                ("50% & more, #1 [x] 'q' ^.txt", new byte[] { 8 }),
                ("empty.txt", Array.Empty<byte>()),
                ("same content.txt", new byte[] { 8 }),
            };
            string name = "Ünïcode 難しい ~!";
            server.Upload(media(odd).Append(chart(11, "Normal", "one")).Append(chart(12, name, "hard", $"歌手 - 曲 (mapper) [{name}].osu")).ToArray());
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);
            await goBack(1).ConfigureAwait(false);
            checkFiles("went back", 1);
            checkIds("went back", (11, "Normal"), (12, name));
            await submit().ConfigureAwait(false);
            checkFiles("submitted", 1);
            checkIds("submitted", (11, "Normal"), (12, name));
        });

        [Test]
        public void TestCreatorRenamed() => run("the owner has another name now", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);

            const string now = "$1 Ünï: [new] name";
            await goBack(1, now).ConfigureAwait(false);
            checkIds("went back", (11, "Normal"), (12, "Hard"));

            foreach (var beatmap in local().Beatmaps)
            {
                string text = read(beatmap);
                string was = Encoding.UTF8.GetString(server.Versions[0].Single(f => f.Name == nameOf(beatmap)).Content).TrimStart('\ufeff');
                Assert.That(beatmap.Metadata.Author.Username, Is.EqualTo(now));
                Assert.That(text, Is.EqualTo(was.Replace("Creator:mapper", "Creator:" + now)), "only the creator changed");
                Assert.That(text, Is.Not.EqualTo(was));
            }
        });

        [Test]
        public void TestCancelledBeforeTheImport() => run("cancelled", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);
            var before = local();

            using var source = new CancellationTokenSource();
            Exception? thrown = null;

            try
            {
                await goBack(1, token: source.Token, progress: p =>
                {
                    if (p >= 1) source.Cancel();
                }).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                thrown = e;
            }

            Assert.That(thrown, Is.InstanceOf<OperationCanceledException>());
            Assert.That(local().ID, Is.EqualTo(before.ID));
            Assert.That(local().Status, Is.EqualTo(BeatmapOnlineStatus.Pending));
            Assert.That(flagged(), Is.False);
            checkFiles("cancelled", 2);
        });

        [Test]
        public void TestAServedFileThatIsWrong() => run("a wrong or missing file", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);
            var before = local().ID;

            foreach (bool corrupt in new[] { true, false })
            {
                server.Corrupt = corrupt;
                server.Missing = !corrupt;
                Exception? thrown = null;

                try
                {
                    await goBack(1).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    thrown = e;
                }

                Assert.That(thrown, Is.Not.Null);
                Assert.That(local().ID, Is.EqualTo(before));
                checkFiles("refused", 2);
            }

            Assert.That(server.TemporaryFiles.Where(File.Exists), Is.Empty, "nothing left in the temporary folder");
        });

        [Test]
        public void TestCollectionsFollow() => run("a collection with the map in it", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two"), chart(12, "Hard", "hard")));
            await import(2).ConfigureAwait(false);

            Realm.Write(r =>
            {
                r.RemoveAll<BeatmapCollection>();
                r.Add(new BeatmapCollection("mine", local().Beatmaps.Select(b => b.MD5Hash).ToList()));
            });

            await goBack(1).ConfigureAwait(false);
            Assert.That(Realm.Run(r => r.All<BeatmapCollection>().Single().BeatmapMD5Hashes.ToArray()), Is.SupersetOf(local().Beatmaps.Select(b => b.MD5Hash)));
        });

        [Test]
        public void TestExternalEditOfASetThatWentBack() => run("external edit", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard"), chart(13, "Easy", "easy")));
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);
            await goBack(1).ConfigureAwait(false);

            // the editor's own copy, which has its files.
            Guid any = local().Beatmaps.First().ID;
            var set = beatmaps.GetWorkingBeatmap(beatmaps.QueryBeatmap(b => b.ID == any)!).BeatmapSetInfo;
            var before = Realm.Run(r => r.Find<BeatmapSetInfo>(set.ID)!.Beatmaps.Select(b => (b.OnlineID, b.Path)).ToArray());
            var operation = await beatmaps.BeginExternalEditing(set).ConfigureAwait(false);

            // rename Hard, copy Normal to a new difficulty, delete Easy.
            string root = operation.MountedPath;
            string hard = Path.Combine(root, file("Hard"));
            File.WriteAllText(Path.Combine(root, file("Harder")), File.ReadAllText(hard).Replace("Version:Hard", "Version:Harder").Replace("Version: Hard", "Version: Harder"));
            File.Delete(hard);
            File.WriteAllText(Path.Combine(root, file("A copy")), File.ReadAllText(Path.Combine(root, file("Normal"))).Replace("Version:Normal", "Version:A copy").Replace("Version: Normal", "Version: A copy"));
            File.Delete(Path.Combine(root, file("Easy")));

            var edited = await operation.Finish().ConfigureAwait(false);
            Assert.That(edited, Is.Not.Null);
            beatmaps.KeepOnlineIds(edited!, set_id, before);

            var now = local();
            Assert.That(now.OnlineID, Is.EqualTo(set_id));
            Assert.That(now.Beatmaps.Single(b => b.DifficultyName == "Normal").OnlineID, Is.EqualTo(11));
            Assert.That(now.Beatmaps.Single(b => b.DifficultyName == "Harder").OnlineID, Is.EqualTo(12));
            Assert.That(now.Beatmaps.Single(b => b.DifficultyName == "A copy").OnlineID, Is.LessThanOrEqualTo(0));

            await submit().ConfigureAwait(false);
            Assert.That(server.Live().Select(l => l.Item2).Order(), Is.EqualTo(new[] { file("A copy"), file("Harder"), file("Normal") }.Order()));
            Assert.That(server.Live().Single(l => l.Item2 == file("Harder")).Item1, Is.EqualTo(12));
            Assert.That(server.Live().Single(l => l.Item2 == file("Normal")).Item1, Is.EqualTo(11));
        });

        [Test]
        public void TestSubmittedTwice() => run("go back, submit, submit again", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);
            await goBack(1).ConfigureAwait(false);
            await submit().ConfigureAwait(false);
            var id = local().ID;

            // submitting again changes nothing: the importer hands the same set back.
            await submit().ConfigureAwait(false);
            Assert.That(local().ID, Is.EqualTo(id));
            Assert.That(flagged(), Is.False);
            checkIds("again", (11, "Normal"), (12, "Hard"));
        });

        [Test]
        public void TestTheNewestDownloadedAsNew() => run("go back, download the newest", async () =>
        {
            server.Upload(media(chart(11, "Normal", "one"), chart(12, "Hard", "hard")));
            server.Upload(media(chart(11, "Normal", "two")));
            await import(2).ConfigureAwait(false);
            await goBack(1).ConfigureAwait(false);
            var wentBack = local().ID;

            // the newest is downloaded as new (Browse, a multiplayer room), which replaces the one that went back.
            await import(2).ConfigureAwait(false);
            Assert.That(local().ID, Is.Not.EqualTo(wentBack));
            Assert.That(flagged(), Is.False);
            checkIds("downloaded", (11, "Normal"));
        });

        private static string readStream(Stream s)
        {
            using var reader = new StreamReader(s, new UTF8Encoding(false));
            return reader.ReadToEnd();
        }

        private string read(BeatmapInfo beatmap) => readStream(LocalStorage.GetStorageForDirectory("files").GetStream(new typebeat.Game.Models.RealmFile { Hash = beatmap.Hash }.GetStoragePath()));

        private string nameOf(BeatmapInfo beatmap) => Realm.Run(r => r.Find<BeatmapInfo>(beatmap.ID)!.Path!);

        /// <summary>
        /// What a save in the editor leaves: a changed file, its hashes and the local mark.
        /// </summary>
        private void edit(int id, string word)
        {
            Guid own = local().Beatmaps.Single(b => b.OnlineID == id).ID;
            var info = beatmaps.QueryBeatmap(b => b.ID == own)!;
            var working = beatmaps.GetWorkingBeatmap(info);
            var playable = working.GetPlayableBeatmap(info.Ruleset);
            info.Metadata.Tags = word;
            beatmaps.Save(info, playable, working.GetSkin(), working.Storyboard);
        }

        /// <summary>
        /// The online side of one set: its versions, and a row for every difficulty it ever had, which a submit that leaves
        /// the difficulty out only takes the file name from.
        /// </summary>
        private sealed class Server
        {
            public readonly List<(string Name, byte[] Content)[]> Versions = new List<(string, byte[])[]>();
            public readonly List<string> TemporaryFiles = new List<string>();

            public bool LookupsFail;
            public bool Corrupt;
            public bool Missing;

            private readonly SortedDictionary<int, Row> rows = new SortedDictionary<int, Row>();
            private DateTimeOffset updated = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

            private sealed class Row
            {
                public string Checksum = string.Empty;
                public string? Filename;
                public string Version = string.Empty;
            }

            public (int, string)[] Live() => rows.Where(r => r.Value.Filename != null).Select(r => (r.Key, r.Value.Filename!)).ToArray();

            public void Upload(params (string Name, byte[] Content)[] files)
            {
                foreach (var (name, content) in files.Where(f => f.Name.EndsWith(".osu", StringComparison.Ordinal)))
                {
                    int id = idOf(content);
                    if (!rows.ContainsKey(id)) rows[id] = new Row();
                }

                store(files);
            }

            private void store((string Name, byte[] Content)[] files)
            {
                foreach (var row in rows.Values) row.Filename = null;

                foreach (var (name, content) in files.Where(f => f.Name.EndsWith(".osu", StringComparison.Ordinal)))
                {
                    var row = rows[idOf(content)];
                    row.Filename = name;
                    row.Checksum = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(content));
                    row.Version = Regex.Match(Encoding.UTF8.GetString(content), @"^Version:\s*(.*?)\r?$", RegexOptions.Multiline).Groups[1].Value;
                }

                Versions.Add(files);
                updated = updated.AddHours(1);
            }

            private static int idOf(byte[] chart) => int.Parse(Regex.Match(Encoding.UTF8.GetString(chart), @"^BeatmapID:\s*(\d+)", RegexOptions.Multiline).Groups[1].Value);

            public PutBeatmapSetResponse Put(int[] keep, int create)
            {
                Assert.That(keep, Is.Unique, "the ids to keep");
                Assert.That(keep.All(rows.ContainsKey), Is.True, "ids of this set");

                foreach (var (id, row) in rows)
                {
                    if (!keep.Contains(id)) row.Filename = null;
                }

                var made = new List<int>();

                for (int i = 0; i < create; i++)
                {
                    int id = rows.Keys.Max() + 1;
                    rows[id] = new Row { Checksum = Guid.NewGuid().ToString("N") };
                    made.Add(id);
                }

                return new PutBeatmapSetResponse { BeatmapSetId = set_id, BeatmapIds = made.Concat(keep).Select(i => (uint)i).ToArray() };
            }

            public void Ingest(byte[] package)
            {
                using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
                store(zip.Entries.Select(e =>
                {
                    using var stream = e.Open();
                    using var buffer = new MemoryStream();
                    stream.CopyTo(buffer);
                    return (e.FullName, buffer.ToArray());
                }).ToArray());
            }

            public byte[] Package(int version)
            {
                using var output = new MemoryStream();

                using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
                {
                    foreach (var (name, content) in Versions[version - 1])
                    {
                        using var entry = zip.CreateEntry(name).Open();
                        entry.Write(content);
                    }
                }

                return output.ToArray();
            }

            public APIBeatmapSetVersion Listed(int version) => new APIBeatmapSetVersion
            {
                VersionNo = version,
                CreatedAt = updated,
                Files = Versions[version - 1].Select(f => new APIMapReviewCopyFile { Filename = f.Name, Sha256 = SHA256(f.Content), Size = f.Content.Length }).ToList(),
            };

            public APIBeatmapSet SetResponse()
            {
                var set = setResponse();
                set.Beatmaps = rows.Where(r => r.Value.Filename != null).Select(r => beatmapResponse(r.Key, r.Value, set)).ToArray();
                foreach (var b in set.Beatmaps) b.BeatmapSet = set;
                return set;
            }

            private APIBeatmapSet setResponse() => new APIBeatmapSet
            {
                OnlineID = set_id,
                Status = BeatmapOnlineStatus.Pending,
                LastUpdated = updated,
                Title = "Neon Nights",
                Artist = "Synth Rider",
                FileManifest = SetFileManifest.EMPTY,
            };

            private APIBeatmap beatmapResponse(int id, Row row, APIBeatmapSet set) => new APIBeatmap
            {
                OnlineID = id,
                OnlineBeatmapSetID = set_id,
                Status = BeatmapOnlineStatus.Pending,
                Checksum = row.Checksum,
                DifficultyName = row.Version,
                LastUpdated = updated,
                BeatmapSet = set,
            };

            private KeyValuePair<int, Row>? resolve(string? checksum, int id, string? filename)
            {
                if (!string.IsNullOrEmpty(checksum))
                {
                    var current = rows.Where(r => r.Value.Checksum == checksum && r.Value.Filename != null).ToList();
                    if (current.Count > 0) return current[0];
                }

                if (filename != null)
                {
                    var named = rows.Where(r => r.Value.Filename == filename).ToList();
                    if (named.Count == 1) return named[0];
                }

                if (id > 0 && rows.TryGetValue(id, out var byId) && byId.Filename != null)
                    return new KeyValuePair<int, Row>(id, byId);

                return null;
            }

            public bool Answer(APIRequest request)
            {
                switch (request)
                {
                    case GetBeatmapRequest lookup:
                        if (LookupsFail)
                        {
                            lookup.TriggerFailure(new WebException("timed out"));
                            return true;
                        }

                        if (resolve(lookup.MD5Hash, lookup.OnlineID, lookup.Filename) is { } found)
                            lookup.TriggerSuccess(beatmapResponse(found.Key, found.Value, setResponse()));
                        else
                            lookup.TriggerFailure(new WebException(nameof(HttpStatusCode.NotFound)));

                        return true;

                    case DownloadBeatmapSetVersionFileRequest download:
                    {
                        Assert.That(download.SetId, Is.EqualTo(set_id));
                        var match = Versions[download.VersionNo - 1].FirstOrDefault(f => SHA256(f.Content) == download.Sha256);

                        if (match.Name == null || Missing)
                        {
                            download.TriggerFailure(new APIException("not found", null, HttpStatusCode.NotFound));
                            return true;
                        }

                        string path = Path.GetTempFileName();
                        lock (TemporaryFiles) TemporaryFiles.Add(path);
                        File.WriteAllBytes(path, Corrupt ? match.Content.Append((byte)'\n').ToArray() : match.Content);
                        typeof(APIDownloadRequest).GetMethod("TriggerSuccess", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(string) })!.Invoke(download, new object[] { path });
                        return true;
                    }
                }

                return false;
            }
        }

        private sealed class NoCache : IOnlineBeatmapMetadataSource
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
