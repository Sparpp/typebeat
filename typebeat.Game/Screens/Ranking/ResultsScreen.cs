// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Screens;
using typebeat.Game.Audio;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Placeholders;
using typebeat.Game.Overlays;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Backgrounds;
using typebeat.Game.Screens.Play;
using typebeat.Game.Skinning;
using osuTK;

namespace typebeat.Game.Screens.Ranking
{
    [Cached]
    public abstract partial class ResultsScreen : OsuScreen, IKeyBindingHandler<GlobalAction>
    {
        private static readonly float screen_height = 768 - TwoLayerButton.SIZE_EXTENDED.Y;

        protected override BackgroundScreen CreateBackground() => new BackgroundScreenSky();

        public override bool DisallowExternalBeatmapRulesetChanges => true;

        public override bool? AllowGlobalTrackControl => true;

        protected override OverlayActivation InitialOverlayActivationMode => OverlayActivation.UserTriggered;

        public readonly Bindable<ScoreInfo?> SelectedScore = new Bindable<ScoreInfo?>();

        public readonly ScoreInfo? Score;

        /// <summary>
        /// Everything above the buttons.
        /// </summary>
        protected Container MainContent { get; private set; } = null!;

        protected ResultsLeaderboard Leaderboard { get; private set; } = null!;

        protected VerticalScrollContainer VerticalScrollContent { get; private set; } = null!;

        [Resolved]
        private Player? player { get; set; }

        private bool skipExitTransition;

        private Drawable bottomPanel = null!;
        private FillFlowContainer buttons = null!;
        private readonly List<Drawable> wideButtons = new List<Drawable>();

        private Task lastFetchTask = Task.CompletedTask;

        /// <summary>
        /// Whether the user can retry the beatmap from the results screen.
        /// </summary>
        public bool AllowRetry { get; init; }

        /// <summary>
        /// Whether the user can watch the replay of the completed play from the results screen.
        /// </summary>
        public bool AllowWatchingReplay { get; init; } = true;

        /// <summary>
        /// Whether the provided score is for a local user's play.
        /// This will trigger elements like the user's ranking to display.
        /// </summary>
        public bool IsLocalPlay { get; init; }

        /// <summary>
        /// Whether the details of the score show right away, before the leaderboard has loaded, and the list only once the user goes back to it.
        /// </summary>
        public bool StartWithDetails { get; init; }

        private Sample? popInSample;

        [Cached]
        private OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        protected ResultsScreen(ScoreInfo? score)
        {
            Score = score;

            SelectedScore.Value = score;
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, OsuGame? game)
        {
            popInSample = audio.Samples.Get(@"UI/overlay-pop-in");

            InternalChild = new PopoverContainer
            {
                RelativeSizeAxes = Axes.Both,
                Child = new GridContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            MainContent = new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Children = new Drawable[]
                                {
                                    VerticalScrollContent = new VerticalScrollContainer
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        ScrollbarVisible = false,
                                    },
                                    Leaderboard = new ResultsLeaderboard
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        SelectedScore = { BindTarget = SelectedScore },
                                        ShowReplay = game == null ? null : score => game.PresentScore(score, ScorePresentType.Gameplay),
                                        DetailsBuildingUp = place => ApplyToBackground(b => (b as BackgroundScreenSky)?.Whirl(place, starShareOf(Score!.GetDisplayRank()))),
                                        DetailsDismissed = () => ApplyToBackground(b => (b as BackgroundScreenSky)?.StopWhirl()),
                                    },
                                }
                            },
                        },
                        new[]
                        {
                            bottomPanel = new Container
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                RelativeSizeAxes = Axes.X,
                                Height = TwoLayerButton.SIZE_EXTENDED.Y,
                                Alpha = 0,
                                Children = new Drawable[]
                                {
                                    new Box
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Colour = Color4Extensions.FromHex("#333")
                                    },
                                    buttons = new FillFlowContainer
                                    {
                                        Anchor = Anchor.Centre,
                                        Origin = Anchor.Centre,
                                        AutoSizeAxes = Axes.Both,
                                        Spacing = new Vector2(5),
                                        Direction = FillDirection.Horizontal
                                    },
                                }
                            }
                        }
                    },
                    RowDimensions = new[]
                    {
                        new Dimension(),
                        new Dimension(GridSizeMode.AutoSize)
                    }
                }
            };

            if (Score != null)
                Leaderboard.AddScores([Score]);

            bool allowHotkeyRetry = false;

            if (AllowWatchingReplay)
            {
                addWideButton(new ReplayDownloadButton(SelectedScore.Value)
                {
                    Score = { BindTarget = SelectedScore },
                });

                // for simplicity, only allow this when coming from a replay player where we know the replay is ready to be played.
                //
                // if we show it in all cases, consider the case where a user comes from song select and potentially has to download
                // the replay before it can be played back. it wouldn't flow well with the quick retry in such a case.
                allowHotkeyRetry = player is ReplayPlayer;
            }

            if (player != null && AllowRetry)
            {
                addWideButton(new RetryButton());
                allowHotkeyRetry = true;
            }

            if (allowHotkeyRetry)
            {
                AddInternal(new HotkeyRetryOverlay
                {
                    Action = () =>
                    {
                        if (!this.IsCurrentScreen()) return;

                        skipExitTransition = true;
                        player?.Restart(true);
                    },
                });
            }

            if (Score?.BeatmapInfo != null)
                buttons.Add(new CollectionButton(Score.BeatmapInfo));

            if (Score?.BeatmapInfo?.BeatmapSet != null && Score.BeatmapInfo.BeatmapSet.OnlineID > 0)
                buttons.Add(new FavouriteButton(Score.BeatmapInfo.BeatmapSet));
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (StartWithDetails && Score != null)
                Leaderboard.PresentDetails(Score);

            fetchScores(null);

            // A play is not held back for long by a slow connection. The others get around it when they arrive.
            if (Score != null)
                Scheduler.AddDelayed(presentLeaderboard, 5000);
        }

        protected override void Update()
        {
            base.Update();

            if (Leaderboard.IsScrolledToStart)
                fetchScores(-1);
            else if (Leaderboard.IsScrolledToEnd)
                fetchScores(1);

            // this is mostly for medal display.
            // we don't want the medal animation to trample on the results screen animation, so we (ab)use `OverlayActivationMode`
            // to give the results screen enough time to play the animation out before the medals can be shown.
            if (Score != null && !overlaysActivated && (!isAfterOwnPlay || Leaderboard.IsAtRest))
            {
                overlaysActivated = true;
                Scheduler.AddDelayed(() => OverlayActivationMode.Value = OverlayActivation.All, isAfterOwnPlay ? 500 : 0);
            }

            updateWideButtons();
        }

        private bool overlaysActivated;

        /// <summary>
        /// Whether the user has just made the score this is about, and has not only watched it.
        /// </summary>
        private bool isAfterOwnPlay => player != null && IsLocalPlay;

        /// <summary>
        /// Whether the details of the user's play take the place of the list once that has got to it.
        /// </summary>
        protected virtual bool ShowDetailsAfterPlay => true;

        /// <summary>
        /// How many of the stars get caught up in a play's details, from 0 for none to 1 for all.
        /// </summary>
        private static float starShareOf(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.XH:
                case ScoreRank.X:
                    return 0.6f;

                case ScoreRank.SH:
                case ScoreRank.S:
                    return 0.48f;

                case ScoreRank.A:
                    return 0.36f;

                case ScoreRank.B:
                    return 0.24f;

                case ScoreRank.C:
                    return 0.12f;

                case ScoreRank.D:
                    return 0.04f;

                default:
                    return 0;
            }
        }

        private const float wide_button_width = 300;

        private void addWideButton(Drawable button)
        {
            button.Width = wide_button_width;
            wideButtons.Add(button);
            buttons.Add(button);
        }

        /// <summary>
        /// The widest buttons get narrower where the row would reach under the back button or off the screen, as on a phone held upright.
        /// </summary>
        private void updateWideButtons()
        {
            if (wideButtons.Count == 0)
                return;

            float others = buttons.Spacing.X * (buttons.Count - 1);

            foreach (var button in buttons)
            {
                if (!wideButtons.Contains(button))
                    others += button.DrawWidth;
            }

            // The row is in the middle, so what the back button takes at one end is missing at the other too.
            float room = bottomPanel.DrawWidth - TwoLayerButton.SIZE_RETRACTED.X * 2 - others;
            float width = Math.Clamp(room / wideButtons.Count, 50, wide_button_width);

            foreach (var button in wideButtons)
                button.Width = width;
        }

        /// <summary>
        /// Fetches the next page of scores in the given direction.
        /// </summary>
        /// <param name="direction">The direction, or <c>null</c> to fetch any scores.</param>
        private void fetchScores(int? direction)
        {
            Debug.Assert(direction == null || direction == -1 || direction == 1);

            if (!lastFetchTask.IsCompleted)
                return;

            lastFetchTask = Task.Run(async () =>
            {
                ScoreInfo[] scores;

                switch (direction)
                {
                    default:
                        scores = await FetchScores().ConfigureAwait(false);
                        break;

                    case -1:
                    case 1:
                        scores = await FetchNextPage(direction.Value).ConfigureAwait(false);
                        break;
                }

                await addScores(scores).ConfigureAwait(false);
            });
        }

        /// <summary>
        /// Performs a fetch/refresh of scores to be displayed.
        /// </summary>
        protected virtual Task<ScoreInfo[]> FetchScores() => Task.FromResult<ScoreInfo[]>([]);

        /// <summary>
        /// Performs a fetch of the next page of scores. This is invoked every frame.
        /// </summary>
        /// <param name="direction">The fetch direction. -1 to fetch scores greater than the current start of the list, and 1 to fetch scores lower than the current end of the list.</param>
        protected virtual Task<ScoreInfo[]> FetchNextPage(int direction) => Task.FromResult<ScoreInfo[]>([]);

        private Task addScores(ScoreInfo[] scores)
        {
            var tcs = new TaskCompletionSource();

            Schedule(() =>
            {
                Leaderboard.AddScores(scores);

                // allow a frame for scroll container to adjust its dimensions with the added scores before fetching again.
                Schedule(tcs.SetResult);

                if (Leaderboard.IsEmpty)
                {
                    // This can happen if for example a beatmap that is part of a playlist hasn't been played yet.
                    VerticalScrollContent.Add(new MessagePlaceholder(LeaderboardStrings.NoRecordsYet));
                }

                OnScoresAdded(scores);
                presentLeaderboard();
            });

            return tcs.Task;
        }

        /// <summary>
        /// After the user's own play, the list goes down to it from the top. Any other time, it starts there.
        /// </summary>
        private void presentLeaderboard() => Leaderboard.Present(SelectedScore.Value, isAfterOwnPlay, isAfterOwnPlay && ShowDetailsAfterPlay);

        /// <summary>
        /// Invoked after online scores are fetched and added to the list.
        /// </summary>
        /// <param name="scores">The scores that were added.</param>
        protected virtual void OnScoresAdded(ScoreInfo[] scores)
        {
        }

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);

            bottomPanel.FadeTo(1, 250);

            popInSample?.Play();
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (base.OnExiting(e))
                return true;

            // This is a stop-gap safety against components holding references to gameplay after exiting the gameplay flow.
            // Right now, HitEvents are only used up to the results screen. If this changes in the future we need to remove
            // HitObject references from HitEvent.
            Score?.HitEvents.Clear();

            if (!skipExitTransition)
                this.FadeOut(100);

            return false;
        }

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Repeat)
                return false;

            switch (e.Action)
            {
                case GlobalAction.QuickExit:
                    if (this.IsCurrentScreen())
                    {
                        this.Exit();
                        return true;
                    }

                    break;

                case GlobalAction.Select:
                    if (SelectedScore.Value != null)
                        Leaderboard.ToggleDetails(SelectedScore.Value);

                    return true;
            }

            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        protected partial class VerticalScrollContainer : OsuScrollContainer
        {
            protected override Container<Drawable> Content => content;

            private readonly Container content;

            protected override bool OnScroll(ScrollEvent e) => !e.ControlPressed && !e.AltPressed && !e.ShiftPressed && !e.SuperPressed;

            public VerticalScrollContainer()
            {
                Masking = false;

                base.Content.Add(content = new Container { RelativeSizeAxes = Axes.X });
            }

            protected override void Update()
            {
                base.Update();
                content.Height = Math.Max(screen_height, DrawHeight);
            }
        }
    }
}
