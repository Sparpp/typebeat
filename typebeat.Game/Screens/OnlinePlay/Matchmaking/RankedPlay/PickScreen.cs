// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Threading;
using typebeat.Game.Audio;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Online.RankedPlay;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Card;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Components;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Hand;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public partial class PickScreen : RankedPlaySubScreen
    {
        // When the 'time running out' warning sample starts to play (in remaining seconds)
        private const int warning_time_threshold = 11;

        // Long enough to see whose turn it is.
        private const double own_maps_delay = 2000;

        /// <summary>
        /// Opens the local user's own maps, to pick one of them in place of a card.
        /// </summary>
        public Action<RankedPlayStageDisplay>? ChooseSong { get; init; }

        public CardFlow CenterRow { get; private set; } = null!;

        public override bool ShowStageOverlay => true;

        public override LocalisableString StageHeading => RankedPlayStrings.PickPhase;

        private PlayerHandOfCards playerHand = null!;
        private OpponentHandOfCards opponentHand = null!;

        [Resolved]
        private RankedPlayMatchInfo matchInfo { get; set; } = null!;

        private ShearedButton? chooseButton;
        private ScheduledDelegate? ownMapsOpening;

        private Sample? cardAddSample;

        private const int card_play_samples = 2;
        private Sample?[]? cardPlaySamples;

        private Sample? timeRunningOutSample;
        private SampleChannel? timeRunningOutSampleChannel;

        private Sample? finalCountdownSample;
        private double? lastFinalCountdownSamplePlayback;

        private Sample? timeUpSample;
        private bool finalBuzzerPlayed;

        private DateTimeOffset stageEndTime;
        private TimeSpan stageDuration;

        /// <summary>
        /// Whether the local user has played a card themselves.
        /// </summary>
        private bool hasPlayedCard;

        /// <summary>
        /// The card the local user has voted for in 2v2.
        /// </summary>
        private RankedPlayCardItem? vote;

        public PickScreen()
        {
            StageCaption = RankedPlayStrings.YourTurn;
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            Children =
            [
                CenterRow = new CardFlow
                {
                    RelativeSizeAxes = Axes.Both,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                },
            ];

            CenterColumn.Children =
            [
                opponentHand = new OpponentHandOfCards
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    RelativeSizeAxes = Axes.Both,
                    Height = 0.5f,
                    Y = -100,
                },
                playerHand = new PlayerHandOfCards
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.BottomCentre,
                    RelativeSizeAxes = Axes.Both,
                    Height = 0.5f,
                    SelectionMode = HandSelectionMode.Single,
                    PlayCardAction = onPlayButtonClicked,
                    PlayCardText = matchInfo.IsTeammatePresent ? RankedPlayStrings.Vote : RankedPlayStrings.PlayCard,
                },
                new HandReplayRecorder(playerHand),
                ..matchInfo.OpponentIds.Select(id => new HandReplayPlayer(id, opponentHand)),
            ];

            if (ChooseSong != null)
            {
                StageCaption = RankedPlayStrings.YourTurnToPickASong;
                Add(chooseButton = new ShearedButton
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Width = 200,
                    Text = RankedPlayStrings.ChooseASong,
                    Action = openOwnMaps,
                    DarkerColour = ColourScheme.PrimaryDarker,
                    LighterColour = ColourScheme.Primary,
                });
            }

            if (matchInfo.Teammate != null)
            {
                StageCaption = RankedPlayStrings.YourTeamsTurn;
                Add(new TeamVoteDisplay(playerHand, RankedPlayStage.CardPlay));

                vote = matchInfo.RoomState.Votes.GetValueOrDefault(matchInfo.LocalUserId)?.SingleOrDefault();
                playerHand.SelectionChanged += updateVoteButton;
            }

            cardAddSample = audio.Samples.Get(@"Multiplayer/Matchmaking/Ranked/card-add-1");

            cardPlaySamples = new Sample?[card_play_samples];
            for (int i = 0; i < card_play_samples; i++)
                cardPlaySamples[i] = audio.Samples.Get($@"Multiplayer/Matchmaking/Ranked/card-play-{1 + i}");

            timeRunningOutSample = audio.Samples.Get(@"Multiplayer/Matchmaking/Ranked/time-running-out");
            finalCountdownSample = audio.Samples.Get(@"Multiplayer/Matchmaking/Ranked/time-running-out-final");
            timeUpSample = audio.Samples.Get(@"Multiplayer/Matchmaking/Ranked/time-up");
        }

        private void openOwnMaps()
        {
            ownMapsOpening?.Cancel();
            ChooseSong?.Invoke(StageDisplay);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            matchInfo.CardPlayed += cardPlayed;

            if (ChooseSong != null)
                ownMapsOpening = Scheduler.AddDelayed(openOwnMaps, own_maps_delay);

            Client.CountdownStarted += onCountdownStarted;
            Client.CountdownStopped += onCountdownStopped;

            if (Client.Room != null)
            {
                foreach (var countdown in Client.Room.ActiveCountdowns)
                    onCountdownStarted(countdown);
            }
        }

        private bool warningSamplesEnabled
            => matchInfo.Stage.Value == RankedPlayStage.CardPlay
               && stageDuration > TimeSpan.FromSeconds(warning_time_threshold)
               && !hasPlayedCard;

        private bool shouldPlayWarningSample
            => warningSamplesEnabled
               && stageEndTime - DateTimeOffset.Now > TimeSpan.FromSeconds(0)
               && stageEndTime - DateTimeOffset.Now <= TimeSpan.FromSeconds(warning_time_threshold);

        private bool shouldPlayFinalWarningSamples
            => warningSamplesEnabled
               && stageEndTime - DateTimeOffset.Now > TimeSpan.FromSeconds(0)
               && stageEndTime - DateTimeOffset.Now < TimeSpan.FromSeconds(4);

        private bool shouldPlayFinalBuzzer
            => warningSamplesEnabled
               && !finalBuzzerPlayed
               && stageEndTime - DateTimeOffset.Now <= TimeSpan.FromSeconds(0);

        protected override void Update()
        {
            base.Update();

            if (shouldPlayFinalWarningSamples && (lastFinalCountdownSamplePlayback == null || Time.Current - lastFinalCountdownSamplePlayback > 1000))
            {
                finalCountdownSample?.Play();
                lastFinalCountdownSamplePlayback = Time.Current;
            }

            if (shouldPlayFinalBuzzer)
            {
                timeUpSample?.Play();
                finalBuzzerPlayed = true;
            }

            if (shouldPlayWarningSample)
            {
                timeRunningOutSampleChannel ??= timeRunningOutSample?.GetChannel();

                if (timeRunningOutSampleChannel == null || timeRunningOutSampleChannel.Playing)
                    return;

                timeRunningOutSampleChannel.ManualFree = true;
                timeRunningOutSampleChannel.Looping = true;
                timeRunningOutSampleChannel.Play();
            }
            else
                timeRunningOutSampleChannel?.Stop();
        }

        public override void OnEntering(RankedPlaySubScreen? previous)
        {
            base.OnEntering(previous);

            const double stagger = 50;
            double delay = 0;

            foreach (var item in matchInfo.PlayerCards)
            {
                double currentDelay = delay;

                if ((previous as DiscardScreen)?.CenterRow.RemoveCard(item, out var card, out var drawQuad) == true)
                {
                    playerHand.AddCard(card, c =>
                    {
                        c.MatchScreenSpaceDrawQuad(drawQuad, playerHand);
                        c.DelayMovementOnEntering(currentDelay);
                    });
                }
                else
                {
                    playerHand.AddCard(item, c =>
                    {
                        c.Position = playerHand.BottomCardInsertPosition;
                        c.DelayMovementOnEntering(currentDelay);
                    });
                    Scheduler.AddDelayed(() =>
                    {
                        SamplePlaybackHelper.PlayWithRandomPitch(cardAddSample);
                    }, delay);
                }

                delay += stagger;
            }

            delay = 0;

            foreach (var item in matchInfo.OpponentCards)
            {
                double currentDelay = delay;

                opponentHand.AddCard(item, c =>
                {
                    c.Position = ToSpaceOfOtherDrawable(new Vector2(DrawWidth / 2, 0), playerHand);
                    c.DelayMovementOnEntering(currentDelay);
                });

                delay += 50;
            }
        }

        private void onCountdownStarted(MultiplayerCountdown countdown) => Scheduler.Add(() =>
        {
            if (countdown is not RankedPlayStageCountdown)
                return;

            stageEndTime = DateTimeOffset.Now + countdown.TimeRemaining;
            stageDuration = countdown.TimeRemaining;
            finalBuzzerPlayed = false;
        });

        private void onCountdownStopped(MultiplayerCountdown countdown) => Scheduler.Add(() =>
        {
            if (countdown is not RankedPlayStageCountdown)
                return;

            stageEndTime = DateTimeOffset.Now;
            stageDuration = TimeSpan.Zero;
        });

        private void onPlayButtonClicked()
        {
            var selection = playerHand.Selection.SingleOrDefault();

            if (selection != null)
            {
                hasPlayedCard = true;
                vote = selection.Card;

                // The vote can be changed until the teammate's is in, which then decides.
                if (!matchInfo.IsTeammatePresent || matchInfo.RoomState.Votes.ContainsKey(matchInfo.Teammate!.Id))
                    playerHand.SelectionMode = HandSelectionMode.Disabled;

                Client.PlayCard(selection.Card).FireAndForget();
            }

            playerHand.PlayCardAction = null;
        }

        private void updateVoteButton() => playerHand.PlayCardAction = playerHand.Selection.SingleOrDefault()?.Card.Equals(vote) == true ? null : onPlayButtonClicked;

        private void cardPlayed(RankedPlayCardWithPlaylistItem item)
        {
            chooseButton?.Hide();

            RankedPlayCard? card;

            if (playerHand.RemoveCard(item, out card, out var drawQuad))
            {
                card.MatchScreenSpaceDrawQuad(drawQuad, CenterRow);
            }
            else
            {
                if (!matchInfo.RoomState.OwnMaps)
                    Logger.Log($"Played card {item.Card.ID} was not present in hand.", level: LogLevel.Error);

                card = new RankedPlayCard(item)
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                };
            }

            CenterRow.Add(card);

            card
                .MoveTo(new Vector2(0), 600, Easing.OutExpo)
                .ScaleTo(CENTERED_CARD_SCALE, 600, Easing.OutExpo)
                .RotateTo(0, 400, Easing.OutExpo);

            SamplePlaybackHelper.PlayWithRandomPitch(cardPlaySamples);

            opponentHand.Contract();
            playerHand.Contract();

            playerHand.SelectionMode = HandSelectionMode.Disabled;
        }

        protected override void Dispose(bool isDisposing)
        {
            timeRunningOutSampleChannel?.Stop();
            timeRunningOutSampleChannel?.Dispose();

            matchInfo.CardPlayed -= cardPlayed;

            if (Client.IsNotNull())
            {
                Client.CountdownStarted -= onCountdownStarted;
                Client.CountdownStopped -= onCountdownStopped;
            }

            base.Dispose(isDisposing);
        }
    }
}
