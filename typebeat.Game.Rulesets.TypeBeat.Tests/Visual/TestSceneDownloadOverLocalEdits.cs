// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Extensions;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using Realms;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Downloading a set replaces the local copy of it, so a copy with edits that were never uploaded is not
    /// replaced without the player saying so. Song select's update button always asked; a multiplayer room,
    /// Browse and the automatic downloads did not, and took the edits with them. The check now sits in the
    /// downloader, where every one of those passes: a download the player asked for asks back first, and one
    /// the game started on its own is dropped with a notice.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneDownloadOverLocalEdits : OsuTestScene
    {
        private const int edited_set_id = 78_101;
        private const int untouched_set_id = 78_102;
        private const int absent_set_id = 78_103;
        private const int edited_ranked_set_id = 78_104;

        private BeatmapManager beatmaps = null!;
        private BeatmapModelDownloader downloader = null!;

        private readonly List<PopupDialog> dialogs = new List<PopupDialog>();
        private readonly List<Notification> notifications = new List<Notification>();
        private readonly List<int> began = new List<int>();

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            Dependencies.Cache(beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default));
        }

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("a set with local edits, and one without", () =>
            {
                Realm.Write(r =>
                {
                    r.RemoveAll<BeatmapSetInfo>();
                    r.Add(new BeatmapSetInfo { OnlineID = edited_set_id, Status = BeatmapOnlineStatus.LocallyModified });
                    r.Add(new BeatmapSetInfo { OnlineID = untouched_set_id, Status = BeatmapOnlineStatus.Ranked });

                    // A moved beatdrop: the save kept the rank.
                    r.Add(new BeatmapSetInfo(new[]
                    {
                        new BeatmapInfo
                        {
                            Ruleset = r.All<RulesetInfo>().FirstOrDefault() ?? new TypeBeatRuleset().RulesetInfo,
                            Status = BeatmapOnlineStatus.Ranked,
                            MD5Hash = "edited",
                            OnlineMD5Hash = "uploaded",
                            LastLocalUpdate = DateTimeOffset.UtcNow.AddDays(-1),
                            LastOnlineUpdate = DateTimeOffset.UtcNow,
                        },
                    }) { OnlineID = edited_ranked_set_id, Status = BeatmapOnlineStatus.Ranked });
                });

                dialogs.Clear();
                notifications.Clear();
                began.Clear();

                downloader = new BeatmapModelDownloader(beatmaps, API)
                {
                    PresentDialog = dialogs.Add,
                    PostNotification = notifications.Add,
                };
                downloader.DownloadBegan += request => began.Add(request.Model.OnlineID);
            });
        }

        [TestCase(edited_set_id)]
        [TestCase(edited_ranked_set_id)]
        public void TestADownloadThePlayerAskedForAsksFirst(int id)
        {
            AddStep("download the edited set", () => downloader.Download(online(id)));

            AddAssert("nothing was downloaded", () => began, () => Is.Empty);
            AddAssert("the player is asked", () => dialogs.Single(), Is.InstanceOf<UpdateLocalConfirmationDialog>);
            AddAssert("no notice", () => notifications, () => Is.Empty);
        }

        [TestCase(edited_set_id)]
        [TestCase(edited_ranked_set_id)]
        public void TestAnAutomaticDownloadIsDropped(int id)
        {
            AddStep("download the edited set automatically", () => downloader.Download(online(id), isAutomaticDownload: true));

            AddAssert("nothing was downloaded", () => began, () => Is.Empty);
            AddAssert("no dialog", () => dialogs, () => Is.Empty);
            AddAssert("the player is told", () => notifications.Single(), Is.InstanceOf<SimpleNotification>);
        }

        /// <summary>Whoever deleted the map gave up the edits in it.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestADeletedMapIsDownloadedAgain(bool automatic)
        {
            AddStep("delete the edited set", () => Realm.Write(r => r.All<BeatmapSetInfo>().Single(s => s.OnlineID == edited_set_id).DeletePending = true));
            AddStep("download it", () => downloader.Download(online(edited_set_id), automatic));

            AddAssert("the download began", () => began, () => Is.EqualTo(new[] { edited_set_id }));
            AddAssert("no dialog", () => dialogs, () => Is.Empty);
        }

        [Test]
        public void TestASetWithoutLocalEditsDownloads()
        {
            AddStep("download the untouched set", () => downloader.Download(online(untouched_set_id)));
            AddStep("download a set that is not here, automatically", () => downloader.Download(online(absent_set_id), isAutomaticDownload: true));

            AddAssert("both downloads began", () => began, () => Is.EqualTo(new[] { untouched_set_id, absent_set_id }));
            AddAssert("no dialog", () => dialogs, () => Is.Empty);
        }

        /// <summary>
        /// A new version that comes from a room, a playlist or a replay keeps what the player did with the map, as the
        /// update button in song select does. The version the player already has changes nothing.
        /// </summary>
        [TestCase("older words")]
        [TestCase("hello world")]
        public void TestADownloadOverTheMapThePlayerHasKeepsWhatTheyDidWithIt(string ownedWords)
        {
            const int id = 78_105;
            var played = new DateTimeOffset(2026, 5, 4, 12, 0, 0, TimeSpan.Zero);
            var added = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);

            AddStep("own the map, played and in a collection", () =>
            {
                LyricBeatmapDecoder.Register();
                ((DummyAPIAccess)API).HandleRequest = request => request is DownloadBeatmapSetRequest;

                beatmaps.Import(new ImportTask(new MemoryStream(package(id, ownedWords)), "owned.typb")).WaitSafely();

                Realm.Write(r =>
                {
                    var set = r.All<BeatmapSetInfo>().Single(s => s.OnlineID == id);
                    set.DateAdded = added;
                    set.Beatmaps.Single().LastPlayed = played;
                    r.RemoveAll<BeatmapCollection>();
                    r.Add(new BeatmapCollection("favourites", new List<string> { set.Beatmaps.Single().MD5Hash }));
                });
            });

            AddStep("download it", () => downloader.Download(online(id)));
            AddStep("the download ends", () =>
            {
                string file = Path.Combine(Path.GetTempPath(), $"typebeat-{Guid.NewGuid():N}.typb");
                File.WriteAllBytes(file, package(id, "hello world"));

                typeof(APIDownloadRequest).GetMethod("TriggerSuccess", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(string) })!
                                          .Invoke(downloader.GetExistingDownload(online(id)), new object[] { file });
            });
            AddUntilStep("it is imported", () => downloader.GetExistingDownload(online(id)) == null);

            AddAssert("the new version is the one here", () => Realm.Run(r => owned(r).Beatmaps.Single().MD5Hash), () => Is.EqualTo(map(id, "hello world").ComputeMD5Hash()));
            AddAssert("last played", () => Realm.Run(r => owned(r).Beatmaps.Single().LastPlayed), () => Is.EqualTo(played));
            AddAssert("the date it was added", () => Realm.Run(r => owned(r).DateAdded), () => Is.EqualTo(added));
            AddAssert("still in the collection", () => Realm.Run(r => r.All<BeatmapCollection>().Single().BeatmapMD5Hashes.Single() == owned(r).Beatmaps.Single().MD5Hash));

            BeatmapSetInfo owned(Realm r) => r.All<BeatmapSetInfo>().Single(s => s.OnlineID == id && !s.DeletePending);
        }

        /// <summary>
        /// A package opened from outside the game (a double click, a file dropped on the window) is the same: nothing is replaced
        /// before the player says so, and what replaces no edits is imported at once.
        /// </summary>
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void TestAPackageFromOutsideAsksFirst(bool confirm, bool fromStream)
        {
            const int edited = 78_106, unedited = 78_107;
            DialogOverlay overlay = null!;
            string before = string.Empty;
            string[] files = Array.Empty<string>();

            AddStep("own two maps, one of them edited", () =>
            {
                Child = overlay = new DialogOverlay();
                beatmaps.PresentDialog = d => Schedule(() => overlay.Push(d));
                own(edited, BeatmapOnlineStatus.LocallyModified);
                own(unedited, BeatmapOnlineStatus.Ranked);
                before = hashOf(edited)!;
            });

            AddStep("open new versions of both", () =>
            {
                if (fromStream)
                {
                    beatmaps.Import(new[] { edited, unedited }.Select(id => new ImportTask(new MemoryStream(package(id, "hello world")), $"{id}.typb")).ToArray());
                    return;
                }

                files = new[] { edited, unedited }.Select(id => write(package(id, "hello world"))).ToArray();
                beatmaps.Import(files);
            });

            AddUntilStep("the player is asked", () => overlay.CurrentDialog is UpdateLocalConfirmationDialog { IsLoaded: true });
            AddUntilStep("the other map is new", () => hashOf(unedited), () => Is.EqualTo(map(unedited, "hello world").ComputeMD5Hash()));
            AddAssert("the edited one is untouched", () => hashOf(edited), () => Is.EqualTo(before));

            AddStep("answer", () =>
            {
                if (confirm)
                    overlay.CurrentDialog!.PerformAction<PopupDialogDangerousButton>();
                else
                    overlay.CurrentDialog!.PerformAction<PopupDialogCancelButton>();
            });
            AddUntilStep("nothing else is asked", () => overlay.CurrentDialog == null);

            if (confirm)
                AddUntilStep("the edited one is replaced", () => hashOf(edited), () => Is.EqualTo(map(edited, "hello world").ComputeMD5Hash()));
            else
            {
                AddWaitStep("wait", 5);
                AddAssert("the edited one is untouched", () => hashOf(edited), () => Is.EqualTo(before));
                AddAssert("and still an edited copy of the online map", () => Realm.Run(r => r.All<BeatmapSetInfo>().Single(s => s.OnlineID == edited && !s.DeletePending).HasLocalEdits));
            }

            AddStep("clean up", () => files.ForEach(File.Delete));
        }

        /// <summary>The edited difficulties are in the package themselves, so there is nothing to lose.</summary>
        [Test]
        public void TestAPackageOfTheEditedMapItselfDoesNotAsk()
        {
            const int id = 78_108;

            AddStep("own an edited map", () =>
            {
                beatmaps.PresentDialog = dialogs.Add;
                own(id, BeatmapOnlineStatus.LocallyModified);
            });
            AddStep("open its own package", () => beatmaps.Import(new[] { new ImportTask(new MemoryStream(package(id, "older words")), "own.typb") }).WaitSafely());

            AddAssert("no dialog", () => dialogs, () => Is.Empty);
            AddAssert("the map is here", () => hashOf(id), () => Is.EqualTo(map(id, "older words").ComputeMD5Hash()));
        }

        private void own(int id, BeatmapOnlineStatus status)
        {
            LyricBeatmapDecoder.Register();
            beatmaps.Import(new ImportTask(new MemoryStream(package(id, "older words")), "owned.typb")).WaitSafely();
            Realm.Write(r => r.All<BeatmapSetInfo>().Single(s => s.OnlineID == id).Status = status);
        }

        private string? hashOf(int id) => Realm.Run(r => r.All<BeatmapSetInfo>().SingleOrDefault(s => s.OnlineID == id && !s.DeletePending)?.Beatmaps.Single().MD5Hash);

        private static string write(byte[] package)
        {
            string file = Path.Combine(Path.GetTempPath(), $"typebeat-{Guid.NewGuid():N}.typb");
            File.WriteAllBytes(file, package);
            return file;
        }

        private static byte[] package(int id, string words)
        {
            using var output = new MemoryStream();

            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("map.osu").Open()))
                    writer.Write(map(id, words));

                using (var writer = new StreamWriter(zip.CreateEntry("audio.mp3").Open()))
                    writer.Write("not a song");
            }

            return output.ToArray();
        }

        private static string map(int id, string words)
        {
            var line = new LyricLine
            {
                RawText = words, StartTime = 1000, EndTime = 3000, SingEndTime = 2800,
                Units = new[]
                {
                    new TimedUnit { Text = words.Split(' ')[0], StartTime = 1000, EndTime = 1900, Source = TimingSource.Explicit },
                    new TimedUnit { Text = words.Split(' ')[1], StartTime = 1900, EndTime = 2800, Source = TimingSource.Explicit },
                },
            };

            var beatmap = new Beatmap
            {
                BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo, DifficultyName = "Normal", OnlineID = id, BeatmapSet = new BeatmapSetInfo { OnlineID = id } },
                Metadata = { Artist = "Synth Rider", Title = "Neon Nights", AudioFile = "audio.mp3" },
                HitObjects = { new TypeBeatHitObject { StartTime = 1000, Line = line, Granularity = TimingGranularity.Word } },
            };

            using var text = new StringWriter();
            TypeBeatBeatmapEncoder.Encode(beatmap, null, text);
            return text.ToString();
        }

        /// <summary>
        /// An update the caller has already settled with the player (song select's button, the review session)
        /// is not asked about a second time.
        /// </summary>
        [Test]
        public void TestAnUpdateTheCallerConfirmedGoesAhead()
        {
            AddStep("update the edited set", () =>
            {
                var local = beatmaps.QueryBeatmapSet(s => s.OnlineID == edited_set_id)!.PerformRead(s => s.Detach());
                downloader.DownloadAsUpdate(local);
            });

            AddAssert("the download began", () => began, () => Is.EqualTo(new[] { edited_set_id }));
            AddAssert("no dialog", () => dialogs, () => Is.Empty);
        }

        private static APIBeatmapSet online(int id) => new APIBeatmapSet { OnlineID = id };
    }
}
