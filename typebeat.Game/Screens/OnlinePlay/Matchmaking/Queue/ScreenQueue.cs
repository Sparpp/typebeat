// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Audio;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Screens;
using osu.Framework.Threading;
using osuTK;
using Realms;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Matchmaking;
using typebeat.Game.Online.Matchmaking.Requests;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Online.RankedPlay;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Chat;
using typebeat.Game.Overlays.Dashboard;
using typebeat.Game.Overlays.Profile.Header.Components;
using typebeat.Game.Overlays.Volume;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.OnlinePlay.Match.Components;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.Match;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay;
using typebeat.Game.Users;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.Queue
{
    /// <summary>
    /// Everything of Versus outside its match: the queue, and the room of a match with friends. The match screen opens
    /// over it, and a player whose connection drops during the match waits here to be taken back into it.
    /// </summary>
    public partial class ScreenQueue : OsuScreen
    {
        private const int waiting_loop_delay = 2000;
        private const int good_luck_length = 2000;

        public override bool? ApplyModTrackAdjustments => false;

        protected override UserActivity InitialActivity => new UserActivity.SearchingForLobby();

        protected override BackgroundScreen CreateBackground() => new MatchmakingBackgroundScreen(colourProvider);

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Plum);

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private UserLookupCache userLookupCache { get; set; } = null!;

        [Resolved]
        private MusicController music { get; set; } = null!;

        [Resolved]
        private DashboardOverlay? dashboard { get; set; }

        private readonly IBindable<bool> isConnected = new Bindable<bool>();
        private readonly IBindable<APIState> apiState = new Bindable<APIState>();

        private readonly Bindable<IReadOnlyList<MatchmakingPool>?> availablePools = new Bindable<IReadOnlyList<MatchmakingPool>?>();
        private readonly Bindable<MatchmakingPool?> selectedPool = new Bindable<MatchmakingPool?>();
        private readonly Bindable<QueueState> queueState = new Bindable<QueueState>();
        private readonly BindableBool canPlay = new BindableBool();

        private GridContainer mainGrid = null!;
        private QueueVisualisation cloud = null!;
        private RoomPlaces places = null!;
        private Drawable recentMatches = null!;
        private FillFlowContainer resultPanelContainer = null!;
        private Drawable chat = null!;
        private Container chatContent = null!;
        private Container mainContent = null!;
        private ProfileValueDisplay typingSpeed = null!;
        private ProfileValueDisplay record = null!;
        private OsuTextFlowContainer message = null!;
        private FormMultiEnumDropdown<BeatmapLanguage> languages = null!;

        private Sample? enqueueSample;
        private Sample? matchFoundSample;
        private DrawableSample waitingLoop = null!;
        private SampleChannel? waitingLoopChannel;
        private ScheduledDelegate? startWaitingLoop;

        private CancellationTokenSource userLookupCancellation = new CancellationTokenSource();

        private View? shownView;

        private VersusStatus? lastStatus;
        private bool statusKnown;
        private int lastStatusRequest;

        private double searchingSince;
        private long? pairMatchRoomId;
        private ScheduledDelegate? joinMatchRoom;
        private bool queueAgain;

        private Action? pendingJoin;
        private bool enteringRoom;

        /// <summary>
        /// The room the player is in, kept while they are taken back into its match.
        /// </summary>
        private Room? room;

        /// <summary>
        /// Whether the room's match was running when the room was last seen.
        /// </summary>
        private bool matchRunning;

        /// <summary>
        /// Whether the connection went since the room was joined, which tells a drop from leaving by choice.
        /// </summary>
        private bool dropped;

        private bool rejoining;

        private string[] languageNames => languages.SelectedValues.Value.Select(l => l.ToCanonicalName()).ToArray();

        /// <summary>
        /// The screen a running match is played on.
        /// </summary>
        /// <param name="room">The match's room.</param>
        /// <param name="playAgain">What "Play again" does after a match from the queue, or null for a pair, who come back here instead.</param>
        protected virtual OsuScreen CreateMatchScreen(MultiplayerRoom room, Action? playAgain) => new RankedPlayScreen(room) { QueueAgainRequested = playAgain };

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            enqueueSample = audio.Samples.Get(@"Multiplayer/Matchmaking/enqueue");
            matchFoundSample = audio.Samples.Get(@"Multiplayer/Matchmaking/match-found");

            InternalChildren = new Drawable[]
            {
                waitingLoop = new DrawableSample(audio.Samples.Get(@"Multiplayer/Matchmaking/waiting-loop")),
                new ScrollAdjustsVolume(),
                // The layout does not fit larger UI scales.
                new DrawSizePreservingFillContainer
                {
                    Child = new OsuContextMenuContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = mainGrid = new GridContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            // Clear of the back button.
                            Padding = new MarginPadding(20) { Bottom = 60 },
                            RowDimensions =
                            [
                                new Dimension(),
                                new Dimension(GridSizeMode.Relative, 0.45f)
                            ],
                            Content = new[]
                            {
                                new Drawable[]
                                {
                                    new Panel
                                    {
                                        Child = createSection(RankedPlayLobbyStrings.QueuedPlayers, new Container
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Children = new Drawable[]
                                            {
                                                cloud = new QueueVisualisation
                                                {
                                                    Anchor = Anchor.Centre,
                                                    Origin = Anchor.Centre,
                                                    RelativeSizeAxes = Axes.Both,
                                                    Size = new Vector2(0.85f)
                                                },
                                                places = new RoomPlaces
                                                {
                                                    Anchor = Anchor.Centre,
                                                    Origin = Anchor.Centre,
                                                },
                                            }
                                        }),
                                    },
                                    new Panel
                                    {
                                        Children = new[]
                                        {
                                            recentMatches = createSection(RankedPlayLobbyStrings.RecentMatches, new OsuScrollContainer(Direction.Vertical)
                                            {
                                                RelativeSizeAxes = Axes.Both,
                                                ScrollbarOverlapsContent = false,
                                                Child = resultPanelContainer = new FillFlowContainer
                                                {
                                                    RelativeSizeAxes = Axes.X,
                                                    AutoSizeAxes = Axes.Y,
                                                    Spacing = new Vector2(10),
                                                }
                                            }),
                                            chat = createSection(RankedPlayLobbyStrings.Chat, chatContent = new Container { RelativeSizeAxes = Axes.Both }),
                                        }
                                    },
                                },
                                new Drawable[]
                                {
                                    new Panel
                                    {
                                        Child = createSection(RankedPlayLobbyStrings.Queues, mainContent = new Container { RelativeSizeAxes = Axes.Both }),
                                    },
                                    new Panel
                                    {
                                        Child = createSection(RankedPlayLobbyStrings.You, new OsuScrollContainer(Direction.Vertical)
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Child = new FillFlowContainer
                                            {
                                                RelativeSizeAxes = Axes.X,
                                                AutoSizeAxes = Axes.Y,
                                                Direction = FillDirection.Vertical,
                                                Padding = new MarginPadding { Horizontal = 5 },
                                                Spacing = new Vector2(0, 10),
                                                Children = new Drawable[]
                                                {
                                                    new FillFlowContainer
                                                    {
                                                        AutoSizeAxes = Axes.Both,
                                                        Direction = FillDirection.Horizontal,
                                                        Spacing = new Vector2(30, 0),
                                                        Children = new Drawable[]
                                                        {
                                                            typingSpeed = new ProfileValueDisplay { Title = RankedPlayLobbyStrings.TypingSpeed },
                                                            record = new ProfileValueDisplay { Title = RankedPlayLobbyStrings.Record },
                                                        }
                                                    },
                                                    message = new OsuTextFlowContainer(t => t.Font = OsuFont.Style.Body)
                                                    {
                                                        RelativeSizeAxes = Axes.X,
                                                        AutoSizeAxes = Axes.Y,
                                                    },
                                                    languages = new LanguagesDropdown
                                                    {
                                                        Caption = RankedPlayLobbyStrings.SongLanguages,
                                                        Items = BeatmapLanguageExtensions.DisplayOrder.Where(l => l != BeatmapLanguage.Instrumental),
                                                        EmptyText = RankedPlayLobbyStrings.NoLanguages,
                                                        SelectionText = l => l.ToDisplayText(),
                                                        ToggleRule = BeatmapLanguageExtensions.Toggle,
                                                        Alpha = 0,
                                                    },
                                                }
                                            }
                                        }),
                                    },
                                }
                            }
                        }
                    }
                }
            };

            Drawable createSection(LocalisableString header, Drawable content) => new GridContainer
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding(10),
                RowDimensions = [new Dimension(GridSizeMode.AutoSize)],
                Content = new[]
                {
                    new Drawable[] { new QueueSectionHeader(header) },
                    new[] { content },
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            ownMaps.BindValueChanged(onOwnMapsChanged);

            int delay = 0;

            foreach (var d in mainGrid.Content.SelectMany(row => row))
            {
                d.FadeOut()
                 .Delay(delay)
                 .FadeInFromZero(500, Easing.OutQuint);

                delay += 100;
            }

            var saved = BeatmapLanguageExtensions.FromCanonicalList(config.Get<string>(OsuSetting.VersusLanguages));
            languages.SelectedValues.Value = saved.Count > 0 ? saved : playedLanguages();
            languages.SelectedValues.BindValueChanged(selected =>
            {
                config.SetValue(OsuSetting.VersusLanguages, selected.NewValue.ToCanonicalList());
                refreshStatus();
            });

            client.RoomUpdated += onRoomUpdated;
            client.MatchmakingLobbyStatusChanged += onLobbyStatusChanged;
            client.MatchmakingQueueStatusChanged += onQueueStatusChanged;
            client.MatchmakingQueueJoined += onQueueJoined;
            client.MatchmakingQueueLeft += resetQueue;
            client.MatchmakingRoomReady += onMatchRoomReady;
            client.RankedPlayRoomClosed += onRoomClosed;

            queueState.BindValueChanged(onQueueStateChanged);
            selectedPool.BindValueChanged(_ =>
            {
                refreshLobby();
                updateView();
            });

            isConnected.BindTo(client.IsConnected);
            isConnected.BindValueChanged(connected =>
            {
                if (!connected.NewValue)
                    dropped = true;

                Schedule(() =>
                {
                    refreshStatus();
                    refreshLobby();
                    rejoin();
                });
            });

            apiState.BindTo(api.State);
            apiState.BindValueChanged(state => Schedule(() =>
            {
                // Logged out. A connection that only dropped comes back by itself.
                if (state.NewValue == APIState.Offline && this.IsCurrentScreen())
                    this.Exit();
            }), true);
        }

        /// <summary>
        /// The languages of the songs the player passed on this computer, or English when there are none.
        /// </summary>
        private IReadOnlyList<BeatmapLanguage> playedLanguages()
        {
            var played = realm.Run(r => r.All<ScoreInfo>()
                                         .Filter($@"{nameof(ScoreInfo.RealmUser)}.{nameof(RealmUser.OnlineID)} == $0 AND {nameof(ScoreInfo.DeletePending)} == false", api.LocalUser.Value.OnlineID)
                                         .AsEnumerable()
                                         .Where(s => s.Rank != ScoreRank.F && s.BeatmapInfo != null)
                                         .SelectMany(s => s.BeatmapInfo!.Metadata.Languages)
                                         .Where(l => l != BeatmapLanguage.Instrumental)
                                         .Distinct()
                                         .ToArray());

            played = BeatmapLanguageExtensions.Normalise(played).ToArray();
            return played.Length > 0 ? played : new[] { BeatmapLanguage.English };
        }

        #region Screen

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);

            this.FadeInFromZero(250);
            refreshStatus();
            refreshRecord();
            updateView();

            pendingJoin?.Invoke();
            pendingJoin = null;
        }

        public override void OnResuming(ScreenTransitionEvent e)
        {
            base.OnResuming(e);

            this.FadeIn(250);
            refreshStatus();
            refreshRecord();
            refreshLobby();
            Schedule(onRoomUpdated);
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            base.OnSuspending(e);
            onLeaving();
        }

        public override bool OnBackButton()
        {
            // The others are on their way into the match.
            if (queueState.Value == QueueState.RoomReady)
                return true;

            if (room == null)
                return false;

            leaveRoom();
            return true;
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (base.OnExiting(e))
                return true;

            onLeaving();

            if (client.Room != null)
                client.LeaveRoom().FireAndForget();

            return false;
        }

        private void onLeaving()
        {
            stopQueue();
            client.InviteRival = null;
            client.InviteTeammate = null;

            if (isConnected.Value)
                client.MatchmakingLeaveLobby().FireAndForget();

            this.FadeOut(250);
        }

        #endregion

        #region Status

        private void refreshStatus()
        {
            if (!this.IsCurrentScreen())
                return;

            int request = ++lastStatusRequest;

            requestStatus().FireAndForget(onError: _ => Schedule(() => setStatus(null)));

            async Task requestStatus()
            {
                VersusStatus? status = isConnected.Value ? await client.GetVersusStatus(languageNames).ConfigureAwait(true) : null;

                // None are listed while Versus is switched off.
                if (status != null && !(availablePools.Value?.Count > 0))
                {
                    availablePools.Value = await client.GetMatchmakingPoolsOfType(MatchmakingPoolType.RankedPlay).ConfigureAwait(true);
                    selectedPool.Value = availablePools.Value.FirstOrDefault();
                }

                // Only the answer for the languages ticked now counts.
                if (request == lastStatusRequest)
                    setStatus(status);
            }
        }

        private void setStatus(VersusStatus? status)
        {
            lastStatus = status;
            statusKnown = true;
            updateView();
        }

        private void refreshRecord()
        {
            var request = new GetUserRequest(api.LocalUser.Value.Id);
            request.Success += user => Schedule(() =>
                record.Content.Text = UserProfileOverlayStrings.VersusRecord(user.VersusStatistics?.Wins ?? 0, user.VersusStatistics?.Losses ?? 0));
            api.Queue(request);
        }

        #endregion

        #region Lobby

        private void refreshLobby()
        {
            resultPanelContainer.Clear();
            resultPanelContainer.LayoutDuration = 0;
            cloud.Users = Array.Empty<APIUser>();

            if (selectedPool.Value != null && isConnected.Value && this.IsCurrentScreen())
                client.MatchmakingJoinLobbyWithParams(new MatchmakingJoinLobbyRequest { PoolId = selectedPool.Value.Id }).FireAndForget();
        }

        private void onLobbyStatusChanged(MatchmakingLobbyStatus status)
        {
            userLookupCancellation.Cancel();
            var cancellation = userLookupCancellation = new CancellationTokenSource();

            // The player is shown in the middle already.
            int[] others = status.UsersInQueue.Where(id => id != api.LocalUser.Value.Id).ToArray();

            userLookupCache.GetUsersAsync(others, cancellation.Token)
                           .ContinueWith(result => Schedule(() =>
                           {
                               if (!cancellation.IsCancellationRequested)
                                   cloud.Users = result.GetResultSafely().OfType<APIUser>().ToArray();
                           }), cancellation.Token);

            loadRecentMatches(status.RecentMatches.OfType<RankedPlayRoomState>().ToArray()).FireAndForget();
        }

        private int historyInsertOrder;

        private async Task loadRecentMatches(RankedPlayRoomState[] matches)
        {
            const int max_panels = 50;

            await userLookupCache.GetUsersAsync(matches.SelectMany(m => m.Users.Keys.Union(m.Teams.Keys)).ToArray()).ConfigureAwait(false);

            Scheduler.Add(() =>
            {
                foreach (var match in matches)
                {
                    resultPanelContainer.Insert(historyInsertOrder--, new RankedPlayMatchPanel(match)
                    {
                        RelativeSizeAxes = Axes.X,
                        Width = 0.48f
                    });
                }

                if (resultPanelContainer.Any(c => c.Position != Vector2.Zero))
                {
                    resultPanelContainer.LayoutDuration = 400;
                    resultPanelContainer.LayoutEasing = Easing.OutQuint;
                }

                while (resultPanelContainer.Count > max_panels)
                    resultPanelContainer.Children.First().RemoveAndDisposeImmediately();
            });
        }

        #endregion

        #region Queue

        private void startQueue()
        {
            if (!isConnected.Value || selectedPool.Value == null)
                return;

            // The host of a 2v2 room queues with the teammate in it.
            bool asPair = room != null && client.Room != null;
            int poolId = asPair ? 2 : selectedPool.Value.Id;

            showSearching();

            joinQueue().FireAndForget(onError: _ => Schedule(resetQueue));

            async Task joinQueue()
            {
                // The room of a match just played is left in the background, and nobody can queue while in a room.
                if (!asPair)
                    await client.LeaveRoom().ConfigureAwait(true);

                if (queueState.Value == QueueState.Searching)
                    await client.MatchmakingJoinQueue(poolId).ConfigureAwait(false);
            }
        }

        private void showSearching()
        {
            searchingSince = Time.Current;
            queueState.Value = QueueState.Searching;
        }

        private void onQueueJoined()
        {
            // The host of the room queued both players.
            if (room != null && queueState.Value == QueueState.Idle)
                showSearching();
        }

        /// <summary>
        /// Leaves the queue, which also declines a match found.
        /// </summary>
        private void stopQueue()
        {
            if (queueState.Value is QueueState.Searching or QueueState.WaitingForOpponents)
                client.MatchmakingLeaveQueue().FireAndForget();

            resetQueue();
        }

        /// <summary>
        /// Back to the start, with the server's queue already left.
        /// </summary>
        private void resetQueue() => queueState.Value = QueueState.Idle;

        private void onRoomClosed(string message) => resetQueue();

        private void onQueueStatusChanged(MatchmakingQueueStatus newStatus)
        {
            // Given up here meanwhile.
            if (queueState.Value == QueueState.Idle)
                return;

            switch (newStatus)
            {
                case MatchmakingQueueStatus.Searching:
                    queueState.Value = QueueState.Searching;
                    break;

                case MatchmakingQueueStatus.MatchFound:
                    client.MatchmakingAcceptInvitation().FireAndForget();
                    queueState.Value = QueueState.WaitingForOpponents;
                    break;
            }
        }

        private void onMatchRoomReady(long roomId, string password)
        {
            if (queueState.Value != QueueState.WaitingForOpponents)
                return;

            pairMatchRoomId = room != null ? roomId : null;
            queueState.Value = QueueState.RoomReady;
            joinMatchRoom = Scheduler.AddDelayed(() => Join(new Room { RoomID = roomId, Type = MatchType.RankedPlay }, password), good_luck_length);
        }

        private void onQueueStateChanged(ValueChangedEvent<QueueState> state)
        {
            joinMatchRoom?.Cancel();
            stopWaitingLoop();

            switch (state.NewValue)
            {
                case QueueState.Searching:
                    enqueueSample?.Play();
                    startWaitingLoop = Scheduler.AddDelayed(playWaitingLoop, waiting_loop_delay);
                    break;

                case QueueState.WaitingForOpponents:
                    matchFoundSample?.Play();
                    music.DuckMomentarily(1250);
                    playWaitingLoop();
                    break;
            }

            updateView();
        }

        private void playWaitingLoop()
        {
            waitingLoopChannel = waitingLoop.GetChannel();
            if (waitingLoopChannel == null)
                return;

            waitingLoopChannel.Looping = true;
            waitingLoopChannel.Play();

            waitingLoop.VolumeTo(1)
                       .Delay(2000)
                       .VolumeTo(0, 12000);
        }

        private void stopWaitingLoop()
        {
            startWaitingLoop?.Cancel();
            waitingLoopChannel?.Stop();
            waitingLoopChannel?.Dispose();
            waitingLoopChannel = null;
        }

        #endregion

        #region Room

        private void inviteRival(int userId)
        {
            dashboard?.Hide();

            if (room == null)
                createRoom(2, () => client.InvitePlayer(userId).FireAndForget());
            else
                invite(userId, false);
        }

        private void inviteTeammate(int userId)
        {
            dashboard?.Hide();

            if (room == null)
                createRoom(4, () => client.InviteToTeam(userId, true).FireAndForget());
            else
                invite(userId, true);
        }

        private void invite(int userId, bool teammate)
        {
            // Once a match was played, whoever joins takes the place somebody left.
            bool pickTeam = client.Room?.Settings.MaxParticipants > 2 && stage == RankedPlayStage.WaitForJoin;
            (pickTeam ? client.InviteToTeam(userId, teammate) : client.InvitePlayer(userId)).FireAndForget();
        }

        private RankedPlayStage stage => (client.Room?.MatchState as RankedPlayRoomState)?.Stage ?? RankedPlayStage.WaitForJoin;

        private void createRoom(byte places, Action created)
        {
            var newRoom = new Room
            {
                Name = $"{api.LocalUser.Value.Username}'s match",
                // Room ids can be guessed. The invite carries the password.
                Password = Guid.NewGuid().ToString("N"),
                Type = MatchType.RankedPlay,
                MaxParticipants = places,
            };

            enterRoom(newRoom, () => client.CreateRoom(newRoom), created);
        }

        /// <summary>
        /// Joins a Versus room, as soon as this screen is open.
        /// </summary>
        public void Join(Room room, string? password)
        {
            if (!this.IsCurrentScreen())
            {
                pendingJoin = () => Join(room, password);
                return;
            }

            room.Password = password;
            enterRoom(room, () => client.JoinRoom(room, password));
        }

        private void enterRoom(Room newRoom, Func<Task> enter, Action? entered = null)
        {
            if (enteringRoom)
                return;

            enteringRoom = true;
            updateView();
            enterAsync().FireAndForget(onError: _ => Schedule(() =>
            {
                resetQueue();
                refreshStatus();
            }));

            async Task enterAsync()
            {
                try
                {
                    // A pair moves from its own room to the match's.
                    if (room != null)
                        await client.LeaveRoom().ConfigureAwait(true);

                    // The server takes nobody into a Versus room who did not ask for the status on this connection.
                    await client.GetVersusStatus(languageNames).ConfigureAwait(true);

                    if (!this.IsCurrentScreen())
                        return;

                    await enter().ConfigureAwait(true);
                }
                finally
                {
                    enteringRoom = false;
                }

                if (!this.IsCurrentScreen())
                {
                    client.LeaveRoom().FireAndForget();
                    return;
                }

                room = newRoom;
                dropped = false;
                chatContent.Child = new LobbyChatDisplay(newRoom) { RelativeSizeAxes = Axes.Both };

                if (client.Room != null)
                {
                    Activity.Value = new UserActivity.InLobby(client.Room);

                    // "Play again" stays in the pool of a match which was rejoined.
                    if (client.Room.Host == null)
                        selectedPool.Value = availablePools.Value?.FirstOrDefault(p => p.Id == client.Room.Settings.MaxParticipants / 2) ?? selectedPool.Value;
                }

                resetQueue();
                onRoomUpdated();
                entered?.Invoke();
            }
        }

        private void leaveRoom()
        {
            stopQueue();
            roomLeft();
        }

        private void roomLeft()
        {
            room = null;
            matchRunning = false;
            chatContent.Clear();
            Activity.Value = InitialActivity;

            updateView();
            // The server offers the way back into a running match only once the leave is through.
            client.LeaveRoom().ContinueWith(_ => Schedule(refreshStatus));

            if (queueAgain)
                startQueue();
            queueAgain = false;
        }

        private void onRoomUpdated()
        {
            // The match opens once the join is through.
            if (room == null || rejoining)
                return;

            if (client.Room == null)
            {
                onRoomLost();
                return;
            }

            bool inLobby = stage is RankedPlayStage.WaitForJoin or RankedPlayStage.Ended;

            // Opened once for each match: a player who leaves its screen is leaving the room, which takes a moment.
            bool started = !inLobby && !matchRunning;
            matchRunning = !inLobby;

            updateView();

            if (started && this.IsCurrentScreen())
            {
                dashboard?.Hide();
                this.Push(CreateMatchScreen(client.Room, client.Room.RoomID == pairMatchRoomId ? null : () => queueAgain = true));
            }
        }

        private void onRoomLost()
        {
            // The match screen and a song played over it leave by themselves, and OnResuming comes back here.
            if (!this.IsCurrentScreen())
                return;

            if (!matchRunning || !dropped)
            {
                roomLeft();
                return;
            }

            updateView();
            rejoin();
        }

        /// <summary>
        /// Takes the player back into the match they dropped out of. The server keeps their place for as long as it runs.
        /// </summary>
        private void rejoin()
        {
            if (room == null || rejoining || !matchRunning || !this.IsCurrentScreen() || client.Room != null || !isConnected.Value)
                return;

            Room lostRoom = room;

            rejoining = true;
            // A refusal means the match is over. The server says why.
            rejoinAsync().FireAndForget(onError: _ => Schedule(() =>
            {
                if (room == lostRoom)
                    roomLeft();
            }));

            async Task rejoinAsync()
            {
                try
                {
                    await client.GetVersusStatus(languageNames).ConfigureAwait(true);

                    if (!this.IsCurrentScreen() || room != lostRoom)
                        return;

                    dropped = false;
                    await client.JoinRoom(lostRoom, lostRoom.Password).ConfigureAwait(true);
                }
                catch (Exception e) when (e.GetBaseException() is not HubException)
                {
                    // The connection went again: try once more when it is back, or shortly if it already is.
                    Logger.Log($"Rejoining the match failed: {e.Message}", LoggingTarget.Network);
                    dropped = true;
                    Scheduler.AddDelayed(rejoin, 1000);
                    return;
                }
                finally
                {
                    rejoining = false;
                }

                // Given up meanwhile.
                if (!this.IsCurrentScreen() || room != lostRoom)
                {
                    client.LeaveRoom().FireAndForget();
                    return;
                }

                if (client.Room != null)
                    matchRunning = false;
                onRoomUpdated();
            }
        }

        #endregion

        #region View

        /// <summary>
        /// Shows what fits the status, the queue and the room now.
        /// </summary>
        private void updateView()
        {
            if (!this.IsCurrentScreen())
                return;

            var view = currentView();
            // Another room would give up the place in the running match, so only the way back is offered then.
            bool ready = lastStatus is { Enabled: true, Wpm: not null, RejoinRoomId: null };

            canPlay.Value = view == View.Idle && ready && lastStatus!.EnoughSongs && selectedPool.Value != null && !enteringRoom;

            var (teammates, rivals) = otherPlayers();
            int teamSize = (client.Room?.Settings.MaxParticipants ?? 2) / 2;
            bool open = view is View.WaitingForRival or View.WaitingForPlayers or View.Pair;

            ownMaps.Value = ownMapsOfRoom;

            client.InviteRival = canPlay.Value || (open && rivals.Length < teamSize) ? inviteRival : null;
            client.InviteTeammate = canPlay.Value || (open && teammates.Length < teamSize - 1) ? inviteTeammate : null;

            typingSpeed.Content.Text = lastStatus?.Wpm is int wpm ? RankedPlayStrings.Wpm(wpm) : "-";
            LocalisableString? reason = view == View.Idle && statusKnown ? reasonNotReady() : null;
            message.Text = reason ?? string.Empty;
            message.Alpha = reason == null ? 0 : 1;
            languages.Alpha = ready ? 1 : 0;
            languages.Current.Disabled = view != View.Idle || enteringRoom;

            // The room of a match from the queue has no host, as the server starts it.
            bool invited = room != null && client.Room?.Host != null;

            places.SetPlayers(api.LocalUser.Value, teammates, rivals, invited ? teamSize : 0);
            cloud.FadeTo(invited ? 0.1f : 1, 500, Easing.OutQuint);

            bool chatting = invited && teammates.Length + rivals.Length > 0;
            chat.FadeTo(chatting ? 1 : 0, 200);
            recentMatches.FadeTo(chatting ? 0 : 1, 200);

            if (view == shownView)
                return;

            shownView = view;
            mainContent.FadeInFromZero(500, Easing.OutQuint);
            mainContent.Child = new FillFlowContainer
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(10),
                ChildrenEnumerable = createContent(view).Select(d => d.With(c => c.Anchor = c.Origin = Anchor.TopCentre)),
            };
        }

        /// <summary>
        /// Whether the players of the invited 1v1 match pick from their own maps, as its host has set it.
        /// </summary>
        private readonly BindableBool ownMaps = new BindableBool();

        private bool ownMapsOfRoom => (client.Room?.MatchState as RankedPlayRoomState)?.OwnMaps == true;

        /// <summary>
        /// Tells the rival about <see cref="ownMaps"/>.
        /// </summary>
        private Drawable? ownMapsNote;

        private void onOwnMapsChanged(ValueChangedEvent<bool> e)
        {
            ownMapsNote?.FadeTo(e.NewValue ? 1 : 0, 200);

            if (client.IsHost && e.NewValue != ownMapsOfRoom)
                client.SetOwnMaps(e.NewValue).FireAndForget(onError: _ => Schedule(updateView));
        }

        private (APIUser?[] teammates, APIUser?[] rivals) otherPlayers()
        {
            if (room == null || client.Room == null)
                return ([], []);

            int ownId = api.LocalUser.Value.Id;
            var teams = (client.Room.MatchState as RankedPlayRoomState)?.Teams ?? [];
            var others = client.Room.Users.Where(u => u.UserID != ownId)
                               .ToLookup(u => teams.TryGetValue(ownId, out int own) && teams.TryGetValue(u.UserID, out int team) && team == own, u => u.User);

            return (others[true].ToArray(), others[false].ToArray());
        }

        private View currentView()
        {
            switch (queueState.Value)
            {
                case QueueState.Searching:
                    return View.Searching;

                case QueueState.WaitingForOpponents:
                    return View.WaitingForOpponents;

                case QueueState.RoomReady:
                    return View.GoodLuck;
            }

            if (room == null)
                return lastStatus?.RejoinRoomId != null ? View.Rejoin : View.Idle;

            if (client.Room == null)
                return View.Reconnecting;

            if (client.Room.Host == null)
                return View.GoodLuck;

            if (client.Room.Users.Count < client.Room.Settings.MaxParticipants)
            {
                if (client.Room.Settings.MaxParticipants == 2)
                    return View.WaitingForRival;

                return client.IsHost && client.Room.Users.Count == 2 && stage == RankedPlayStage.WaitForJoin ? View.Pair : View.WaitingForPlayers;
            }

            return client.IsHost ? View.Start : View.WaitingForHost;
        }

        private LocalisableString? reasonNotReady()
        {
            if (lastStatus == null)
                return RankedPlayLobbyStrings.NotConnected;

            if (!lastStatus.Enabled)
                return RankedPlayLobbyStrings.SwitchedOff;

            if (lastStatus.Wpm == null)
                return RankedPlayLobbyStrings.NotReady(lastStatus.Songs, lastStatus.RequiredSongs);

            return lastStatus.EnoughSongs ? (LocalisableString?)null : RankedPlayLobbyStrings.MoreLanguages;
        }

        private IEnumerable<Drawable> createContent(View view)
        {
            switch (view)
            {
                case View.Idle:
                    yield return new PoolSelector
                    {
                        AvailablePools = { BindTarget = availablePools },
                        SelectedPool = { BindTarget = selectedPool }
                    };
                    yield return createButton(RankedPlayLobbyStrings.BeginQueueing, startQueue, new SelectionButton(), canPlay);
                    yield return createButton(RankedPlayLobbyStrings.InviteAFriend, showFriends, enabled: canPlay);
                    yield return createText(RankedPlayLobbyStrings.InviteHint);

                    break;

                case View.Searching:
                    yield return createTitle(RankedPlayLobbyStrings.SearchingForMatch);
                    yield return new QueueTimerText(searchingSince) { Font = OsuFont.Style.Body };
                    yield return createSpinner();
                    yield return createStopButton(RankedPlayLobbyStrings.StopQueueing, stopQueue);

                    break;

                case View.WaitingForOpponents:
                    yield return createTitle(RankedPlayLobbyStrings.WaitingForOpponents);
                    yield return createSpinner();

                    break;

                case View.GoodLuck:
                    yield return createTitle(RankedPlayLobbyStrings.GoodLuck);

                    break;

                case View.Pair:
                    yield return createButton(RankedPlayLobbyStrings.BeginQueueing, startQueue);
                    yield return createButton(RankedPlayLobbyStrings.InviteAFriend, showFriends);
                    yield return createText(RankedPlayLobbyStrings.InviteHint);
                    yield return createStopButton(RankedPlayLobbyStrings.LeaveRoom, leaveRoom);

                    break;

                case View.WaitingForRival:
                case View.WaitingForPlayers:
                    yield return createTitle(view == View.WaitingForRival ? RankedPlayLobbyStrings.WaitingForRival : RankedPlayLobbyStrings.WaitingForPlayers);
                    yield return createText(RankedPlayLobbyStrings.InviteHint);
                    if (view == View.WaitingForRival)
                        yield return createOwnMapsSwitch();
                    yield return createButton(RankedPlayLobbyStrings.InviteAFriend, showFriends);
                    yield return createStopButton(RankedPlayLobbyStrings.LeaveRoom, leaveRoom);

                    break;

                case View.Start:
                    if (client.Room!.Settings.MaxParticipants == 2)
                        yield return createOwnMapsSwitch();
                    yield return createButton(RankedPlayLobbyStrings.Start, () => client.StartMatch().FireAndForget());
                    yield return createStopButton(RankedPlayLobbyStrings.LeaveRoom, leaveRoom);

                    break;

                case View.WaitingForHost:
                    yield return createTitle(RankedPlayLobbyStrings.WaitingForHost);
                    yield return createSpinner();
                    yield return ownMapsNote = createText(RankedPlayLobbyStrings.OwnMapsDescription).With(t => t.Alpha = ownMaps.Value ? 1 : 0);
                    yield return createStopButton(RankedPlayLobbyStrings.LeaveRoom, leaveRoom);

                    break;

                case View.Rejoin:
                    yield return createTitle(RankedPlayLobbyStrings.MatchRunning);
                    yield return createButton(RankedPlayLobbyStrings.RejoinMatch,
                        () => Join(new Room { RoomID = lastStatus!.RejoinRoomId, Type = MatchType.RankedPlay }, lastStatus.RejoinPassword), new SelectionButton());

                    break;

                case View.Reconnecting:
                    yield return createText(RankedPlayLobbyStrings.Reconnecting);
                    yield return createSpinner();
                    yield return createStopButton(RankedPlayLobbyStrings.LeaveRoom, leaveRoom);

                    break;
            }

            ShearedButton createButton(LocalisableString text, Action action, ShearedButton? button = null, IBindable<bool>? enabled = null)
            {
                button ??= new ShearedButton();
                button.Width = 200;
                button.Text = text;
                button.Action = action;
                button.DarkerColour = colours.Blue2;
                button.LighterColour = colours.Blue1;
                // After the action, which enables the button.
                if (enabled != null)
                    button.Enabled.BindTarget = enabled;
                return button;
            }

            ShearedButton createStopButton(LocalisableString text, Action action)
            {
                var button = createButton(text, action);
                button.DarkerColour = colours.Red3;
                button.LighterColour = colours.Red4;
                return button;
            }

            Container createOwnMapsSwitch() => new Container
            {
                Width = 300,
                AutoSizeAxes = Axes.Y,
                Child = new FormCheckBox
                {
                    Caption = RankedPlayLobbyStrings.OwnMaps,
                    HintText = RankedPlayLobbyStrings.OwnMapsDescription,
                    Current = ownMaps,
                },
            };

            OsuSpriteText createTitle(LocalisableString text) => new OsuSpriteText
            {
                Text = text,
                Font = OsuFont.Style.Title,
            };

            OsuTextFlowContainer createText(LocalisableString text) => new OsuTextFlowContainer(t => t.Font = OsuFont.Style.Body)
            {
                Text = text,
                TextAnchor = Anchor.TopCentre,
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
            };

            LoadingSpinner createSpinner() => new LoadingSpinner { State = { Value = Visibility.Visible } };
        }

        private void showFriends()
        {
            if (dashboard == null)
                return;

            dashboard.Header.Current.Value = DashboardOverlayTabs.Friends;
            dashboard.Show();
        }

        #endregion

        protected override void Dispose(bool isDisposing)
        {
            stopWaitingLoop();

            base.Dispose(isDisposing);

            if (client.IsNotNull())
            {
                client.RoomUpdated -= onRoomUpdated;
                client.MatchmakingLobbyStatusChanged -= onLobbyStatusChanged;
                client.MatchmakingQueueStatusChanged -= onQueueStatusChanged;
                client.MatchmakingQueueJoined -= onQueueJoined;
                client.MatchmakingQueueLeft -= resetQueue;
                client.MatchmakingRoomReady -= onMatchRoomReady;
                client.RankedPlayRoomClosed -= onRoomClosed;
            }
        }

        private enum QueueState
        {
            Idle,
            Searching,
            WaitingForOpponents,
            RoomReady,
        }

        private enum View
        {
            Idle,
            Searching,
            WaitingForOpponents,
            GoodLuck,
            WaitingForRival,
            WaitingForPlayers,
            Pair,
            Start,
            WaitingForHost,
            Rejoin,
            Reconnecting,
        }

        private partial class Panel : Container
        {
            protected override Container<Drawable> Content { get; } = new Container
            {
                RelativeSizeAxes = Axes.Both,
                CornerRadius = 10,
                Masking = true,
            };

            public Panel()
            {
                RelativeSizeAxes = Axes.Both;
                Padding = new MarginPadding(5);
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                InternalChild = Content;
                Content.Add(new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Depth = float.MaxValue,
                    Colour = colourProvider.Background3,
                    Blending = BlendingParameters.Additive,
                    Alpha = 0.3f,
                });
            }
        }

        private partial class QueueSectionHeader : SectionHeader
        {
            public QueueSectionHeader(LocalisableString header)
                : base(header)
            {
                // Reduce base class padding.
                Margin = new MarginPadding { Top = 5, Bottom = 10, Horizontal = 5 };
            }
        }

        private partial class SelectionButton : ShearedButton, IKeyBindingHandler<GlobalAction>
        {
            public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
            {
                if (e.Action == GlobalAction.Select && !e.Repeat)
                {
                    TriggerClickWithSound();
                    return true;
                }

                return false;
            }

            public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
            {
            }
        }

        private partial class LanguagesDropdown : FormMultiEnumDropdown<BeatmapLanguage>
        {
            // Fits the panel.
            protected override DropdownMenu CreateMenu() => base.CreateMenu().With(m => m.MaxHeight = 130);
        }

        private partial class QueueTimerText : OsuSpriteText
        {
            private readonly double since;

            public QueueTimerText(double since)
            {
                this.since = since;
                AlwaysPresent = true;
            }

            protected override void Update()
            {
                base.Update();

                Text = TimeSpan.FromMilliseconds(Time.Current - since).ToFormattedDuration();
            }
        }

        private partial class LobbyChatDisplay(Room room) : MatchChatDisplay(room)
        {
            protected override ChatLine CreateMessage(Message message) => new LobbyMessage(message);

            private partial class LobbyMessage(Message message) : ChatLine(message)
            {
                protected override float Spacing => 5;
                protected override bool FitUsername => true;
            }
        }
    }
}
