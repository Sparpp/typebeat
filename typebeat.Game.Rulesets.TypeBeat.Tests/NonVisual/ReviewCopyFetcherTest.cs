// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Getting an upload for the review copy (backlog 557, A.5): the review copy routes when the listing carries the upload
    /// history, the whole package otherwise or when the routes stay busy; through the routes, the charts come inline (joined
    /// to their names by hash), files already here are not fetched, a video is skipped by the charts' own Video lines, and a
    /// file gone part way through reads the file list once more.
    /// </summary>
    [TestFixture]
    public class ReviewCopyFetcherTest
    {
        [Test]
        public async Task AnOlderServerGetsThePackage()
        {
            var routes = new RecordingFetcher();
            var package = new RecordingFetcher();

            await fetch(new ChoosingReviewCopyFetcher(routes, package, TimeSpan.Zero), withHistory: false).ConfigureAwait(false);

            Assert.That((routes.Calls, package.Calls), Is.EqualTo((0, 1)));
        }

        [Test]
        public async Task AServerWithTheHistoryGetsTheRoutes()
        {
            var routes = new RecordingFetcher();
            var package = new RecordingFetcher();

            await fetch(new ChoosingReviewCopyFetcher(routes, package, TimeSpan.Zero), withHistory: true).ConfigureAwait(false);

            Assert.That((routes.Calls, package.Calls), Is.EqualTo((1, 0)));
        }

        [Test]
        public async Task BusyRoutesAreAskedAgainOnce()
        {
            var routes = new RecordingFetcher(busy(HttpStatusCode.ServiceUnavailable));
            var package = new RecordingFetcher();

            await fetch(new ChoosingReviewCopyFetcher(routes, package, TimeSpan.Zero), withHistory: true).ConfigureAwait(false);

            Assert.That((routes.Calls, package.Calls), Is.EqualTo((2, 0)));
        }

        [Test]
        public void RoutesStillBusySayTheServerIsBusy()
        {
            // A bare status name, as a body without an error message arrives, counts as much as the server's own words.
            var routes = new RecordingFetcher(busy(HttpStatusCode.TooManyRequests), new WebException(nameof(HttpStatusCode.TooManyRequests)));
            var package = new RecordingFetcher();

            // The whole package is a counted download, and the limit is there to stop exactly that.
            var e = Assert.ThrowsAsync<ReviewCopyException>(() => fetch(new ChoosingReviewCopyFetcher(routes, package, TimeSpan.Zero), withHistory: true));

            Assert.That((routes.Calls, package.Calls), Is.EqualTo((2, 0)));
            Assert.That(e!.Message, Is.EqualTo(ReviewCopyStrings.Busy.ToString()));
        }

        [Test]
        public void OtherFailuresOfTheRoutesAreNotHidden()
        {
            var routes = new RecordingFetcher(busy(HttpStatusCode.NotFound));
            var package = new RecordingFetcher();

            Assert.ThrowsAsync<APIException>(() => fetch(new ChoosingReviewCopyFetcher(routes, package, TimeSpan.Zero), withHistory: true));
            Assert.That(package.Calls, Is.Zero);
        }

        [Test]
        public async Task TheRoutesFetchOnlyWhatIsMissing()
        {
            byte[] chart = chartNaming(@"Video,0,""clip.mp4""", @"1,0,""old-bg.jpg""");
            string chartSha = sha256(chart);

            var fetcher = new TestRoutesFetcher(copyOf(chart,
                (@"Normal.osu", chartSha, chart.Length),
                (@"Normal copy.osu", chartSha, chart.Length),
                (@"audio.mp3", @"a0", 10),
                (@"clip.mp4", @"b0", 1000),
                (@"old-bg.jpg", @"c0", 5),
                (@"sb/extra.png", @"d0", 3),
                (@"extra.png", @"d0", 3)));

            var progress = new List<float>();

            using (var result = await fetcher.FetchAsync(request(present: sha => sha == @"a0", progress: progress.Add), CancellationToken.None).ConfigureAwait(false))
            {
                Assert.Multiple(() =>
                {
                    Assert.That(result.Files.Select(f => f.Filename), Is.EqualTo(new[] { @"Normal.osu", @"Normal copy.osu", @"audio.mp3", @"old-bg.jpg", @"sb/extra.png", @"extra.png" }),
                        "the video named by the chart is left out");

                    Assert.That(result.Files.Where(f => f.Filename.EndsWith(@".osu", StringComparison.Ordinal)).Select(read), Is.All.EqualTo(chart),
                        "one hash, two names, the bytes inline");

                    var audio = result.Files.Single(f => f.Filename == @"audio.mp3");
                    Assert.That((audio.HasContent, audio.SHA256), Is.EqualTo((false, @"a0")), "already here, so only named");

                    // A Video line naming an image is how some old maps name their background: it is fetched.
                    Assert.That(fetcher.Downloads, Is.EqualTo(new[] { @"c0", @"d0" }), "each missing hash once");
                    Assert.That(read(result.Files.Single(f => f.Filename == @"extra.png")), Is.EqualTo(fetcher.ContentOf(@"d0")));

                    Assert.That(progress.Last(), Is.EqualTo(1));
                });
            }

            Assert.That(fetcher.Written.All(path => !File.Exists(path)), Is.True, "the downloaded files are deleted once let go");
        }

        [Test]
        public async Task AVideoThatIsTheAudioIsFetched()
        {
            // An old map made from a video file alone: the file is the audio, and the Video line names it too.
            byte[] chart = chartWithAudio(@"song.mp4", @"Video,0,""song.mp4""");

            var fetcher = new TestRoutesFetcher(copyOf(chart, (@"Normal.osu", sha256(chart), chart.Length), (@"song.mp4", @"e0", 1000), (@"clip.mp4", @"f0", 1000)));

            using (var result = await fetcher.FetchAsync(request(), CancellationToken.None).ConfigureAwait(false))
            {
                Assert.Multiple(() =>
                {
                    Assert.That(result.Files.Select(f => f.Filename), Is.EqualTo(new[] { @"Normal.osu", @"song.mp4", @"clip.mp4" }),
                        "the copy would be silent without it; a video no chart names is fetched as any other file");
                    Assert.That(fetcher.Downloads, Is.EqualTo(new[] { @"e0", @"f0" }));
                });
            }
        }

        [Test]
        public async Task AFileGoneMidwayReadsTheFileListAgain()
        {
            byte[] chart = chartNaming();

            var fetcher = new TestRoutesFetcher(copyOf(chart, (@"Normal.osu", sha256(chart), chart.Length), (@"bg.png", @"c0", 5), (@"audio.mp3", @"d0", 10)))
            {
                GoneOnce = { @"d0" },
            };

            using (var result = await fetcher.FetchAsync(request(), CancellationToken.None).ConfigureAwait(false))
                Assert.That(result.Files.Select(f => f.Filename), Is.EqualTo(new[] { @"Normal.osu", @"bg.png", @"audio.mp3" }));

            Assert.That(fetcher.CopyReads, Is.EqualTo(2));
            Assert.That(fetcher.Written.All(path => !File.Exists(path)), Is.True, "the first attempt's file was deleted too");
        }

        [Test]
        public void AFileGoneTwiceMeansTheMapChanged()
        {
            byte[] chart = chartNaming();

            var fetcher = new TestRoutesFetcher(copyOf(chart, (@"Normal.osu", sha256(chart), chart.Length), (@"audio.mp3", @"d0", 10)))
            {
                AlwaysGone = { @"d0" },
            };

            var e = Assert.ThrowsAsync<ReviewCopyException>(() => fetcher.FetchAsync(request(), CancellationToken.None));

            Assert.That(e!.Message, Is.EqualTo(ReviewCopyStrings.MapChangedWhileFetching.ToString()));
            Assert.That(fetcher.CopyReads, Is.EqualTo(2));
        }

        private static async Task fetch(IReviewCopyFetcher fetcher, bool withHistory)
        {
            using (await fetcher.FetchAsync(request(withHistory), CancellationToken.None).ConfigureAwait(false))
            {
            }
        }

        private static ReviewCopyFetchRequest request(bool withHistory = true, Func<string, bool>? present = null, Action<float>? progress = null)
        {
            var listing = new APIMapReviewList
            {
                SetId = 5501,
                VersionNo = 2,
                Beatmaps = { new APIMapReviewBeatmap { Id = 5511, Checksum = "00000000000000000000000000000000" } },
                OsuHistory = withHistory ? new List<APIMapReviewOsuVersion>() : null,
            };

            return new ReviewCopyFetchRequest(listing, progress ?? (_ => { }), present ?? (_ => false));
        }

        private static APIException busy(HttpStatusCode status) => new APIException(@"busy", null, status);

        private static byte[] chartNaming(params string[] events) => chartWithAudio(@"audio.mp3", events);

        private static byte[] chartWithAudio(string audio, params string[] events)
            => Encoding.UTF8.GetBytes($"osu file format v14\n\n[General]\nAudioFilename: {audio}\n\n[Events]\n" + string.Join('\n', events) + "\n\n[Lyrics]\n");

        private static APIMapReviewCopy copyOf(byte[] chart, params (string Name, string Sha, long Size)[] files) => new APIMapReviewCopy
        {
            VersionNo = 2,
            Files = files.Select(f => new APIMapReviewCopyFile { Filename = f.Name, Sha256 = f.Sha, Size = f.Size }).ToList(),
            Charts = { new APIMapReviewCopyChart { Sha256 = sha256(chart), Content = chart } },
        };

        private static string sha256(byte[] content)
        {
            using (var stream = new MemoryStream(content))
                return stream.ComputeSHA2Hash();
        }

        private static byte[] read(ReviewCopyFile file)
        {
            using (var stream = file.OpenRead()!)
                return stream.ReadAllBytesToArray();
        }

        /// <summary>
        /// The routes, with the server's answers made in the test: the copy's file list, and each file's bytes written to a
        /// temporary file as a download would be.
        /// </summary>
        private class TestRoutesFetcher : InlineChartsReviewCopyFetcher
        {
            public readonly List<string> Downloads = new List<string>();
            public readonly List<string> Written = new List<string>();

            /// <summary>Hashes that answer 404 the first time they are asked for.</summary>
            public readonly HashSet<string> GoneOnce = new HashSet<string>();

            /// <summary>Hashes that always answer 404.</summary>
            public readonly HashSet<string> AlwaysGone = new HashSet<string>();

            public int CopyReads;

            private readonly APIMapReviewCopy copy;

            public TestRoutesFetcher(APIMapReviewCopy copy)
                : base(null!)
            {
                this.copy = copy;
            }

            public byte[] ContentOf(string sha) => Encoding.UTF8.GetBytes($"contents of {sha}");

            protected override Task<APIMapReviewCopy> FetchCopyAsync(long setId, CancellationToken cancellationToken)
            {
                CopyReads++;
                return Task.FromResult(copy);
            }

            protected override Task<string> DownloadFileAsync(long setId, string sha256, Action<long> progress, CancellationToken cancellationToken)
            {
                if (AlwaysGone.Contains(sha256) || GoneOnce.Remove(sha256))
                    throw new APIException(@"not found", null, HttpStatusCode.NotFound);

                Downloads.Add(sha256);

                string path = Path.GetTempFileName();
                File.WriteAllBytes(path, ContentOf(sha256));
                Written.Add(path);

                progress(1);
                return Task.FromResult(path);
            }
        }

        private class RecordingFetcher : IReviewCopyFetcher
        {
            public int Calls;

            private readonly Queue<Exception> failures;

            /// <param name="failures">What the first calls fail with, in turn; the rest succeed.</param>
            public RecordingFetcher(params Exception[] failures)
            {
                this.failures = new Queue<Exception>(failures);
            }

            public Task<ReviewCopyFetch> FetchAsync(ReviewCopyFetchRequest request, CancellationToken cancellationToken)
            {
                Calls++;

                if (failures.TryDequeue(out var failure))
                    throw failure;

                return Task.FromResult(new ReviewCopyFetch(Array.Empty<ReviewCopyFile>()));
            }
        }
    }
}
