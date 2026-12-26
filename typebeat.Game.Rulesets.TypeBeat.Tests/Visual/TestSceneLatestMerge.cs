// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// "Get the latest" joins the player's copy with what is online (<see cref="LatestMerge"/>), and what a collaborator submits
    /// of theirs (<see cref="CollaboratorPackage"/>). The set has the difficulties Normal and Hard; Hard is the collaborator's.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneLatestMerge : OsuTestScene
    {
        private const int normal = (int)NORMAL_ID, hard = (int)HARD_ID;

        private static readonly (string, byte[])[] media = { (AUDIO, Bytes("audio")), (BACKGROUND, Bytes("image")) };

        private Dictionary<string, byte[]> server = null!;
        private string temp = null!;

        [Test]
        public void TestChangesOnBothSidesAreKept() => run(async () =>
        {
            var merge = await plan(1, mine: files(hardWord: "mine"), files(), files(normalWord: "theirs", title: "New Title")).ConfigureAwait(false);

            Assert.That(merge.Questions, Is.Empty);
            var built = await merge.BuildAsync(new HashSet<LatestQuestion>(), default).ConfigureAwait(false);
            Assert.That(words(built), Is.EqualTo(new[] { (normal, "theirs"), (hard, "mine") }));
            Assert.That(titles(built), Is.EqualTo(new[] { "New Title", "New Title" }));
        });

        [Test]
        public void TestWhatBothChangedIsAsked() => run(async () =>
        {
            var merge = await plan(1, mine: files(hardWord: "mine"), files(), files(hardWord: "theirs")).ConfigureAwait(false);

            Assert.That(merge.Questions.Select(q => q.OnlineId), Is.EqualTo(new int?[] { hard }));
            Assert.That(words(await merge.BuildAsync(merge.Questions.ToHashSet(), default).ConfigureAwait(false)), Does.Contain((hard, "mine")));
            Assert.That(words(await merge.BuildAsync(new HashSet<LatestQuestion>(), default).ConfigureAwait(false)), Does.Contain((hard, "theirs")));
        });

        [Test]
        public void TestACopyOfAnUnknownVersionLosesNothingUnasked() => run(async () =>
        {
            var edited = await plan(null, mine: files(hardWord: "mine"), files(), files(hardWord: "theirs")).ConfigureAwait(false);
            Assert.That(edited.Questions.Select(q => q.OnlineId), Is.EqualTo(new int?[] { hard }));

            // Its charts are those of the first version, so there is nothing of the player's in it.
            var old = await plan(null, mine: files(), files(), files(hardWord: "theirs")).ConfigureAwait(false);
            Assert.That(old.Questions, Is.Empty);
            Assert.That(words(await old.BuildAsync(new HashSet<LatestQuestion>(), default).ConfigureAwait(false)), Does.Contain((hard, "theirs")));
        });

        [Test]
        public void TestADifficultyTakenOffOnline() => run(async () =>
        {
            var online = files().Where(f => f.Name != HARD_FILE).ToArray();

            var untouched = await plan(1, mine: files(), files(), online).ConfigureAwait(false);
            Assert.That(untouched.Questions, Is.Empty);
            Assert.That(words(await untouched.BuildAsync(new HashSet<LatestQuestion>(), default).ConfigureAwait(false)).Select(w => w.Id), Is.EqualTo(new[] { normal }));

            var edited = await plan(1, mine: files(hardWord: "mine"), files(), online).ConfigureAwait(false);
            Assert.That(edited.Questions.Select(q => (q.OnlineId, q.DeletedOnline)), Is.EqualTo(new (int?, bool)[] { (hard, true) }));
        });

        [Test]
        public void TestACollaboratorSendsTheirOwnDifficulty() => run(async () =>
        {
            var package = await collaborator(files(normalWord: "not", hardWord: "mine", title: "Not Theirs")).ConfigureAwait(false);

            Assert.That(package.Changed.Keys, Is.EqualTo(new[] { HARD_FILE }));
            Assert.That(word(package.Changed[HARD_FILE]), Is.EqualTo("mine"));
            Assert.That(field(package.Changed[HARD_FILE], "Title"), Is.EqualTo("Neon Nights"), "the title is the owner's");
            Assert.That(package.Deleted, Is.Empty);
            Assert.That(package.NotSent, Is.Not.Empty, "and says so");
        });

        [Test]
        public void TestACollaboratorSendsTheirOwnBackground() => run(async () =>
        {
            var mine = files().Select(f => f.Name == HARD_FILE ? (f.Name, Content: Bytes(text(f.Content).Replace($"\"{BACKGROUND}\"", "\"bg (1).png\""))) : f)
                              .Append(("bg (1).png", Bytes("their image"))).ToArray();

            var package = await collaborator(mine).ConfigureAwait(false);
            Assert.That(package.Changed.Keys, Is.EquivalentTo(new[] { HARD_FILE, "bg (1).png" }));
            Assert.That(package.NotSent, Is.Empty);

            // A new picture in place of the shared one would change the owner's difficulty too.
            package = await collaborator(files().Select(f => f.Name == BACKGROUND ? (f.Name, Bytes("another")) : f).ToArray()).ConfigureAwait(false);
            Assert.That(package.Changed.Keys, Does.Not.Contain(BACKGROUND));
        });

        // ---- helpers ----

        private void run(Func<Task> body) => AddStep("run", () =>
        {
            LyricBeatmapDecoder.Register();
            server = new Dictionary<string, byte[]>();
            temp = Directory.CreateTempSubdirectory("typebeat-latest").FullName;

            try
            {
                Task.Run(body).GetAwaiter().GetResult();
            }
            finally
            {
                Directory.Delete(temp, true);
            }
        });

        /// <param name="from">The version the copy was made of, null when the game does not know.</param>
        /// <param name="mine">The player's copy.</param>
        /// <param name="history">The versions online, the first one first.</param>
        private Task<LatestMerge> plan(int? from, (string Name, byte[] Content)[] mine, params (string Name, byte[] Content)[][] history)
        {
            var versions = history.Select((f, i) => version(f, i + 1)).Reverse().ToArray();
            return LatestMerge.PlanAsync(local(mine, from), new ServerFiles(API, Realm, LocalStorage, server, temp), versions, new HashSet<int> { hard }, new TypeBeatRuleset(), default);
        }

        private Task<CollaboratorPackage> collaborator((string Name, byte[] Content)[] mine)
            => CollaboratorPackage.BuildAsync(local(mine, 1), version(files(), 1), new HashSet<int> { hard }, new HashSet<int> { hard },
                new ServerFiles(API, Realm, LocalStorage, server, temp), new TypeBeatRuleset(), default);

        private static (string Name, byte[] Content)[] files(string normalWord = "hello", string hardWord = "hello", string title = "Neon Nights")
            => new[] { (NORMAL_FILE, chart(NORMAL_ID, "Normal", normalWord, title)), (HARD_FILE, chart(HARD_ID, "Hard", hardWord, title)) }.Concat(media).ToArray();

        private static byte[] chart(long id, string name, string firstWord, string title) => Bytes(Chart(id, name, firstWord).Replace("Neon Nights", title));

        private APIBeatmapSetVersion version((string Name, byte[] Content)[] files, int number) => new APIBeatmapSetVersion
        {
            VersionNo = number,
            Files = files.Select(f => new APIMapReviewCopyFile { Filename = f.Name, Sha256 = store(f.Content), Size = f.Content.Length }).ToList(),
        };

        private BeatmapSetInfo local((string Name, byte[] Content)[] files, int? version)
        {
            var set = new BeatmapSetInfo { OnlineID = (int)SET_ID, OnlineVersionNo = version };

            foreach (var (name, content) in files)
            {
                set.Files.Add(new RealmNamedFileUsage(new RealmFile { Hash = store(content) }, name));

                if (name.EndsWith(".osu", StringComparison.Ordinal))
                    set.Beatmaps.Add(new BeatmapInfo { OnlineID = int.Parse(field(content, "BeatmapID")), Hash = SHA256(content), BeatmapSet = set });
            }

            return set;
        }

        private string store(byte[] content)
        {
            string hash = SHA256(content);
            server[hash] = content;
            return hash;
        }

        private static string text(byte[] content) => Encoding.UTF8.GetString(content);
        private static string field(byte[] chart, string name) => Regex.Match(text(chart), $@"^{name}:\s*([^\r\n]*)", RegexOptions.Multiline).Groups[1].Value;
        private static string word(byte[] chart) => Regex.Match(text(chart), "\"([a-z]+) world\"").Groups[1].Value;

        private static IEnumerable<byte[]> charts(IEnumerable<(string Name, byte[] Content)> files)
            => files.Where(f => f.Name.EndsWith(".osu", StringComparison.Ordinal)).Select(f => f.Content).OrderBy(c => field(c, "BeatmapID"));

        private static (int Id, string Word)[] words(IEnumerable<(string Name, byte[] Content)> files) => charts(files).Select(c => (int.Parse(field(c, "BeatmapID")), word(c))).ToArray();
        private static string[] titles(IEnumerable<(string Name, byte[] Content)> files) => charts(files).Select(c => field(c, "Title")).ToArray();

        /// <summary>Reads what the server has from memory.</summary>
        private sealed class ServerFiles(IAPIProvider api, RealmAccess realm, Storage storage, Dictionary<string, byte[]> server, string temp) : VersionFiles(api, realm, storage, SET_ID)
        {
            protected override async Task<string> DownloadFileAsync(int versionNo, string sha256, CancellationToken cancellationToken)
            {
                string path = Path.Combine(temp, Guid.NewGuid().ToString("N"));
                await File.WriteAllBytesAsync(path, server[sha256], cancellationToken).ConfigureAwait(false);
                return path;
            }
        }
    }
}
