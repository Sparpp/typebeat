// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Models;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit.Review;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The hidden review copy (backlog 557, R1) against a real realm and a real file store, with the server faked: the copy
    /// keeps the upload's ids and md5s and never reaches realm, the reviewer's own copy is untouched, files are shared by
    /// hash, the disk cache rebuilds a copy with no network while the listing matches, and a fetched upload that does not
    /// match the listing is checked against a fresh listing once before the request fails.
    /// </summary>
    [TestFixture]
    public class ReviewCopyTest
    {
        private const string realm_filename = "client.realm";

        private static readonly string normal_v1 = Chart(NORMAL_ID, @"Normal", @"hello");
        private static readonly string normal_v2 = Chart(NORMAL_ID, @"Normal", @"hullo");
        private static readonly string normal_v3 = Chart(NORMAL_ID, @"Normal", @"howdy");
        private static readonly string hard_v2 = Chart(HARD_ID, @"Hard", @"goodbye");

        private string directory = null!;
        private SynchronousRealmTestContext context = null!;
        private NativeStorage storage = null!;
        private RealmAccess realm = null!;
        private FakeServer server = null!;
        private readonly List<ReviewCopySource> sources = new List<ReviewCopySource>();

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "typebeat-review-copy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            LyricBeatmapDecoder.Register();

            context = new SynchronousRealmTestContext();
            storage = new NativeStorage(Path.Combine(directory, "data"));
            realm = new RealmAccess(storage, realm_filename);
            realm.Write(r => r.Add(new RulesetInfo("typebeat", "type!beat", "typebeat.Game.Rulesets.TypeBeat.TypeBeatRuleset, typebeat.Game.Rulesets.TypeBeat", 0) { Available = true }));

            server = new FakeServer(directory);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var source in sources)
                source.Dispose();

            sources.Clear();
            realm.Dispose();
            context.Dispose();

            try { Directory.Delete(directory, true); } catch { }
        }

        [Test]
        public async Task TheCopyKeepsTheUploadsIdentityAndLeavesRealmAlone()
        {
            await importReviewersCopy(normal_v1).ConfigureAwait(false);
            setReviewersOffset(NORMAL_ID, 37);

            var before = snapshotReviewersSet();
            int setsBefore = realm.Run(r => r.All<BeatmapSetInfo>().Count());
            int fileRowsBefore = realm.Run(r => r.All<RealmFile>().Count());
            int filesOnDiskBefore = filesOnDisk();

            var listing = Listing(2, (NORMAL_ID, normal_v2), (HARD_ID, hard_v2));
            server.Serve(listing, normal_v2, hard_v2);

            var copy = await ensure(createSource(), listing).ConfigureAwait(false);

            Assert.That(copy, Is.Not.Null);

            Assert.Multiple(() =>
            {
                Assert.That(copy!.SetId, Is.EqualTo(SET_ID));
                Assert.That(copy.VersionNo, Is.EqualTo(2));
                Assert.That(copy.BeatmapSet.OnlineID, Is.EqualTo(SET_ID));
                Assert.That(copy.BeatmapSet.IsManaged, Is.False);
                Assert.That(copy.Matches(listing), Is.True);

                Assert.That(copy.Difficulties.Select(d => d.OnlineId), Is.EqualTo(new[] { NORMAL_ID, HARD_ID }), "listing order");
                Assert.That(copy.BeatmapSet.Beatmaps.Select(b => (long)b.OnlineID), Is.EqualTo(new[] { NORMAL_ID, HARD_ID }));
                Assert.That(copy.BeatmapSet.Beatmaps.Select(b => b.MD5Hash), Is.EqualTo(new[] { MD5(normal_v2), MD5(hard_v2) }));
                Assert.That(copy.BeatmapSet.Beatmaps.All(b => b.BeatmapSet == copy.BeatmapSet), Is.True);

                // Computed straight from the ruleset, since nothing processes an unmanaged set.
                Assert.That(copy.BeatmapSet.Beatmaps.All(b => b.StarRating >= 0), Is.True, "star rating");
                Assert.That(copy.BeatmapSet.Beatmaps.All(StoredBeatmapFacts.IsProcessed), Is.True, "typing facts");
                Assert.That(copy.BeatmapSet.Beatmaps.All(b => b.Length > 0), Is.True, "length");

                // The reviewer's per-map offset comes along, for the difficulty they have.
                Assert.That(copy.ForOnlineId(NORMAL_ID)!.BeatmapInfo.UserSettings.Offset, Is.EqualTo(37));
                Assert.That(copy.ForOnlineId(HARD_ID)!.BeatmapInfo.UserSettings.Offset, Is.EqualTo(0));

                // Nothing reached realm, and the reviewer's own copy is exactly as it was.
                Assert.That(realm.Run(r => r.All<BeatmapSetInfo>().Count()), Is.EqualTo(setsBefore));
                Assert.That(copy.Difficulties.All(d => realm.Run(r => r.Find<BeatmapInfo>(d.LocalId) == null)), Is.True);
                Assert.That(snapshotReviewersSet(), Is.EqualTo(before));

                // The charts are in the file store, rows and all, so the working beatmap reads them like any other.
                foreach (var difficulty in copy.Difficulties)
                {
                    Assert.That(realm.Run(r => r.Find<RealmFile>(difficulty.SHA256) != null), Is.True, $"row for {difficulty.Filename}");
                    Assert.That(storage.GetStorageForDirectory("files").Exists(new RealmFile { Hash = difficulty.SHA256 }.GetStoragePath()), Is.True);
                    Assert.That(difficulty.BeatmapInfo.Path, Is.EqualTo(difficulty.Filename));
                }

                // The audio and background the reviewer already has are the same rows: only the two new charts were added.
                Assert.That(copy.BeatmapSet.GetFile(AUDIO)!.File.Hash, Is.EqualTo(reviewersFileHash(AUDIO)));
                Assert.That(copy.BeatmapSet.GetFile(BACKGROUND)!.File.Hash, Is.EqualTo(reviewersFileHash(BACKGROUND)));
                Assert.That(realm.Run(r => r.All<RealmFile>().Count()), Is.EqualTo(fileRowsBefore + 2));
                Assert.That(filesOnDisk(), Is.EqualTo(filesOnDiskBefore + 2));

                // The downloaded package was read and deleted.
                Assert.That(server.Downloads, Has.Count.EqualTo(1));
                Assert.That(File.Exists(server.Downloads[0]), Is.False);

                // And the copy is on disk for the next visit.
                Assert.That(storage.Exists($"{ReviewCopyCache.PathFor(SET_ID)}/{ReviewCopyCache.ENTRY_FILENAME}"), Is.True);
                Assert.That(storage.Exists($"{ReviewCopyCache.PathFor(SET_ID)}/{SHA256(Bytes(normal_v2))}.osu"), Is.True);
            });
        }

        [Test]
        public async Task TheSameUploadKeepsTheSameCopyWithinASession()
        {
            var listing = Listing(2, (NORMAL_ID, normal_v2), (HARD_ID, hard_v2));
            server.Serve(listing, normal_v2, hard_v2);

            var source = createSource();
            var first = await ensure(source, listing).ConfigureAwait(false);
            var second = await ensure(source, Listing(2, (HARD_ID, hard_v2), (NORMAL_ID, normal_v2))).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(second, Is.SameAs(first));
                Assert.That(source.Copy, Is.SameAs(first));
                Assert.That(server.FetchCount, Is.EqualTo(1));
            });
        }

        [Test]
        public async Task TheCacheRebuildsTheCopyWithNoNetwork()
        {
            await importReviewersCopy(normal_v1).ConfigureAwait(false);

            var listing = Listing(2, (NORMAL_ID, normal_v2), (HARD_ID, hard_v2));
            server.Serve(listing, normal_v2, hard_v2);

            var first = await ensure(createSource(), listing).ConfigureAwait(false);

            // A later editing visit, after a restart: the cleanup at start removes every file row nothing uses, the copy's
            // charts among them. Only the disk cache still has them.
            new RealmFileStore(realm, storage).Cleanup();
            Assert.That(realm.Run(r => r.Find<RealmFile>(first!.Difficulties[0].SHA256)), Is.Null, "the restart cleaned the charts up");

            var again = await ensure(createSource(), listing).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(server.FetchCount, Is.EqualTo(1), "no second download");
                Assert.That(again, Is.Not.Null.And.Not.SameAs(first));
                Assert.That(again!.Matches(listing), Is.True);
                Assert.That(again.BeatmapSet.Beatmaps.Select(b => b.MD5Hash), Is.EqualTo(first!.BeatmapSet.Beatmaps.Select(b => b.MD5Hash)));
                Assert.That(again.Difficulties.All(d => realm.Run(r => r.Find<RealmFile>(d.SHA256) != null)), Is.True, "the charts were registered again");
            });
        }

        [Test]
        public async Task AFileOnlyTheCopyHadIsFetchedAgainAfterARestart()
        {
            await importReviewersCopy(normal_v1).ConfigureAwait(false);

            var listing = Listing(2, (NORMAL_ID, normal_v2));
            server.Serve(listing, new[] { normal_v2 }, (@"vocals.ogg", Bytes(@"a stem nobody else has")));

            await ensure(createSource(), listing).ConfigureAwait(false);

            new RealmFileStore(realm, storage).Cleanup();

            var again = await ensure(createSource(), listing).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(server.FetchCount, Is.EqualTo(2), "the stem is gone from the store, so the cache cannot serve");
                Assert.That(again!.BeatmapSet.GetFile(@"vocals.ogg"), Is.Not.Null);
            });
        }

        [Test]
        public async Task AVideoThatIsTheAudioIsNeverLeftOut()
        {
            // The reviewer has the rest of the map's files, so the only one the cache could be missing is the audio.
            await importReviewersCopy(normal_v1).ConfigureAwait(false);

            // An old map made from a video file alone: its audio is the video, which its Video line names too.
            string normal = Chart(NORMAL_ID, @"Normal", @"hullo", audio: @"song.mp4", video: @"song.mp4");
            var listing = Listing(2, (NORMAL_ID, normal));
            server.Serve(listing, new[] { normal }, (@"song.mp4", Bytes(@"a song kept in a video")));

            var first = await ensure(createSource(), listing).ConfigureAwait(false);
            Assert.That(first!.BeatmapSet.GetFile(@"song.mp4"), Is.Not.Null, "the package carries it");

            // A restart: the cleanup removes every file nothing else uses, the audio among them. Only the cache still lists it.
            new RealmFileStore(realm, storage).Cleanup();

            // The cache itself says so, rather than leaving the builder to find the audio missing.
            var cache = new ReviewCopyCache(storage);
            var builder = new ReviewCopyBuilder(realm, storage, id => id == 0 ? new TypeBeatRuleset().RulesetInfo : null);
            Assert.That(cache.CanServe(cache.Read(SET_ID)!, listing, builder.IsPresentLocally), Is.False, "the cache cannot serve a copy whose audio is gone");

            var again = await ensure(createSource(), listing).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(server.FetchCount, Is.EqualTo(2), "the cache cannot make a copy whose audio is gone");
                Assert.That(again!.BeatmapSet.GetFile(@"song.mp4"), Is.Not.Null, "the copy is not silent");
            });
        }

        [Test]
        public void TheBuilderLeavesOutOnlyVideosThatAreNotTheAudio()
        {
            string normal = Chart(NORMAL_ID, @"Normal", @"hullo", audio: @"song.mp4", video: @"song.mp4");
            var listing = Listing(2, (NORMAL_ID, normal));
            var builder = new ReviewCopyBuilder(realm, storage, id => id == 0 ? new TypeBeatRuleset().RulesetInfo : null);
            var charts = new[] { builder.ReadChart(NORMAL_FILE, Bytes(normal)) };

            var clip = ReviewCopyFile.ByHash(@"clip.mp4", SHA256(Bytes(@"a clip")), 6);
            var song = ReviewCopyFile.ByHash(@"song.mp4", SHA256(Bytes(@"a song kept in a video")), 22);

            Assert.Multiple(() =>
            {
                Assert.That(builder.Build(listing, charts, new[] { clip }, CancellationToken.None).BeatmapSet.GetFile(@"clip.mp4"), Is.Null,
                    "a video is never required");

                var e = Assert.Throws<ReviewCopyMissingFileException>(() => builder.Build(listing, charts, new[] { clip, song }, CancellationToken.None));
                Assert.That(e!.Filename, Is.EqualTo(@"song.mp4"), "unless it is the audio");
            });
        }

        [Test]
        public async Task AChangedChecksumRebuildsTheCopy()
        {
            var v2 = Listing(2, (NORMAL_ID, normal_v2), (HARD_ID, hard_v2));
            server.Serve(v2, normal_v2, hard_v2);

            var source = createSource();
            var first = await ensure(source, v2).ConfigureAwait(false);

            var v3 = Listing(3, (NORMAL_ID, normal_v3), (HARD_ID, hard_v2));
            server.Serve(v3, normal_v3, hard_v2);

            var second = await ensure(source, v3).ConfigureAwait(false);
            string folder = ReviewCopyCache.PathFor(SET_ID);

            Assert.Multiple(() =>
            {
                Assert.That(server.FetchCount, Is.EqualTo(2));
                Assert.That(second, Is.Not.SameAs(first));
                Assert.That(second!.VersionNo, Is.EqualTo(3));
                Assert.That(second.ForOnlineId(NORMAL_ID)!.MD5, Is.EqualTo(MD5(normal_v3)));
                Assert.That(source.Copy, Is.SameAs(second));

                // The cache folder was replaced, not added to.
                Assert.That(storage.Exists($"{folder}/{SHA256(Bytes(normal_v2))}.osu"), Is.False);
                Assert.That(storage.Exists($"{folder}/{SHA256(Bytes(normal_v3))}.osu"), Is.True);
                Assert.That(storage.Exists($"{folder}/{SHA256(Bytes(hard_v2))}.osu"), Is.True);
            });

            // The same version with another checksum is rebuilt too.
            var changed = Listing(3, (NORMAL_ID, normal_v2), (HARD_ID, hard_v2));
            server.Serve(changed, normal_v2, hard_v2);

            var third = await ensure(source, changed).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(server.FetchCount, Is.EqualTo(3));
                Assert.That(third, Is.Not.SameAs(second));
                Assert.That(third!.ForOnlineId(NORMAL_ID)!.MD5, Is.EqualTo(MD5(normal_v2)));
            });
        }

        [Test]
        public async Task AMismatchReadsTheListingOnceThenFails()
        {
            // The listing says version 3, but the server keeps handing out version 2.
            var v3 = Listing(3, (NORMAL_ID, normal_v3), (HARD_ID, hard_v2));
            server.Serve(v3, normal_v2, hard_v2);

            var source = createSource();
            var copy = await ensure(source, v3).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(copy, Is.Null);
                Assert.That(source.Copy, Is.Null);
                Assert.That(source.State.Value.Phase, Is.EqualTo(ReviewCopyPhase.Failed));
                Assert.That(source.State.Value.Message, Is.EqualTo(ReviewCopyStrings.MapChangedWhileFetching.ToString()));
                Assert.That(server.ListingReads, Is.EqualTo(1), "the listing is read again once");
                Assert.That(server.FetchCount, Is.EqualTo(2), "and the upload fetched once more against it");
                Assert.That(server.Downloads.All(d => !File.Exists(d)), Is.True, "every download is deleted");
                Assert.That(storage.ExistsDirectory(ReviewCopyCache.PathFor(SET_ID)), Is.False, "nothing cached");
            });

            // Asking again starts over.
            server.Serve(v3, normal_v3, hard_v2);
            Assert.That(await ensure(source, v3).ConfigureAwait(false), Is.Not.Null);
        }

        [Test]
        public async Task AListingThatWasAlreadyStaleIsCorrectedByReadingItAgain()
        {
            // The editor's listing is of version 2; by the time of the download, version 3 is up.
            var v2 = Listing(2, (NORMAL_ID, normal_v2), (HARD_ID, hard_v2));
            var v3 = Listing(3, (NORMAL_ID, normal_v3), (HARD_ID, hard_v2));
            server.Serve(v3, normal_v3, hard_v2);

            var copy = await ensure(createSource(), v2).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(copy, Is.Not.Null);
                Assert.That(copy!.VersionNo, Is.EqualTo(3));
                Assert.That(copy.Matches(v3), Is.True);
                Assert.That(copy.Matches(v2), Is.False, "the caller can tell its listing is stale");
                Assert.That(server.ListingReads, Is.EqualTo(1));
                Assert.That(server.FetchCount, Is.EqualTo(1), "the download in hand was used");
            });
        }

        [Test]
        public async Task CancellingStopsTheFetchAndKeepsNothing()
        {
            var listing = Listing(2, (NORMAL_ID, normal_v2));
            server.Serve(listing, normal_v2);
            server.Hold = true;

            var source = createSource();
            bool ready = false;

            source.Ensure(listing, _ => ready = true);

            await waitFor(() => source.State.Value.Phase == ReviewCopyPhase.Fetching).ConfigureAwait(false);
            source.Cancel();

            await waitFor(() => server.Cancelled).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(source.State.Value, Is.EqualTo(ReviewCopyState.IDLE));
                Assert.That(source.Copy, Is.Null);
                Assert.That(ready, Is.False);
            });
        }

        [Test]
        public async Task ForgettingASetDropsItsCopyAndItsCache()
        {
            var listing = Listing(2, (NORMAL_ID, normal_v2));
            server.Serve(listing, normal_v2);

            var source = createSource();
            await ensure(source, listing).ConfigureAwait(false);
            Assert.That(storage.ExistsDirectory(ReviewCopyCache.PathFor(SET_ID)), Is.True);

            source.Forget(SET_ID);

            Assert.Multiple(() =>
            {
                Assert.That(source.Copy, Is.Null);
                Assert.That(storage.ExistsDirectory(ReviewCopyCache.PathFor(SET_ID)), Is.False);
            });
        }

        [Test]
        public async Task ForgettingASetWhileItsCopyIsWrittenLeavesNothingOnDisk()
        {
            var listing = Listing(2, (NORMAL_ID, normal_v2));
            server.Serve(listing, normal_v2);

            var cache = new HeldWriteCache(storage);
            var source = createSource(cache);

            source.Ensure(listing);
            Assert.That(cache.Writing.Wait(TimeSpan.FromSeconds(30)), Is.True, "the copy was never written");

            // The session ends with nothing unsent while the copy it fetched is being written.
            var forgetting = Task.Run(() => source.Forget(SET_ID));
            await Task.WhenAny(forgetting, Task.Delay(300)).ConfigureAwait(false);

            cache.Release.Set();
            await forgetting.ConfigureAwait(false);
            Assert.That(cache.Written.Wait(TimeSpan.FromSeconds(30)), Is.True, "the write never finished");

            Assert.Multiple(() =>
            {
                Assert.That(storage.ExistsDirectory(ReviewCopyCache.PathFor(SET_ID)), Is.False, "nothing written back after the drop");
                Assert.That(source.Copy, Is.Null);
            });
        }

        [Test]
        public void HeldEditsOfDifficultiesThatNoLongerExistAreSweptAway()
        {
            var store = new ReviewHeldEditsStore(storage);
            var kept = Guid.NewGuid();
            var gone = Guid.NewGuid();

            store.Save(new ReviewHeldEdits(kept, @"0123456789abcdef0123456789abcdef", @"kept"));
            store.Save(new ReviewHeldEdits(gone, @"0123456789abcdef0123456789abcdef", @"gone"));

            int removed = store.SweepOrphans(id => id == kept);

            Assert.Multiple(() =>
            {
                Assert.That(removed, Is.EqualTo(1));
                Assert.That(store.Load(kept)?.State, Is.EqualTo(@"kept"));
                Assert.That(store.Exists(gone), Is.False);
            });
        }

        [Test]
        public void TheSweepRemovesOnlyCopiesLeftAloneForThirtyDays()
        {
            var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

            writeEntry(111, now - TimeSpan.FromDays(31));
            writeEntry(222, now - TimeSpan.FromDays(29));

            // A folder with no readable entry goes by its own time, which is now.
            storage.GetStorageForDirectory($"{ReviewCopyCache.SETS_DIRECTORY}/333");

            // The rest of review-copies/ is the session's, and the sweep leaves it alone.
            using (var held = storage.GetStorageForDirectory($"{ReviewCopyCache.DIRECTORY}/held").CreateFileSafely("x.json"))
                held.WriteByte(1);

            int removed = new ReviewCopyCache(storage).Sweep(now);

            Assert.Multiple(() =>
            {
                Assert.That(removed, Is.EqualTo(1));
                Assert.That(storage.ExistsDirectory(ReviewCopyCache.PathFor(111)), Is.False);
                Assert.That(storage.ExistsDirectory(ReviewCopyCache.PathFor(222)), Is.True);
                Assert.That(storage.ExistsDirectory(ReviewCopyCache.PathFor(333)), Is.True);
                Assert.That(storage.Exists($"{ReviewCopyCache.DIRECTORY}/held/x.json"), Is.True);
            });

            void writeEntry(long setId, DateTimeOffset written)
            {
                using (var stream = storage.GetStorageForDirectory(ReviewCopyCache.PathFor(setId)).CreateFileSafely(ReviewCopyCache.ENTRY_FILENAME))
                using (var writer = new StreamWriter(stream))
                    writer.Write($@"{{ ""version"": 1, ""set_id"": {setId}, ""version_no"": 1, ""written"": ""{written:O}"", ""files"": [], ""beatmaps"": [] }}");
            }
        }

        // ---- helpers ----

        private ReviewCopySource createSource(ReviewCopyCache? cache = null)
        {
            var source = new ReviewCopySource(new ReviewCopyBuilder(realm, storage, id => id == 0 ? new TypeBeatRuleset().RulesetInfo : null), cache ?? new ReviewCopyCache(storage),
                server, server.ReadListing, action => action());

            sources.Add(source);
            return source;
        }

        /// <summary>
        /// Asks <paramref name="source"/> for a copy, and waits for it or for the request to fail (null).
        /// </summary>
        private static async Task<ReviewCopy?> ensure(ReviewCopySource source, APIMapReviewList listing)
        {
            var done = new TaskCompletionSource<ReviewCopy?>(TaskCreationOptions.RunContinuationsAsynchronously);

            void onState(ValueChangedEvent<ReviewCopyState> state)
            {
                if (state.NewValue.Phase == ReviewCopyPhase.Failed)
                    done.TrySetResult(null);
            }

            source.State.ValueChanged += onState;

            try
            {
                source.Ensure(listing, copy => done.TrySetResult(copy));

                var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(30))).ConfigureAwait(false);
                Assert.That(finished, Is.SameAs(done.Task), "the request never finished");

                return await done.Task.ConfigureAwait(false);
            }
            finally
            {
                source.State.ValueChanged -= onState;
            }
        }

        private static async Task waitFor(Func<bool> condition)
        {
            var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(30);

            while (!condition())
            {
                Assert.That(DateTime.UtcNow, Is.LessThan(timeout), "timed out");
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        private async Task importReviewersCopy(string chart)
        {
            string package = Package(Path.Combine(directory, $"own-{Guid.NewGuid():N}.osz"), Media().Append((NORMAL_FILE, Bytes(chart))));
            var imported = await new BeatmapImporter(storage, realm).Import(new ImportTask(package)).ConfigureAwait(false);
            Assert.That(imported, Is.Not.Null, "the reviewer's own copy did not import");
        }

        private void setReviewersOffset(long beatmapId, double offset)
        {
            int id = (int)beatmapId;
            realm.Write(r => r.All<BeatmapInfo>().Single(b => b.OnlineID == id).UserSettings.Offset = offset);
        }

        private string snapshotReviewersSet() => realm.Run(r =>
        {
            var set = r.All<BeatmapSetInfo>().Single();
            return $"{set.ID} {set.OnlineID} {set.DeletePending} " + string.Join(@",", set.Beatmaps.Select(b => $"{b.ID}:{b.OnlineID}:{b.MD5Hash}:{b.UserSettings.Offset}"));
        });

        private string reviewersFileHash(string filename) => realm.Run(r => r.All<BeatmapSetInfo>().Single().Files.Single(f => f.Filename == filename).File.Hash);

        private int filesOnDisk()
        {
            string files = storage.GetFullPath("files");
            return Directory.Exists(files) ? Directory.GetFiles(files, "*", SearchOption.AllDirectories).Length : 0;
        }

        /// <summary>
        /// The disk cache, with each write held at its start until the test lets it go.
        /// </summary>
        private class HeldWriteCache : ReviewCopyCache
        {
            public readonly ManualResetEventSlim Writing = new ManualResetEventSlim();
            public readonly ManualResetEventSlim Release = new ManualResetEventSlim();
            public readonly ManualResetEventSlim Written = new ManualResetEventSlim();

            public HeldWriteCache(Storage storage)
                : base(storage)
            {
            }

            public override void Write(ReviewCopy copy, DateTimeOffset now)
            {
                Writing.Set();
                Release.Wait(TimeSpan.FromSeconds(30));

                try
                {
                    base.Write(copy, now);
                }
                finally
                {
                    Written.Set();
                }
            }
        }

        /// <summary>
        /// The server: hands out the package of its current upload as a fresh download each time, and its listing.
        /// </summary>
        private class FakeServer : IReviewCopyFetcher
        {
            public readonly List<string> Downloads = new List<string>();

            public int FetchCount;
            public int ListingReads;

            /// <summary>
            /// Makes a fetch wait until it is cancelled.
            /// </summary>
            public bool Hold;

            public volatile bool Cancelled;

            private readonly string directory;
            private string package = string.Empty;
            private APIMapReviewList listing = new APIMapReviewList();

            public FakeServer(string directory)
            {
                this.directory = directory;
            }

            public void Serve(APIMapReviewList current, params string[] charts) => Serve(current, charts, Array.Empty<(string, byte[])>());

            public void Serve(APIMapReviewList current, string[] charts, params (string Name, byte[] Content)[] extra)
            {
                listing = current;

                var files = Media().Concat(extra).ToList();

                foreach (string chart in charts)
                {
                    string name = chart.Contains($"BeatmapID:{HARD_ID}") ? HARD_FILE : NORMAL_FILE;
                    files.Add((name, Bytes(chart)));
                }

                package = Package(Path.Combine(directory, $"server-{Guid.NewGuid():N}.osz"), files);
            }

            public async Task<ReviewCopyFetch> FetchAsync(ReviewCopyFetchRequest request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref FetchCount);

                if (Hold)
                {
                    try
                    {
                        await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        Cancelled = cancellationToken.IsCancellationRequested;
                    }
                }

                string download = Path.Combine(directory, $"download-{Guid.NewGuid():N}.osz");
                File.Copy(package, download);

                lock (Downloads)
                    Downloads.Add(download);

                request.ReportProgress(1);
                return PackageReviewCopyFetcher.OpenPackage(download);
            }

            public Task<APIMapReviewList> ReadListing(long setId, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref ListingReads);
                return Task.FromResult(listing);
            }
        }
    }
}
