// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;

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

        [Test]
        public void TestASetWithoutLocalEditsDownloads()
        {
            AddStep("download the untouched set", () => downloader.Download(online(untouched_set_id)));
            AddStep("download a set that is not here, automatically", () => downloader.Download(online(absent_set_id), isAutomaticDownload: true));

            AddAssert("both downloads began", () => began, () => Is.EqualTo(new[] { untouched_set_id, absent_set_id }));
            AddAssert("no dialog", () => dialogs, () => Is.Empty);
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
