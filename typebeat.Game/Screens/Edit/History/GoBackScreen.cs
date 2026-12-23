// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Logging;
using osu.Framework.Screens;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>Shown while the whole set goes back. The editor below keeps its unsaved edits until that is done.</summary>
    internal partial class GoBackScreen : OsuScreen
    {
        private readonly int version;
        private readonly Func<Action<float>, CancellationToken, Task<BeatmapInfo>> restore;
        private readonly Action<BeatmapInfo> switchTo;

        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private INotificationOverlay? notifications { get; set; }

        private ProgressBar progressBar = null!;
        private RoundedButton cancelButton = null!;
        private LoadingSpinner importing = null!;

        private bool finished;

        /// <summary><paramref name="restore"/> gives the difficulty that <paramref name="switchTo"/> then opens.</summary>
        public GoBackScreen(int version, Func<Action<float>, CancellationToken, Task<BeatmapInfo>> restore, Action<BeatmapInfo> switchTo)
        {
            this.version = version;
            this.restore = restore;
            this.switchTo = switchTo;
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            InternalChild = new Container
            {
                Masking = true,
                CornerRadius = 20,
                AutoSizeAxes = Axes.Both,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Children = new Drawable[]
                {
                    new Box
                    {
                        Colour = colourProvider.Background5,
                        RelativeSizeAxes = Axes.Both,
                    },
                    new FillFlowContainer
                    {
                        Margin = new MarginPadding(20),
                        AutoSizeAxes = Axes.Y,
                        Width = 350,
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(15),
                        Children = new Drawable[]
                        {
                            new OsuSpriteText
                            {
                                Text = VersionHistoryStrings.GoBackTo(version),
                                Font = OsuFont.Default.With(size: 30),
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                            },
                            progressBar = new ProgressBar(false)
                            {
                                Height = 10,
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                                FillColour = colours.Yellow,
                                BackgroundColour = colourProvider.Background3,
                            },
                            cancelButton = new RoundedButton
                            {
                                Text = WebCommonStrings.ButtonsCancel,
                                RelativeSizeAxes = Axes.X,
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                                Action = this.Exit,
                            },
                            importing = new LoadingSpinner
                            {
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                            },
                        },
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            run().FireAndForget();
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (!finished)
            {
                // it leaves by itself, once everything has stopped or an import that had begun is done.
                cancellation.Cancel();
                return true;
            }

            return base.OnExiting(e);
        }

        private async Task run()
        {
            BeatmapInfo? difficulty = null;

            try
            {
                difficulty = await Task.Run(() => restore(progress => Schedule(() => showProgress(progress)), cancellation.Token)).ConfigureAwait(true);
            }
            catch (Exception e)
            {
                // an import that had begun can still fail after a cancel.
                if (e is not OperationCanceledException || !cancellation.IsCancellationRequested)
                {
                    Logger.Log($@"The set could not go back to version {version}: {e}");
                    notifications?.Post(new SimpleErrorNotification { Text = VersionHistoryStrings.GoBackFailed(version) });
                }
            }

            // before leaving, which is blocked until then.
            finished = true;

            if (difficulty != null)
                switchTo(difficulty);
            else
                this.Exit();
        }

        private void showProgress(float progress)
        {
            progressBar.CurrentTime = progress;

            if (progress < 1)
                return;

            // the import has begun, which cannot be cancelled.
            BackButtonVisibility.Value = false;
            progressBar.Hide();
            cancelButton.Hide();
            importing.Show();
        }

        protected override void Dispose(bool isDisposing)
        {
            // the game closes: an import must not begin any more.
            cancellation.Cancel();
            base.Dispose(isDisposing);
        }
    }
}
