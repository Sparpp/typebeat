// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Screens;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Overlays.Volume;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.Match.Gameplay;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Card;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Components;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Intro;
using typebeat.Game.Screens.OnlinePlay.Multiplayer;
using typebeat.Game.Users;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    [Cached]
    public sealed partial class RankedPlayScreen : OsuScreen, IPreviewTrackOwner, IHandlePresentBeatmap
    {
        public override bool? ApplyModTrackAdjustments => true;

        public override bool DisallowExternalBeatmapRulesetChanges => true;

        public override bool HideOverlaysOnEnter => true;

        // It would cover the player's picture. The menu in the corner has the way out.
        protected override bool InitialBackButtonVisibility => false;

        public RankedPlaySubScreen? ActiveSubScreen { get; private set; }

        private RankedPlayBackgroundScreen rankedPlayBackground = null!;

        protected override BackgroundScreen CreateBackground() => rankedPlayBackground = new RankedPlayBackgroundScreen
        {
            ShowBeatmapBackground = { BindTarget = showBeatmapBackground }
        };

        public override float BackgroundParallaxAmount => 0;

        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        [Resolved]
        private UserLookupCache users { get; set; } = null!;

        [Resolved]
        private IDialogOverlay dialogOverlay { get; set; } = null!;

        [Resolved]
        private IOverlayManager overlayManager { get; set; } = null!;

        [Resolved]
        private AudioManager audio { get; set; } = null!;

        [Resolved]
        private PreviewTrackManager previewTrackManager { get; set; } = null!;

        /// <summary>
        /// Queues again once the room is left, when "Play again" is chosen after a match from the queue. That button is not offered while this is null.
        /// </summary>
        public Action? QueueAgainRequested { get; init; }

        /// <summary>
        /// Whether a match is running, which can then only be left by forfeiting it, or with a teammate to play on.
        /// </summary>
        public bool CanForfeit => matchInfo.RoomState.Stage is not (RankedPlayStage.WaitForJoin or RankedPlayStage.Ended);

        /// <summary>
        /// Whether a running match can be left without forfeiting it, as the teammate plays on.
        /// </summary>
        public bool CanLeave => CanForfeit && matchInfo.IsTeammatePresent;

        private readonly MultiplayerRoom room;

        private readonly Container stageOverlayContainer;
        private readonly Container<RankedPlaySubScreen> screenContainer;

        private RankedPlayBottomOrnament ornament = null!;
        private IDisposable? ornamentOverlayRegistration;

        private IBindable<RankedPlayStage> stage = null!;

        private Sample? sampleStart;

        private readonly Bindable<Visibility> cornerPieceVisibility = new Bindable<Visibility>();
        private readonly Bindable<bool> showBeatmapBackground = new Bindable<bool>();

        private readonly Container playerPieces;
        private readonly OsuSpriteText forfeitText;

        [Cached]
        private readonly RankedPlayChatDisplay chat;

        [Cached]
        private readonly RankedPlayMatchInfo matchInfo;

        [Cached]
        private readonly CardDetailsOverlayContainer overlayContainer;

        [Cached]
        private readonly SongPreviewParticleContainer particleContainer;

        [Cached]
        private BackgroundMusicManager backgroundMusic;

        public RankedPlayScreen(MultiplayerRoom room)
        {
            this.room = room;

            Activity.Value = new UserActivity.InLobby(room);

            InternalChildren = new Drawable[]
            {
                matchInfo = new RankedPlayMatchInfo(room),
                backgroundMusic = new BackgroundMusicManager(),
                new RankedPlayBeatmapAvailabilityTracker(),
                new ScrollAdjustsVolume(),
                // The layout does not fit larger UI scales.
                new DrawSizePreservingFillContainer
                {
                    Children = new Drawable[]
                    {
                        new PopoverContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Child = new OsuContextMenuContainer
                            {
                                RelativeSizeAxes = Axes.Both,
                                Children = new Drawable[]
                                {
                                    screenContainer = new Container<RankedPlaySubScreen>
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                    },
                                    new HamburgerMenu
                                    {
                                        Size = new Vector2(56),
                                    },
                                    forfeitText = new OsuSpriteText
                                    {
                                        Position = new Vector2(60, 28),
                                        Origin = Anchor.CentreLeft,
                                        Font = OsuFont.TorusAlternate.With(size: 16, weight: FontWeight.SemiBold),
                                        Alpha = 0,
                                    },
                                }
                            }
                        },
                        stageOverlayContainer = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                        },
                        overlayContainer = new CardDetailsOverlayContainer(),
                        particleContainer = new SongPreviewParticleContainer(),
                        playerPieces = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                        },
                    },
                },
                chat = new RankedPlayChatDisplay(room)
                {
                    Anchor = Anchor.BottomRight,
                    Origin = Anchor.BottomRight,
                    Margin = new MarginPadding
                    {
                        Bottom = 10,
                        Right = 10
                    },
                    State = { Value = Visibility.Hidden }
                },
            };
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            stage = matchInfo.Stage.GetBoundCopy();
            sampleStart = audio.Samples.Get(@"SongSelect/confirm-selection");

            LoadComponent(ornament = new RankedPlayBottomOrnament
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
            });

            showPlayers(users.GetUsersAsync(allPlayers).GetResultSafely());
        }

        private int[] allPlayers => [..matchInfo.PlayerIds, ..matchInfo.OpponentIds];

        private void showPlayers(APIUser?[] found)
        {
            matchInfo.SetUsers(found);

            playerPieces.Children =
            [
                new RankedPlayCornerPiece(RankedPlayColourScheme.BLUE, Anchor.BottomLeft)
                {
                    State = { BindTarget = cornerPieceVisibility },
                    Child = new RankedPlayUserDisplay(matchInfo.PlayerUsers, Anchor.BottomLeft, RankedPlayColourScheme.BLUE)
                    {
                        RelativeSizeAxes = Axes.Both,
                        Health = { BindTarget = matchInfo.PlayerHealth }
                    }
                },
                new RankedPlayCornerPiece(RankedPlayColourScheme.RED, Anchor.TopRight)
                {
                    State = { BindTarget = cornerPieceVisibility },
                    Child = new RankedPlayUserDisplay(matchInfo.OpponentUsers, Anchor.TopRight, RankedPlayColourScheme.RED)
                    {
                        RelativeSizeAxes = Axes.Both,
                        Health = { BindTarget = matchInfo.OpponentHealth }
                    }
                },
            ];
        }

        private async Task reloadPlayers()
        {
            var found = await users.GetUsersAsync(allPlayers).ConfigureAwait(false);
            Schedule(() => showPlayers(found));
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            client.RoomUpdated += onRoomUpdated;
            client.UserStateChanged += onUserStateChanged;
            client.LoadRequested += onLoadRequested;
            client.MatchRoomStateChanged += onMatchRoomStateChanged;
            updateForfeitText();

            Scheduler.AddDelayed(() => ornament.Show(), VsSequence.INTRO_LENGTH);

            ornamentOverlayRegistration = overlayManager.RegisterBlockingOverlay(ornament);

            stage.BindValueChanged(e => onStageChanged(e.NewValue));
        }

        public void ShowScreen(RankedPlaySubScreen screen)
        {
            if (screen == ActiveSubScreen)
                return;

            LoadComponent(screen);

            var previousScreen = ActiveSubScreen;

            screenContainer.Add(ActiveSubScreen = screen);
            screen.OnLoadComplete += _ =>
            {
                previousScreen?.OnExiting(screen);
                screen.OnEntering(previousScreen);
                previousScreen?.Expire();

                if (previousScreen != null)
                    cornerPieceVisibility.UnbindFrom(previousScreen.CornerPieceVisibility);

                cornerPieceVisibility.BindTo(screen.CornerPieceVisibility);
                showBeatmapBackground.Value = screen.ShowBeatmapBackground;

                if (screen.ShowStageOverlay)
                {
                    APIUser[] pickingUsers = [];
                    RankedPlayColourScheme colourScheme = RankedPlayColourScheme.BLUE;

                    if (matchInfo.Stage.Value == RankedPlayStage.CardPlay && matchInfo.RoomState.ActiveUser != null)
                    {
                        pickingUsers = matchInfo.IsOwnTurn ? matchInfo.PlayerUsers : matchInfo.OpponentUsers;
                        colourScheme = matchInfo.IsOwnTurn ? RankedPlayColourScheme.BLUE : RankedPlayColourScheme.RED;
                    }

                    stageOverlayContainer.Add(new RankedPlayStageOverlay(screen.StageHeading, colourScheme)
                    {
                        PickingUser = pickingUsers.ElementAtOrDefault(0),
                        PickingTeammate = pickingUsers.ElementAtOrDefault(1),
                    });

                    rankedPlayBackground.ColourScheme = colourScheme;
                }
                else
                {
                    rankedPlayBackground.ColourScheme = null;
                }
            };
        }

        private void onRoomUpdated()
        {
            // After dropping out and joining again the client holds a new room, which gets a new screen.
            if (this.IsCurrentScreen() && client.Room != room)
            {
                Logger.Log($"{this} exiting due to loss of room or connection");
                exitConfirmed = true;
                this.Exit();
            }
            // The song would never start, or be picked.
            else if (client.Room != room && this.GetChildScreen() is IScreen child and (MultiplayerPlayerLoader or RankedPlaySongSelect) && child.IsCurrentScreen())
                this.MakeCurrent();
        }

        private void onUserStateChanged(MultiplayerRoomUser user, MultiplayerUserState state)
        {
            if (user.Equals(client.LocalUser) && state == MultiplayerUserState.Idle)
                this.MakeCurrent();
        }

        private void onLoadRequested() => Scheduler.Add(() =>
        {
            sampleStart?.Play();
            this.Push(new MultiplayerPlayerLoader(() => new ScreenGameplay(new Room(room), new PlaylistItem(room.CurrentPlaylistItem), room.Users.ToArray(), matchInfo.OpponentIds)));
        });

        private void onStageChanged(RankedPlayStage stage)
        {
            // Without the room this screen is about to exit, and the stages' screens need it.
            if (client.Room != room)
                return;

            if (stage != RankedPlayStage.CardPlay && this.GetChildScreen() is RankedPlaySongSelect)
                this.MakeCurrent();

            if (stage is RankedPlayStage.GameplayWarmup or RankedPlayStage.Gameplay)
                backgroundMusic.Stop();
            else
                backgroundMusic.Play();

            if (stage is RankedPlayStage.RoundWarmup && matchInfo.CurrentRound == 1)
                chat.State.Value = Visibility.Hidden;
            else
                chat.State.Value = Visibility.Visible;

            switch (stage)
            {
                case RankedPlayStage.RoundWarmup when matchInfo.CurrentRound == 1:
                    // A rematch can be against somebody else.
                    if (!allPlayers.SequenceEqual(matchInfo.PlayerUsers.Concat(matchInfo.OpponentUsers).Select(u => u.Id)))
                        reloadPlayers().FireAndForget();

                    ShowScreen(new IntroScreen());
                    break;

                case RankedPlayStage.RoundWarmup:
                    // The last round's screen stays up, but somebody joining now has none.
                    if (ActiveSubScreen == null)
                        cornerPieceVisibility.Value = Visibility.Visible;
                    break;

                case RankedPlayStage.CardDiscard:
                    ShowScreen(new DiscardScreen());
                    break;

                case RankedPlayStage.FinishCardDiscard:
                    if (ActiveSubScreen is not DiscardScreen)
                        ShowScreen(new DiscardScreen());

                    ((DiscardScreen)ActiveSubScreen!).PresentRemainingCards();
                    break;

                case RankedPlayStage.CardPlay:
                    ShowScreen(matchInfo.IsOwnTurn ? new PickScreen { ChooseSong = matchInfo.RoomState.OwnMaps ? openSongSelect : null } : new OpponentPickScreen());
                    break;

                case RankedPlayStage.FinishCardPlay:
                    // Joining now, the card is already chosen, so show the screen which cannot play one.
                    if (ActiveSubScreen is not (PickScreen or OpponentPickScreen))
                        ShowScreen(new OpponentPickScreen());
                    break;

                case RankedPlayStage.GameplayWarmup:
                    ShowScreen(new GameplayWarmupScreen());
                    break;

                case RankedPlayStage.Gameplay:
                    ShowScreen(new GameplayScreen());
                    break;

                case RankedPlayStage.Results:
                    ShowScreen(new ResultsScreen());
                    break;

                case RankedPlayStage.Ended:
                    ShowScreen(new EndedScreen
                    {
                        QuitRequested = () => exit(false),
                        QueueAgainRequested = QueueAgainRequested == null ? null : () => exit(true),
                    });
                    break;
            }
        }

        private void openSongSelect(RankedPlayStageDisplay time)
        {
            if (!this.IsCurrentScreen() || stage.Value != RankedPlayStage.CardPlay || !matchInfo.IsOwnTurn)
                return;

            ornament.Hide();
            this.Push(new RankedPlaySongSelect(matchInfo.RoomState.PlayedBeatmaps, time));
        }

        private void exit(bool queueAgain)
        {
            queueAgainAfterExit = queueAgain;
            exitConfirmed = true;

            if (this.IsCurrentScreen())
                this.Exit();
        }

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);

            // The room may have been lost while this was loading.
            onRoomUpdated();
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            backgroundMusic.Stop();
            previewTrackManager.StopAnyPlaying(this);

            base.OnSuspending(e);
        }

        private bool exitConfirmed;
        private bool queueAgainAfterExit;

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (exitConfirmed || !CanForfeit)
            {
                if (base.OnExiting(e))
                {
                    exitConfirmed = false;
                    return true;
                }

                ActiveSubScreen?.OnExiting(null);
                backgroundMusic.Stop();
                previewTrackManager.StopAnyPlaying(this);

                if (client.Room == room)
                    client.LeaveRoom().FireAndForget();

                ornamentOverlayRegistration?.Dispose();
                ornamentOverlayRegistration = null;

                if (queueAgainAfterExit)
                    QueueAgainRequested?.Invoke();

                return false;
            }

            if (dialogOverlay.CurrentDialog is ConfirmDialog confirmDialog)
                confirmDialog.PerformOkAction();
            else if (CanLeave)
                dialogOverlay.Push(new ConfirmDialog(RankedPlayStrings.LeaveConfirmation(matchInfo.Teammate!.Username), leave));
            else
                Forfeit();

            return true;
        }

        private void leave()
        {
            if (CanLeave)
                exit(false);
            else
                // The teammate is gone by now, so leaving would forfeit. Scheduled for this dialog to close before the one which says so.
                Schedule(this.Exit);
        }

        public void Forfeit()
        {
            LocalisableString message = RankedPlayStrings.ForfeitConfirmation;

            if (matchInfo.IsTeammatePresent)
            {
                string teammate = matchInfo.Teammate!.Username;

                message = matchInfo.ForfeitVotes.Contains(matchInfo.Teammate.Id)
                    ? RankedPlayStrings.ForfeitAgreeConfirmation(teammate)
                    : RankedPlayStrings.ForfeitTogetherConfirmation(teammate);
            }

            dialogOverlay.Push(new ConfirmDialog(message, () => client.Forfeit().FireAndForget()));
        }

        // Scheduled for the match info to have the new state.
        private void onMatchRoomStateChanged(MatchRoomState _) => Scheduler.AddOnce(updateForfeitText);

        /// <summary>
        /// Shows that one of the two on a side wants to forfeit, which takes both.
        /// </summary>
        private void updateForfeitText()
        {
            forfeitText.Alpha = CanLeave && matchInfo.ForfeitVotes.Length > 0 ? 1 : 0;

            if (matchInfo.Teammate != null)
            {
                forfeitText.Text = matchInfo.ForfeitVotes.Contains(matchInfo.Teammate.Id)
                    ? RankedPlayStrings.TeammateWantsToForfeit(matchInfo.Teammate.Username)
                    : RankedPlayStrings.YouWantToForfeit;
            }
        }

        public override void OnResuming(ScreenTransitionEvent e)
        {
            base.OnResuming(e);

            if (client.Room != room)
            {
                Schedule(onRoomUpdated);
                return;
            }

            if (e.Last is RankedPlaySongSelect)
            {
                backgroundMusic.Play();
                ornament.Show();
            }

            if (e.Last is not MultiplayerPlayerLoader playerLoader)
                return;

            // The server ended the song already, such as when the match was forfeited.
            if (client.LocalUser?.State == MultiplayerUserState.Idle)
                return;

            if (!playerLoader.GameplayPassed)
            {
                client.AbortGameplay().FireAndForget();
                return;
            }

            client.ChangeState(MultiplayerUserState.Idle).FireAndForget();
        }

        public void PresentBeatmap(WorkingBeatmap beatmap, RulesetInfo ruleset)
        {
            // Do nothing to prevent the user from potentially being kicked out
            // of gameplay due to the screen performer's internal processes.
        }

        protected override void Dispose(bool isDisposing)
        {
            if (client.IsNotNull())
            {
                client.RoomUpdated -= onRoomUpdated;
                client.UserStateChanged -= onUserStateChanged;
                client.LoadRequested -= onLoadRequested;
                client.MatchRoomStateChanged -= onMatchRoomStateChanged;
            }

            ornamentOverlayRegistration?.Dispose();
            ornamentOverlayRegistration = null;

            base.Dispose(isDisposing);
        }
    }
}
