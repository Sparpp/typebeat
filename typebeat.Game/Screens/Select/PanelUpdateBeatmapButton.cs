// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Diagnostics;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Updates a mapset. Every button of the same mapset shows the same: whichever of them started the download (or whatever else did), they
    /// all fill up with it and cannot be pressed until it is over.
    /// </summary>
    public partial class PanelUpdateBeatmapButton : OsuAnimatedButton
    {
        private BeatmapSetInfo? beatmapSet;

        public BeatmapSetInfo? BeatmapSet
        {
            get => beatmapSet;
            set
            {
                beatmapSet = value;

                if (IsLoaded)
                    beatmapChanged();
            }
        }

        private SpriteIcon icon = null!;
        private Box progressFill = null!;

        [Resolved]
        private BeatmapModelDownloader beatmapDownloader { get; set; } = null!;

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        public PanelUpdateBeatmapButton()
        {
            AutoSizeAxes = Axes.X;
            Height = 22f;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            const float icon_size = 12;

            Content.Anchor = Anchor.Centre;
            Content.Origin = Anchor.Centre;

            Content.AddRange(new Drawable[]
            {
                progressFill = new Box
                {
                    Colour = Color4.White,
                    Alpha = 0.2f,
                    Blending = BlendingParameters.Additive,
                    RelativeSizeAxes = Axes.Both,
                    Width = 0,
                },
                new FillFlowContainer
                {
                    Padding = new MarginPadding { Horizontal = 5, Vertical = 3 },
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(4),
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            Size = new Vector2(icon_size),
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Children = new Drawable[]
                            {
                                icon = new SpriteIcon
                                {
                                    Anchor = Anchor.Centre,
                                    Origin = Anchor.Centre,
                                    Icon = FontAwesome.Solid.SyncAlt,
                                    Size = new Vector2(icon_size),
                                },
                            }
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Font = OsuFont.Style.Body.With(weight: FontWeight.SemiBold),
                            Text = WebCommonStrings.ButtonsUpdate,
                        }
                    }
                },
            });

            Action = performUpdate;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            beatmapDownloader.DownloadBegan += onDownloadBegan;
            beatmapDownloader.DownloadFailed += onDownloadFailed;

            beatmapChanged();
        }

        private void beatmapChanged()
        {
            Alpha = beatmapSet?.AllBeatmapsUpToDate == false ? 1 : 0;
            icon.Spin(4000, RotationDirection.Clockwise);

            // The button may have been that of another mapset until now, so there is nothing to animate from.
            followExistingDownload();
            progressFill.FinishTransforms();
        }

        protected override bool OnHover(HoverEvent e)
        {
            icon.Spin(400, RotationDirection.Clockwise, icon.Rotation);
            return base.OnHover(e);
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            icon.Spin(4000, RotationDirection.Clockwise, icon.Rotation);
            base.OnHoverLost(e);
        }

        public override LocalisableString TooltipText => Enabled.Value ? SongSelectStrings.UpdateBeatmapTooltip : string.Empty;

        private bool updateConfirmed;

        private void performUpdate()
        {
            Debug.Assert(beatmapSet != null);

            // no sign-in gate: the download is a public read (DownloadBeatmapSetRequest.AllowsAnonymous), and the
            // downloader performs it directly rather than through the API queue in any case.

            // TODO: See if we can make this code path use the standard Download method.

            if (dialogOverlay != null && beatmapSet.Status == BeatmapOnlineStatus.LocallyModified && !updateConfirmed)
            {
                dialogOverlay.Push(new UpdateLocalConfirmationDialog(() =>
                {
                    updateConfirmed = true;
                    performUpdate();
                }));

                return;
            }

            updateConfirmed = false;

            beatmapDownloader.DownloadAsUpdate(beatmapSet);
            followExistingDownload();
        }

        #region Download

        /// <summary>
        /// The download of <see cref="BeatmapSet"/> under way, if any.
        /// </summary>
        private ArchiveDownloadRequest<IBeatmapSetInfo>? download;

        // Neither has to come from the update thread.
        private void onDownloadBegan(ArchiveDownloadRequest<IBeatmapSetInfo> request) => Scheduler.AddOnce(followExistingDownload);

        // Also what a download whose import failed ends in, which the request itself does not tell.
        private void onDownloadFailed(ArchiveDownloadRequest<IBeatmapSetInfo> request) => Schedule(() =>
        {
            if (request == download)
                follow(null);
        });

        private void followExistingDownload() => follow(beatmapSet == null ? null : beatmapDownloader.GetExistingDownload(beatmapSet));

        private void follow(ArchiveDownloadRequest<IBeatmapSetInfo>? request)
        {
            if (download != null)
                download.DownloadProgressed -= showProgress;

            download = request;

            if (download != null)
                download.DownloadProgressed += showProgress;

            Enabled.Value = download == null;
            showProgress(download?.Progress ?? 0);
        }

        private void showProgress(float progress) => progressFill.ResizeWidthTo(progress, 100, Easing.OutQuint);

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (download != null)
                download.DownloadProgressed -= showProgress;

            if (beatmapDownloader.IsNotNull())
            {
                beatmapDownloader.DownloadBegan -= onDownloadBegan;
                beatmapDownloader.DownloadFailed -= onDownloadFailed;
            }
        }

        #endregion
    }
}
