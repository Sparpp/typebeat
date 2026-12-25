// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Beatmaps.Drawables.Cards.Buttons;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.FirstRunSetup;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The install carries no maps, so the first-run setup offers the server's community recommended sets after the UI
    /// scale and gameplay preset steps. A list still loading shows the step with a spinner; one that fails to load or comes back empty leaves
    /// the step out without a trace, forwards and back, and moves a player who is on it to the next step. "Download all"
    /// queues only the sets that are still missing, through the downloader the cards track, and is disabled while
    /// nothing is.
    /// </summary>
    [TestFixture]
    public partial class TestSceneFirstRunRecommendedMaps : OsuManualInputManagerTestScene
    {
        // Far above any id another scene writes into the shared test realm.
        private const int first_set_id = 917_300_001;

        public enum ListAnswer
        {
            Fails,
            Empty,
            Sets,

            /// <summary>Not answered until <see cref="answerTheList"/>.</summary>
            Pending,
        }

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmapManager { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private Container? host;
        private FirstRunSetupOverlay overlay = null!;
        private BeatmapModelDownloader downloader = null!;
        private TestPreviewTrackManager previews = null!;

        private ListAnswer answer;
        private GetRecommendedBeatmapSetsRequest? listRequest;
        private bool recommendedStepShown;
        private APIBeatmapSet[] recommended = Array.Empty<APIBeatmapSet>();
        private readonly List<int> downloadsRequested = new List<int>();
        private readonly List<DownloadBeatmapSetRequest> downloadRequests = new List<DownloadBeatmapSetRequest>();

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("reset", () =>
            {
                host?.Expire();
                host = null;
                listRequest = null;
                recommendedStepShown = false;
                downloadsRequested.Clear();
                downloadRequests.Clear();
                recommended = Enumerable.Range(0, 6).Select(createSet).ToArray();
                removeLocalSets();

                dummyApi.HandleRequest = request =>
                {
                    switch (request)
                    {
                        case GetRecommendedBeatmapSetsRequest list:
                            listRequest = list;

                            if (answer != ListAnswer.Pending)
                                respond(list, answer);

                            return true;

                        case DownloadBeatmapSetRequest download:
                            // Left unanswered: the download stays in flight, which is all a card or "Download all" can see.
                            downloadsRequested.Add(download.Model.OnlineID);
                            downloadRequests.Add(download);
                            return true;

                        default:
                            return false;
                    }
                };
            });
        }

        [TearDownSteps]
        public void TearDownSteps() => AddStep("remove the local sets", removeLocalSets);

        [Test]
        public void TestAFailedListIsSkipped()
        {
            showWizard(ListAnswer.Fails);
            waitForTheList();

            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            AddAssert("the next button does not name the step", () => namesRecommendedStep(), () => Is.False);

            next<ScreenLocalAligner>();
            back<ScreenGameplayPreset>();
            back<ScreenUIScale>();
            back<ScreenWelcome>();
            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            next<ScreenLocalAligner>();
            AddAssert("the step was never shown", () => recommendedStepShown, () => Is.False);
        }

        [Test]
        public void TestAnEmptyListIsSkipped()
        {
            showWizard(ListAnswer.Empty);
            waitForTheList();

            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            AddAssert("the next button does not name the step", () => namesRecommendedStep(), () => Is.False);

            next<ScreenLocalAligner>();
            back<ScreenGameplayPreset>();
            AddAssert("the step was never shown", () => recommendedStepShown, () => Is.False);
        }

        [Test]
        public void TestTheGameplayPresetStepComesRightAfterUIScale()
        {
            // With a list to show, so a step ahead of the presets would be seen.
            showWizard(ListAnswer.Sets);
            waitForTheList();
            AddUntilStep("the list arrived", () => overlay.RecommendedBeatmapSets.Value?.Count, () => Is.EqualTo(recommended.Length));

            next<ScreenUIScale>();
            AddAssert("the next button names it", () => overlay.NextButton!.Text.ToString(),
                () => Does.Contain(FirstRunSetupOverlayStrings.GameplayPreset.ToString()));

            next<ScreenGameplayPreset>();
            back<ScreenUIScale>();
        }

        [Test]
        public void TestALoadedListIsShownAfterTheGameplayPreset()
        {
            showWizard(ListAnswer.Sets);
            waitForTheList();
            AddUntilStep("the list arrived", () => overlay.RecommendedBeatmapSets.Value?.Count, () => Is.EqualTo(recommended.Length));

            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            AddAssert("the next button names the step", () => namesRecommendedStep(), () => Is.True);

            next<ScreenRecommendedMaps>();
            AddUntilStep("a card per set", () => cards().Select(c => c.BeatmapSet.OnlineID),
                () => Is.EquivalentTo(recommended.Select(s => s.OnlineID)));

            next<ScreenLocalAligner>();
            back<ScreenRecommendedMaps>();
            back<ScreenGameplayPreset>();
        }

        [Test]
        public void TestDownloadAllQueuesOnlyMissingSets()
        {
            // 0 is in the library, 1 is already downloading, 5 has no package to download; 2, 3 and 4 are missing.
            AddStep("put a set in the library", putSetInLibrary);
            AddStep("one set has no package", () => recommended[5].HasPackage = false);

            showWizard(ListAnswer.Sets);
            AddStep("start downloading a set", () => downloader.Download(recommended[1], false));
            AddUntilStep("the list arrived", () => overlay.RecommendedBeatmapSets.Value?.Count, () => Is.EqualTo(recommended.Length));

            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            next<ScreenRecommendedMaps>();
            AddUntilStep("cards loaded", () => cards().Count(), () => Is.EqualTo(recommended.Length));
            AddUntilStep("the library set is shown as local", () => statesOf(0), () => Is.All.EqualTo(DownloadState.LocallyAvailable));

            AddStep("press download all", () => downloadAllButton().TriggerClick());
            AddAssert("only the missing sets were queued", () => downloadsRequested,
                () => Is.EqualTo(new[] { first_set_id + 1, first_set_id + 2, first_set_id + 3, first_set_id + 4 }));
            AddUntilStep("their cards show the download", () => new[] { 1, 2, 3, 4 }.SelectMany(statesOf),
                () => Is.All.EqualTo(DownloadState.Downloading));

            AddStep("press download all again", () => downloadAllButton().TriggerClick());
            AddAssert("nothing more was queued", () => downloadsRequested.Count, () => Is.EqualTo(4));
        }

        [Test]
        public void TestDownloadAllIsDisabledWhileNothingIsLeftToQueue()
        {
            // 0 is in the library and 5 has no package to download; 1 to 4 are missing.
            AddStep("put a set in the library", putSetInLibrary);
            AddStep("one set has no package", () => recommended[5].HasPackage = false);

            showWizard(ListAnswer.Sets);
            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            next<ScreenRecommendedMaps>();
            AddUntilStep("cards loaded", () => cards().Count(), () => Is.EqualTo(recommended.Length));
            AddAssert("download all can be pressed", () => downloadAllButton().Enabled.Value, () => Is.True);

            // As each card's own button would: the only sets left are in the library or have no package.
            AddStep("download the missing sets from their cards", () =>
            {
                foreach (int i in new[] { 1, 2, 3, 4 })
                    downloader.Download(recommended[i], false);
            });
            AddUntilStep("download all is disabled", () => downloadAllButton().Enabled.Value, () => Is.False);

            AddStep("cancel one download", () => downloadRequests.Single(r => r.Model.OnlineID == first_set_id + 2).Cancel());
            AddUntilStep("download all can be pressed again", () => downloadAllButton().Enabled.Value, () => Is.True);

            AddStep("press download all", () => downloadAllButton().TriggerClick());
            AddAssert("the cancelled set was queued again", () => downloadsRequested.Skip(4), () => Is.EqualTo(new[] { first_set_id + 2 }));
            AddUntilStep("download all is disabled", () => downloadAllButton().Enabled.Value, () => Is.False);

            AddStep("delete the library set", () => realm.Write(r => r.All<BeatmapSetInfo>().Single(s => s.OnlineID == first_set_id).DeletePending = true));
            AddUntilStep("download all can be pressed again", () => downloadAllButton().Enabled.Value, () => Is.True);

            AddStep("press download all", () => downloadAllButton().TriggerClick());
            AddAssert("the deleted set was queued", () => downloadsRequested.Skip(5), () => Is.EqualTo(new[] { first_set_id }));
            AddUntilStep("download all is disabled", () => downloadAllButton().Enabled.Value, () => Is.False);
        }

        [Test]
        public void TestASlowListShowsTheStepLoading()
        {
            showWizard(ListAnswer.Pending);
            AddUntilStep("the list was asked for", () => listRequest, () => Is.Not.Null);

            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            AddAssert("the next button names the step", () => namesRecommendedStep(), () => Is.True);

            next<ScreenRecommendedMaps>();
            AddUntilStep("the step is loading", () => stepSpinner().State.Value, () => Is.EqualTo(Visibility.Visible));
            AddAssert("no cards", () => cards().Count(), () => Is.Zero);

            answerTheList(ListAnswer.Sets);
            AddUntilStep("a card per set", () => cards().Select(c => c.BeatmapSet.OnlineID),
                () => Is.EquivalentTo(recommended.Select(s => s.OnlineID)));
            AddAssert("the step is no longer loading", () => stepSpinner().State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("download all can be pressed", () => downloadAllButton().Enabled.Value, () => Is.True);

            AddStep("press download all", () => downloadAllButton().TriggerClick());
            AddAssert("every set was queued", () => downloadsRequested, () => Is.EquivalentTo(recommended.Select(s => s.OnlineID)));

            next<ScreenLocalAligner>();
            back<ScreenRecommendedMaps>();
        }

        [TestCase(ListAnswer.Fails)]
        [TestCase(ListAnswer.Empty)]
        public void TestAListThatFailsOnTheStepMovesOn(ListAnswer failure)
        {
            showWizard(ListAnswer.Pending);
            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            next<ScreenRecommendedMaps>();
            AddUntilStep("the step is loading", () => stepSpinner().State.Value, () => Is.EqualTo(Visibility.Visible));

            answerTheList(failure);
            AddUntilStep("moved on to the next step", () => overlay.CurrentScreen is ScreenLocalAligner { IsLoaded: true });

            back<ScreenGameplayPreset>();
            AddAssert("the next button does not name the step", () => namesRecommendedStep(), () => Is.False);
            next<ScreenLocalAligner>();
        }

        [Test]
        public void TestAListThatFailsBeforeTheStepIsSkipped()
        {
            showWizard(ListAnswer.Pending);
            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            AddAssert("the next button names the step", () => namesRecommendedStep(), () => Is.True);

            answerTheList(ListAnswer.Fails);
            AddUntilStep("the next button does not name the step", () => namesRecommendedStep(), () => Is.False);
            AddAssert("still at the gameplay preset step", () => overlay.CurrentScreen, () => Is.InstanceOf<ScreenGameplayPreset>());

            next<ScreenLocalAligner>();
            AddAssert("the step was never shown", () => recommendedStepShown, () => Is.False);
        }

        [Test]
        public void TestGoingBackPassesAStepThatFailedAfterItWasLeft()
        {
            showWizard(ListAnswer.Pending);
            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            next<ScreenRecommendedMaps>();
            next<ScreenLocalAligner>();

            answerTheList(ListAnswer.Fails);
            AddUntilStep("the list was answered", () => overlay.RecommendedBeatmapSets.Value, () => Is.Not.Null);
            AddAssert("still at the next step", () => overlay.CurrentScreen, () => Is.InstanceOf<ScreenLocalAligner>());

            back<ScreenGameplayPreset>();
            back<ScreenUIScale>();
            back<ScreenWelcome>();
        }

        [Test]
        public void TestLeavingTheStepStopsThePreview()
        {
            showWizard(ListAnswer.Sets);
            next<ScreenUIScale>();
            next<ScreenGameplayPreset>();
            next<ScreenRecommendedMaps>();
            AddUntilStep("cards loaded", () => cards().Count(), () => Is.EqualTo(recommended.Length));

            playAPreview();
            next<ScreenLocalAligner>();
            AddUntilStep("silent after Next", () => previews.IsPlayingPreview.Value, () => Is.False);

            back<ScreenRecommendedMaps>();
            AddAssert("no card shows a preview playing", () => overlay.CurrentScreen!.ChildrenOfType<PlayButton>().All(b => !b.Playing.Value));

            playAPreview();
            back<ScreenGameplayPreset>();
            AddUntilStep("silent after Back", () => previews.IsPlayingPreview.Value, () => Is.False);
        }

        private void playAPreview()
        {
            AddStep("play a card's preview", () => cards().First().ChildrenOfType<PlayButton>().First().TriggerClick());
            AddUntilStep("the preview plays", () => previews.IsPlayingPreview.Value, () => Is.True);
        }

        protected override void Update()
        {
            base.Update();

            if (host != null && overlay.CurrentScreen is ScreenRecommendedMaps)
                recommendedStepShown = true;
        }

        private void showWizard(ListAnswer listAnswer)
        {
            AddStep($"show the first-run setup ({listAnswer})", () =>
            {
                answer = listAnswer;

                ScreenFooter footer;
                RealmDetachedBeatmapStore beatmapStore;

                Add(host = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(ScreenFooter), footer = new ScreenFooter()),
                        (typeof(IScreenFooter), footer),
                        (typeof(IPerformFromScreenRunner), new ImmediatePerformer()),
                        (typeof(INotificationOverlay), new SilentNotifications()),
                        (typeof(BeatmapModelDownloader), downloader = new BeatmapModelDownloader(beatmapManager, API)),
                        (typeof(PreviewTrackManager), previews = new TestPreviewTrackManager(new AudioAdjustments())),
                        // OsuGame provides this to the UI scale step's sample song select; the test game does not.
                        (typeof(BeatmapStore), beatmapStore = new RealmDetachedBeatmapStore()),
                    },
                    Children = new Drawable[]
                    {
                        beatmapStore,
                        previews,
                        overlay = new FirstRunSetupOverlay(),
                        footer,
                    },
                });
            });
            AddUntilStep("overlay loaded", () => overlay.IsLoaded);
            AddStep("show", () => overlay.Show());
            AddUntilStep("at the welcome step", () => overlay.CurrentScreen is ScreenWelcome { IsLoaded: true });
        }

        private void answerTheList(ListAnswer listAnswer) => AddStep($"answer the list ({listAnswer})", () => respond(listRequest!, listAnswer));

        private void respond(GetRecommendedBeatmapSetsRequest list, ListAnswer listAnswer)
        {
            if (listAnswer == ListAnswer.Fails)
                list.TriggerFailure(new WebException(@"The remote name could not be resolved"));
            else
                list.TriggerSuccess(new GetRecommendedBeatmapSetsResponse { BeatmapSets = listAnswer == ListAnswer.Empty ? Array.Empty<APIBeatmapSet>() : recommended });
        }

        private void putSetInLibrary() => realm.Write(r =>
        {
            var ruleset = r.Find<RulesetInfo>("typebeat")!;
            var set = new BeatmapSetInfo { OnlineID = first_set_id };

            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = "already here", Artist = "test" })
            {
                BeatmapSet = set,
            });

            r.Add(set);
        });

        private void waitForTheList() =>
            AddUntilStep("the list was answered", () => listRequest?.CompletionState, () => Is.Not.Null.And.Not.EqualTo(APIRequestCompletionState.Waiting));

        private void next<T>()
            where T : WizardScreen
        {
            AddStep("next", () => overlay.NextButton!.TriggerClick());
            AddUntilStep($"at {typeof(T).Name}", () => overlay.CurrentScreen is T { IsLoaded: true });
        }

        private void back<T>()
            where T : WizardScreen
        {
            AddStep("back", () => overlay.OnBackButton());
            AddUntilStep($"back at {typeof(T).Name}", () => overlay.CurrentScreen is T { IsLoaded: true });
        }

        private bool namesRecommendedStep() => overlay.NextButton!.Text.ToString().Contains(FirstRunSetupOverlayStrings.RecommendedMaps.ToString(), StringComparison.Ordinal);

        private IEnumerable<BeatmapCard> cards() => overlay.CurrentScreen!.ChildrenOfType<BeatmapCard>().Where(c => c.IsLoaded);

        /// <summary>What every download tracker on the card of set <paramref name="index"/> reads (a card has more than one).</summary>
        private DownloadState[] statesOf(int index) => cards().Single(c => c.BeatmapSet.OnlineID == first_set_id + index)
                                                             .ChildrenOfType<BeatmapDownloadTracker>().Select(t => t.State.Value).ToArray();

        private RoundedButton downloadAllButton() => overlay.CurrentScreen!.ChildrenOfType<RoundedButton>().Single();

        /// <summary>The step's own spinner, not one inside a card.</summary>
        private LoadingSpinner stepSpinner() => overlay.CurrentScreen!.ChildrenOfType<LoadingSpinner>().Single(s => s.Parent == overlay.CurrentScreen);

        private APIBeatmapSet createSet(int index)
        {
            var set = CreateAPIBeatmapSet();

            set.OnlineID = first_set_id + index;
            set.Title = set.TitleUnicode = $"Recommended {index + 1}";
            set.Covers = new BeatmapSetOnlineCovers();

            foreach (var beatmap in set.Beatmaps)
                beatmap.OnlineBeatmapSetID = set.OnlineID;

            return set;
        }

        private void removeLocalSets() => realm.Write(r =>
        {
            foreach (var set in r.All<BeatmapSetInfo>().Where(s => s.OnlineID >= first_set_id && s.OnlineID < first_set_id + 100).ToList())
            {
                foreach (var beatmap in set.Beatmaps.ToList())
                    r.Remove(beatmap);

                r.Remove(set);
            }
        });

        private partial class TestPreviewTrackManager : PreviewTrackManager
        {
            public TestPreviewTrackManager(IAdjustableAudioComponent mainTrackAdjustments)
                : base(mainTrackAdjustments)
            {
            }

            protected override TrackManagerPreviewTrack CreatePreviewTrack(IBeatmapSetInfo beatmapSetInfo, ITrackStore trackStore) => new LocalPreviewTrack(beatmapSetInfo, trackStore);

            private partial class LocalPreviewTrack : TrackManagerPreviewTrack
            {
                private readonly ITrackStore trackStore;

                public LocalPreviewTrack(IBeatmapSetInfo beatmapSetInfo, ITrackStore trackStore)
                    : base(beatmapSetInfo, trackStore, new EndpointConfiguration())
                {
                    this.trackStore = trackStore;
                }

                protected override Track GetTrack() => trackStore.GetVirtual(100000);
            }
        }

        private class ImmediatePerformer : IPerformFromScreenRunner
        {
            public void PerformFromScreen(Action<IScreen> action, IEnumerable<Type>? validScreens = null) => action(null!);
        }

        private class SilentNotifications : INotificationOverlay
        {
            public void Post(Notification notification)
            {
            }

            public void Hide()
            {
            }

            public IBindable<int> UnreadCount { get; } = new Bindable<int>();

            public IEnumerable<Notification> AllNotifications => Enumerable.Empty<Notification>();
        }
    }
}
