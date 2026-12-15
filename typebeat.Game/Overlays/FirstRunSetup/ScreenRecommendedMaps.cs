// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using osuTK;

namespace typebeat.Game.Overlays.FirstRunSetup
{
    /// <summary>
    /// The community recommended maps, listed by the server (<see cref="FirstRunSetupOverlay.RecommendedBeatmapSets"/>)
    /// rather than shipped with the install. Each set is the beatmap listing's own card with its own download button,
    /// and "Download all" queues every set that is still missing through the same downloader, so the cards show the
    /// progress. The overlay leaves this step out when the list could not be loaded or is empty.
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

        private IReadOnlyList<APIBeatmapSet> beatmapSets = null!;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            config.BindWith(OsuSetting.PreferNoVideo, preferNoVideo);

            beatmapSets = overlay.RecommendedBeatmapSets;

            Content.Children = new Drawable[]
            {
                new OsuTextFlowContainer(cp => cp.Font = OsuFont.Default.With(size: CONTENT_FONT_SIZE))
                {
                    Text = FirstRunSetupBeatmapScreenStrings.BundledDescription,
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                },
                new RoundedButton
                {
                    RelativeSizeAxes = Axes.X,
                    Text = FirstRunSetupBeatmapScreenStrings.DownloadAll,
                    Action = DownloadAll,
                },
                // The listing's grid: the same cards, spacing and child order (the reverse order keeps a card's
                // expanded difficulty list above the cards after it).
                new ReverseChildIDFillFlowContainer<BeatmapCard>
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Spacing = new Vector2(10),
                    ChildrenEnumerable = beatmapSets.Select(set => BeatmapCard.Create(set, BeatmapCardSize.Normal).With(c =>
                    {
                        c.Anchor = Anchor.TopCentre;
                        c.Origin = Anchor.TopCentre;
                    })),
                },
            };
        }

        /// <summary>
        /// Queues every listed set that can be downloaded and is neither in the local library nor already downloading.
        /// </summary>
        public void DownloadAll()
        {
            foreach (var set in beatmapSets.Where(isMissing))
                downloader.Download(set, preferNoVideo.Value);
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
