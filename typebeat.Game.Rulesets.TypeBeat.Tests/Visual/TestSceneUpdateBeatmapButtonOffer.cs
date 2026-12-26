// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 449, the surface the player sees: the UPDATE button is driven straight off
    /// <see cref="BeatmapSetInfo.AllBeatmapsUpToDate"/>, so it stays hidden for a set the server only re-stamped
    /// (a rank change: newer online timestamp, every <c>.osu</c> MD5 unchanged) and shows for a changed MD5 or an
    /// online vocals stem the local copy lacks. All buttons of a set show the download of it, whoever began that.
    /// </summary>
    [TestFixture]
    public partial class TestSceneUpdateBeatmapButtonOffer : OsuTestScene
    {
        private const string md5 = "0123456789abcdef0123456789abcdef";
        private const string other_md5 = "fedcba9876543210fedcba9876543210";

        private static readonly DateTimeOffset v2 = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        private PanelUpdateBeatmapButton button = null!;

        private TestDownloader downloader = null!;

        [Cached(typeof(IDialogOverlay))]
        private readonly RecordingDialogOverlay dialogs = new RecordingDialogOverlay();

        [BackgroundDependencyLoader]
        private void load(BeatmapManager beatmaps)
        {
            Dependencies.CacheAs<BeatmapModelDownloader>(downloader = new TestDownloader(beatmaps, API));
        }

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("create button", () => Child = button = new PanelUpdateBeatmapButton
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Scale = new osuTK.Vector2(3),
            });

            AddUntilStep("button loaded", () => button.IsLoaded);
        }

        [Test]
        public void TestARankChangeHidesTheButton()
        {
            AddStep("online MD5 differs", () => button.BeatmapSet = set(other_md5));
            AddUntilStep("button shown", () => button.Alpha == 1);

            AddStep("re-stamped online, same files", () => button.BeatmapSet = set(md5));
            AddUntilStep("button hidden", () => button.Alpha == 0);
        }

        [Test]
        public void TestAChangedMd5ShowsTheButton()
        {
            AddStep("online MD5 differs", () => button.BeatmapSet = set(other_md5));
            AddUntilStep("button shown", () => button.Alpha == 1);
        }

        [Test]
        public void TestAMissingStemShowsTheButton()
        {
            AddStep("online stem, none locally", () =>
            {
                var s = set(md5);
                s.RecordOnlineFileManifest(SetFileManifest.VOCALS_STEM);
                button.BeatmapSet = s;
            });
            AddUntilStep("button shown", () => button.Alpha == 1);
        }

        /// <summary>Moving the beatdrop keeps the map's rank, and the update would still take it.</summary>
        [Test]
        public void TestAnEditThatKeptTheRankIsAskedAbout()
        {
            int began = 0;

            AddStep("outdated, with a beatdrop moved here", () =>
            {
                dialogs.Pushed.Clear();
                downloader.DownloadBegan += _ => began++;

                var s = set(other_md5);
                s.Status = BeatmapOnlineStatus.Ranked;
                s.Beatmaps.Single().LastLocalUpdate = v2.AddDays(-1);
                button.BeatmapSet = s;
            });
            AddUntilStep("button can be pressed", () => button.Alpha == 1 && button.Enabled.Value);
            AddStep("press it", () => button.TriggerClick());

            AddAssert("the player is asked", () => dialogs.Pushed.Single(), Is.InstanceOf<UpdateLocalConfirmationDialog>);
            AddAssert("nothing was downloaded", () => began, () => Is.Zero);
        }

        [Test]
        public void TestEveryButtonOfASetFollowsItsDownload()
        {
            TestRequest request = null!;
            PanelUpdateBeatmapButton[] ofTheSet = null!;
            PanelUpdateBeatmapButton ofAnother = null!;

            AddStep("two buttons of a set, one of another", () =>
            {
                ofTheSet = Enumerable.Range(0, 2).Select(_ => new PanelUpdateBeatmapButton { BeatmapSet = set(other_md5) }).ToArray();
                ofAnother = new PanelUpdateBeatmapButton { BeatmapSet = set(other_md5, 8) };
                Child = new FillFlowContainer { AutoSizeAxes = Axes.Both, Children = ofTheSet.Append(ofAnother).ToArray() };
            });
            AddUntilStep("all can be pressed", () => ofTheSet.Append(ofAnother).All(b => b.IsLoaded && b.Enabled.Value));

            AddStep("something begins a download", () => downloader.Begin(request = new TestRequest(set(other_md5))));
            AddUntilStep("both are busy", () => ofTheSet.All(b => !b.Enabled.Value));
            AddAssert("that of the other set is not", () => ofAnother.Enabled.Value);

            AddStep("half way", () => request.ProgressTo(0.5f));
            AddUntilStep("both show it", () => ofTheSet.All(b => showsProgress(b, 0.5f)));

            AddStep("one becomes that of the other set", () => ofTheSet[1].BeatmapSet = set(other_md5, 8));
            AddAssert("it can be pressed", () => ofTheSet[1].Enabled.Value && !showsProgress(ofTheSet[1], 0.5f));

            AddStep("and back", () => ofTheSet[1].BeatmapSet = set(other_md5));
            AddAssert("it is as busy as before", () => !ofTheSet[1].Enabled.Value && showsProgress(ofTheSet[1], 0.5f));

            AddStep("the download fails", () => request.Cancel());
            AddUntilStep("both can be pressed again", () => ofTheSet.All(b => b.Enabled.Value && !showsProgress(b, 0.5f)));
        }

        private static bool showsProgress(PanelUpdateBeatmapButton button, float progress) => button.ChildrenOfType<Box>().Any(b => Precision.AlmostEquals(b.Width, progress));

        private class RecordingDialogOverlay : IDialogOverlay
        {
            public readonly List<PopupDialog> Pushed = new List<PopupDialog>();

            public PopupDialog? CurrentDialog => null;

            public void Push(PopupDialog dialog) => Pushed.Add(dialog);
        }

        private class TestDownloader : BeatmapModelDownloader
        {
            public TestDownloader(BeatmapManager beatmaps, IAPIProvider api)
                : base(beatmaps, api)
            {
            }

            public void Begin(TestRequest request) => Download(request, null);
        }

        private class TestRequest : DownloadBeatmapSetRequest
        {
            public TestRequest(IBeatmapSetInfo set)
                : base(set, false)
            {
            }

            public void ProgressTo(float progress) => SetProgress(progress);
        }

        private static BeatmapSetInfo set(string onlineMd5, int onlineId = 7)
        {
            var s = new BeatmapSetInfo { OnlineID = onlineId };
            s.Beatmaps.Add(new BeatmapInfo
            {
                MD5Hash = md5,
                OnlineMD5Hash = onlineMd5,
                OnlineID = 11,
                LastOnlineUpdate = v2,
                BeatmapSet = s,
            });
            return s;
        }
    }
}
