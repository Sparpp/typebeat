// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Beatmaps.Drawables.Cards.Buttons;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online;
using typebeat.Game.Online.API.Requests.Responses;
using osuTK;

namespace typebeat.Game.Overlays.FirstRunSetup
{
    /// <summary>
    /// The community recommended maps, listed by the server (<see cref="FirstRunSetupOverlay.RecommendedBeatmapSets"/>)
    /// rather than shipped with the install. Each set is the beatmap listing's own card with its own download button,
    /// and "Download all" queues every set that is still missing through the same downloader, so the cards show the
    /// progress. A list still on its way shows a loading spinner until it arrives; the overlay leaves this step out
    /// (or moves past it) when the list could not be loaded or is empty.
    /// </summary>
    [LocalisableDescription(typeof(FirstRunSetupOverlayStrings), nameof(FirstRunSetupOverlayStrings.RecommendedMaps))]
    public partial class ScreenRecommendedMaps : WizardScreen
    {
        [Resolved]
        private FirstRunSetupOverlay overlay { get; set; } = null!;

        [Resolved]
        private BeatmapModelDownloader downloader { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private readonly Bindable<bool> preferNoVideo = new Bindable<bool>();

        private readonly IBindable<IReadOnlyList<APIBeatmapSet>?> listedSets = new Bindable<IReadOnlyList<APIBeatmapSet>?>();

        /// <summary>
        /// The sets the cards show, null until a list has arrived. Once set it is kept: the overlay only replaces the
        /// list on a fresh run, which starts from new screens.
        /// </summary>
        private IReadOnlyList<APIBeatmapSet>? beatmapSets;

        private LoadingSpinner loading = null!;
        private RoundedButton downloadAllButton = null!;
        private FillFlowContainer<BeatmapCard> cardFlow = null!;
        private Container<BeatmapDownloadTracker> trackers = null!;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            config.BindWith(OsuSetting.PreferNoVideo, preferNoVideo);
            listedSets.BindTo(overlay.RecommendedBeatmapSets);

            Content.Children = new Drawable[]
            {
                new OsuTextFlowContainer(cp => cp.Font = OsuFont.Default.With(size: CONTENT_FONT_SIZE))
                {
                    Text = FirstRunSetupBeatmapScreenStrings.BundledDescription,
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                },
                downloadAllButton = new RoundedButton
                {
                    RelativeSizeAxes = Axes.X,
                    Text = FirstRunSetupBeatmapScreenStrings.DownloadAll,
                    Action = DownloadAll,
                    Alpha = 0,
                },
                // The listing's grid: the same cards, spacing and child order (the reverse order keeps a card's
                // expanded difficulty list above the cards after it).
                cardFlow = new ReverseChildIDFillFlowContainer<BeatmapCard>
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Spacing = new Vector2(10),
                },
            };

            // Outside the content flow, so neither takes a place in it: the spinner sits in the middle of the step
            // while the list loads, and the trackers only report when a set's download state changes.
            AddRangeInternal(new Drawable[]
            {
                loading = new LoadingSpinner(),
                trackers = new Container<BeatmapDownloadTracker>(),
            });

            // A list that is already here loads with the step.
            if (listedSets.Value is { Count: > 0 } sets)
                cardFlow.ChildrenEnumerable = createCards(beatmapSets = sets);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (beatmapSets != null)
            {
                showList(0);
                return;
            }

            listedSets.BindValueChanged(sets =>
            {
                if (beatmapSets != null)
                    return;

                if (sets.NewValue == null)
                {
                    loading.Show();
                    return;
                }

                // Nothing to show: the overlay moves past this step.
                if (sets.NewValue.Count == 0)
                {
                    loading.Hide();
                    return;
                }

                beatmapSets = sets.NewValue;

                LoadComponentsAsync(createCards(beatmapSets), cards =>
                {
                    cardFlow.AddRange(cards);
                    showList(200);
                });
            }, true);
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            stopPreviews();
            base.OnSuspending(e);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            stopPreviews();
            return base.OnExiting(e);
        }

        /// <summary>
        /// Stops the preview playing on a card, or still loading there: the button that stops it leaves the screen with this step.
        /// </summary>
        private void stopPreviews()
        {
            foreach (var button in cardFlow.ChildrenOfType<PlayButton>())
                button.Playing.Value = false;
        }

        private static IEnumerable<BeatmapCard> createCards(IEnumerable<APIBeatmapSet> sets) =>
            sets.Select(set => BeatmapCard.Create(set, BeatmapCardSize.Normal).With(c =>
            {
                c.Anchor = Anchor.TopCentre;
                c.Origin = Anchor.TopCentre;
            })).ToArray();

        private void showList(double fadeDuration)
        {
            loading.Hide();
            downloadAllButton.FadeIn(fadeDuration);
            cardFlow.FadeInFromZero(fadeDuration);

            foreach (var set in beatmapSets!.Where(OnlineSetDownload.IsDownloadable))
            {
                var tracker = new BeatmapDownloadTracker(set);
                tracker.State.BindValueChanged(_ => updateDownloadAll());
                trackers.Add(tracker);
            }

            updateDownloadAll();
        }

        /// <summary>
        /// Download all can be pressed while it has something to queue: it is disabled once every set that can be
        /// downloaded is in the library or downloading, and enabled again when one stops being either.
        /// </summary>
        private void updateDownloadAll() => downloadAllButton.Enabled.Value = beatmapSets?.Any(isMissing) == true;

        /// <summary>
        /// Queues every listed set that can be downloaded and is neither in the local library nor already downloading.
        /// </summary>
        public void DownloadAll()
        {
            if (beatmapSets == null)
                return;

            foreach (var set in beatmapSets.Where(isMissing))
                downloader.Download(set, preferNoVideo.Value);

            // The trackers follow a frame later; the button need not wait for them.
            updateDownloadAll();
        }

        private bool isMissing(APIBeatmapSet set)
        {
            if (!OnlineSetDownload.IsDownloadable(set) || downloader.GetExistingDownload(set) != null)
                return false;

            int onlineId = set.OnlineID;
            return !realm.Run(r => r.All<BeatmapSetInfo>().Where(s => s.OnlineID == onlineId && !s.DeletePending).Any());
        }
    }
}
