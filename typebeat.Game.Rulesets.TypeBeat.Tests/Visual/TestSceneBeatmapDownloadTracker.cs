// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// What a map's download buttons and a room go by. A download whose import failed or was cancelled stayed on "importing", so the
    /// map could not be downloaded again from the same card, page or room.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneBeatmapDownloadTracker : OsuTestScene
    {
        private const int set_id = 78_301;

        private BeatmapManager beatmaps = null!;
        private TestDownloader downloader = null!;
        private BeatmapDownloadTracker tracker = null!;
        private TestRequest request = null!;
        private bool failed;

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            Dependencies.Cache(beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default));
        }

        private void setUp(bool installed, bool importEndsFirst = false)
        {
            AddStep($"a set that is {(installed ? "installed" : "not installed")}, and its tracker", () =>
            {
                Realm.Write(r =>
                {
                    r.RemoveAll<BeatmapSetInfo>();
                    if (installed)
                        r.Add(new BeatmapSetInfo { OnlineID = set_id });
                });

                var online = new APIBeatmapSet { OnlineID = set_id };

                failed = false;
                request = new TestRequest(online);
                downloader = new TestDownloader(beatmaps, API);
                downloader.DownloadFailed += _ => failed = true;

                Child = new DependencyProvidingContainer
                {
                    CachedDependencies = new (Type, object)[] { (typeof(BeatmapModelDownloader), downloader) },
                    Child = tracker = new BeatmapDownloadTracker(online),
                };
            });

            AddUntilStep("state known", () => tracker.State.Value, () => Is.EqualTo(installed ? DownloadState.LocallyAvailable : DownloadState.NotDownloaded));
            AddStep("download it", () =>
            {
                downloader.Begin(request);

                // Between the import, which is told first that the file is there, and the tracker.
                if (importEndsFirst)
                    request.Success += _ => SpinWait.SpinUntil(() => downloader.GetExistingDownload(request.Model) == null, 10000);
            });
            AddUntilStep("downloading", () => tracker.State.Value, () => Is.EqualTo(DownloadState.Downloading));
        }

        [Test]
        public void TestAFailedImportCanBeDownloadedAgain()
        {
            setUp(installed: false);

            AddStep("a damaged file arrives", () => request.Finish(damagedFile()));
            AddUntilStep("the import failed", () => failed);
            AddUntilStep("not downloaded", () => tracker.State.Value, () => Is.EqualTo(DownloadState.NotDownloaded));

            AddStep("download it again", () => downloader.Begin(request = new TestRequest(tracker.TrackedItem)));
            AddUntilStep("downloading", () => tracker.State.Value, () => Is.EqualTo(DownloadState.Downloading));
        }

        [Test]
        public void TestAnImportThatEndsAtOnceIsNotShownAsRunning()
        {
            setUp(installed: false, importEndsFirst: true);

            AddStep("a damaged file arrives", () => request.Finish(damagedFile()));
            AddUntilStep("not downloaded", () => tracker.State.Value, () => Is.EqualTo(DownloadState.NotDownloaded));
        }

        [Test]
        public void TestAFailedImportOfAnUpdateLeavesTheInstalledSet()
        {
            setUp(installed: true);

            AddStep("a damaged file arrives", () => request.Finish(damagedFile()));
            AddUntilStep("the import failed", () => failed);
            AddUntilStep("still installed", () => tracker.State.Value, () => Is.EqualTo(DownloadState.LocallyAvailable));
        }

        [Test]
        public void TestAFailedDownloadOfAnUpdateLeavesTheInstalledSet()
        {
            setUp(installed: true);

            AddStep("the download fails", () => request.Fail(new IOException(@"connection lost")));
            AddUntilStep("the download failed", () => failed);
            AddUntilStep("still installed", () => tracker.State.Value, () => Is.EqualTo(DownloadState.LocallyAvailable));
        }

        [Test]
        public void TestAFailedDownloadCanBeStartedAgain()
        {
            setUp(installed: false);

            AddStep("the download is cancelled", () => request.Cancel());
            AddUntilStep("not downloaded", () => tracker.State.Value, () => Is.EqualTo(DownloadState.NotDownloaded));
        }

        private static string damagedFile()
        {
            string path = Path.Combine(Path.GetTempPath(), $@"{Guid.NewGuid()}.osz");
            File.WriteAllText(path, @"not a map");
            return path;
        }

        private class TestDownloader : BeatmapModelDownloader
        {
            public TestDownloader(BeatmapManager beatmaps, IAPIProvider api)
                : base(beatmaps, api)
            {
            }

            public void Begin(TestRequest request) => Download(request, null);
        }

        private class TestRequest : ArchiveDownloadRequest<IBeatmapSetInfo>
        {
            public TestRequest(IBeatmapSetInfo set)
                : base(set)
            {
            }

            protected override string Target => string.Empty;

            public void Finish(string filename) => TriggerSuccess(filename);
        }
    }
}
