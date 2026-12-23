// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Diagnostics;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Screens;
using osu.Framework.Threading;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Screens.OnlinePlay.Match.Components;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Spectate;
using typebeat.Game.Users;
using osuTK;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Screens.Play
{
    public partial class SoloSpectatorScreen : SpectatorScreen, IPreviewTrackOwner
    {
        [Resolved]
        private BeatmapLookupCache beatmapLookupCache { get; set; } = null!;

        [Resolved]
        private PreviewTrackManager previewTrackManager { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private SpectatorClient spectatorClient { get; set; } = null!;

        [Resolved]
        private BeatmapModelDownloader beatmapDownloader { get; set; } = null!;

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        [Cached]
        private OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        private Container beatmapPanelContainer = null!;
        private RoundedButton watchButton = null!;
        private RoundedButton updateButton = null!;

        /// <summary>
        /// The local copy of the watched beatmap when it differs from the server's, which the play is
        /// not watched on until it is updated (see <see cref="OnLocalBeatmapOutdated"/>).
        /// </summary>
        private BeatmapInfo? outdatedCopy;
        private SettingsCheckbox automaticDownload = null!;

        private readonly APIUser targetUser;

        /// <summary>
        /// The player's immediate online gameplay state.
        /// This doesn't always reflect the gameplay state being watched.
        /// </summary>
        private SpectatorGameplayState? immediateSpectatorGameplayState;

        private ScheduledDelegate? beatmapFetchCallback;

        private APIBeatmap? beatmap;

        public SoloSpectatorScreen(APIUser targetUser)
            : base(targetUser.Id)
        {
            this.targetUser = targetUser;
        }

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            InternalChild = new Container
            {
                Masking = true,
                CornerRadius = 20,
                AutoSizeAxes = Axes.Both,
                AutoSizeDuration = 500,
                AutoSizeEasing = Easing.OutQuint,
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
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Vertical,
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Spacing = new Vector2(15),
                        Children = new Drawable[]
                        {
                            new OsuSpriteText
                            {
                                Text = SoloSpectatorScreenStrings.SpectatorMode,
                                Font = OsuFont.Default.With(size: 30),
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                            },
                            new FillFlowContainer
                            {
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                Spacing = new Vector2(15),
                                Children = new Drawable[]
                                {
                                    new UserGridPanel(targetUser)
                                    {
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                        Height = 145,
                                        Width = 290,
                                    },
                                    new SpriteIcon
                                    {
                                        Size = new Vector2(40),
                                        Icon = FontAwesome.Solid.ArrowRight,
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                    },
                                    beatmapPanelContainer = new Container
                                    {
                                        AutoSizeAxes = Axes.Both,
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                    },
                                }
                            },
                            updateButton = new PurpleRoundedButton
                            {
                                Text = WebCommonStrings.ButtonsUpdate,
                                Width = 250,
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                Action = updateOutdatedCopy,
                                Alpha = 0,
                            },
                            automaticDownload = new SettingsCheckbox
                            {
                                LabelText = OnlineSettingsStrings.AutomaticallyDownloadMissingBeatmaps,
                                Current = config.GetBindable<bool>(OsuSetting.AutomaticallyDownloadMissingBeatmaps),
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                            },
                            watchButton = new PurpleRoundedButton
                            {
                                Text = SoloSpectatorScreenStrings.StartWatching,
                                Width = 250,
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                Action = () => scheduleStart(immediateSpectatorGameplayState),
                                Enabled = { Value = false }
                            }
                        }
                    }
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            automaticDownload.Current.BindValueChanged(_ => checkForAutomaticDownload());
            spectatorClient.OnInterruptedSessionNotResent += endInterruptedSession;
        }

        // The play can't be watched on from here even if it does go on: its stream would open part-way in.
        private void endInterruptedSession(int userId)
        {
            if (userId == targetUser.Id)
                spectatorClient.EndInterruptedSession(userId);
        }

        protected override void OnNewPlayingUserState(int userId, SpectatorState spectatorState) => Schedule(() =>
        {
            clearDisplay();
            showBeatmapPanel(spectatorState);
        });

        protected override void StartGameplay(int userId, SpectatorGameplayState spectatorGameplayState) => Schedule(() =>
        {
            immediateSpectatorGameplayState = spectatorGameplayState;
            watchButton.Enabled.Value = true;

            scheduleStart(spectatorGameplayState);
        });

        protected override void FailGameplay(int userId)
        {
            if (this.GetChildScreen() is SpectatorPlayerLoader loader)
            {
                if (loader.GetChildScreen() is SoloSpectatorPlayer player)
                {
                    player.AllowFail();
                    resetStartState();
                }
                else
                    QuitGameplay(userId);
            }
        }

        protected override void QuitGameplay(int userId)
        {
            // Importantly, don't schedule this call, as a child screen may be present (and will cause the schedule to not be run as expected).
            this.MakeCurrent();
            resetStartState();
        }

        private void resetStartState() => Schedule(() =>
        {
            scheduledStart?.Cancel();
            immediateSpectatorGameplayState = null;
            clearDisplay();
        });

        private void clearDisplay()
        {
            watchButton.Enabled.Value = false;
            outdatedCopy = null;
            updateButton.Hide();
            beatmapFetchCallback?.Cancel();
            beatmapPanelContainer.Clear();
            previewTrackManager.StopAnyPlaying(this);
        }

        private ScheduledDelegate? scheduledStart;

        private void scheduleStart(SpectatorGameplayState? spectatorGameplayState)
        {
            Debug.Assert(spectatorGameplayState != null);

            // This function may be called multiple times in quick succession once the screen becomes current again.
            scheduledStart?.Cancel();
            scheduledStart = Schedule(() =>
            {
                if (this.IsCurrentScreen())
                    start();
                else
                    scheduleStart(spectatorGameplayState);
            });

            void start()
            {
                Beatmap.Value = spectatorGameplayState.Beatmap;
                Ruleset.Value = spectatorGameplayState.Ruleset.RulesetInfo;

                this.Push(new SpectatorPlayerLoader(spectatorGameplayState.Score, () => new SoloSpectatorPlayer(spectatorGameplayState.Score, spectatorGameplayState.Frames)));
            }
        }

        private void showBeatmapPanel(SpectatorState state)
        {
            Debug.Assert(state.BeatmapID != null);

            beatmapLookupCache.GetBeatmapAsync(state.BeatmapID.Value).ContinueWith(t => beatmapFetchCallback = Schedule(() =>
            {
                beatmap = t.GetResultSafely();

                if (beatmap?.BeatmapSet == null)
                    return;

                beatmapPanelContainer.Child = new BeatmapCardNormal(beatmap.BeatmapSet, allowExpansion: false);
                checkForAutomaticDownload();
            }));
        }

        /// <summary>
        /// The local copy differs from the server's, so the play is not watched on it (the watcher's
        /// engine would re-judge the player's keystrokes against different lyrics or timing). The update
        /// is offered instead, as the download of a missing beatmap is, and the play starts once it
        /// lands.
        /// </summary>
        protected override void OnLocalBeatmapOutdated(int userId, BeatmapInfo localCopy) => Schedule(() =>
        {
            outdatedCopy = localCopy;
            updateButton.Show();
            checkForAutomaticDownload();
        });

        private void updateOutdatedCopy()
        {
            if (outdatedCopy?.BeatmapSet == null)
                return;

            var set = outdatedCopy.BeatmapSet;

            // Updating replaces the local copy, so a locally modified one is only replaced on request,
            // as song select's update button does.
            if (dialogOverlay != null && set.Status == BeatmapOnlineStatus.LocallyModified)
            {
                dialogOverlay.Push(new UpdateLocalConfirmationDialog(() => beatmapDownloader.DownloadAsUpdate(set)));
                return;
            }

            beatmapDownloader.DownloadAsUpdate(set);
        }

        private void checkForAutomaticDownload()
        {
            if (!automaticDownload.Current.Value)
                return;

            // Never automatically over a local modification.
            if (outdatedCopy?.BeatmapSet is BeatmapSetInfo outdatedSet && outdatedSet.Status != BeatmapOnlineStatus.LocallyModified)
            {
                beatmapDownloader.DownloadAsUpdate(outdatedSet);
                return;
            }

            if (beatmap?.BeatmapSet == null)
                return;

            if (beatmaps.IsAvailableLocally(beatmap))
                return;

            beatmapDownloader.Download(beatmap.BeatmapSet, isAutomaticDownload: true);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            previewTrackManager.StopAnyPlaying(this);
            return base.OnExiting(e);
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            previewTrackManager.StopAnyPlaying(this);
            base.OnSuspending(e);
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (spectatorClient.IsNotNull())
                spectatorClient.OnInterruptedSessionNotResent -= endInterruptedSession;
        }
    }
}
