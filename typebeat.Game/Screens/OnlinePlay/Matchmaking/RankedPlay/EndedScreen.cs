// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Audio;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Components;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public partial class EndedScreen : RankedPlaySubScreen
    {
        public Action? QuitRequested { get; init; }

        /// <summary>
        /// Invoked by "Play again" after a match from the queue. In a room made by invite the button starts a rematch instead.
        /// </summary>
        public Action? QueueAgainRequested { get; init; }

        public override LocalisableString StageHeading => RankedPlayStrings.Results;

        [Resolved]
        private RankedPlayMatchInfo matchInfo { get; set; } = null!;

        [Resolved]
        private BackgroundMusicManager backgroundMusic { get; set; } = null!;

        private OsuSpriteText titleText = null!;
        private Drawable titleSeparator = null!;
        private FillFlowContainer<PlayerRecord> records = null!;

        private DrawableSample winSample = null!;
        private DrawableSample loseSample = null!;

        private ShearedButton quitButton = null!;
        private ShearedButton playAgainButton = null!;

        [BackgroundDependencyLoader]
        private void load(OsuColour colours, AudioManager audio)
        {
            CenterColumn.Child = new FillFlowContainer
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(20),
                Children = new[]
                {
                    titleText = new OsuSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Font = OsuFont.Torus.With(size: 100, weight: FontWeight.SemiBold),
                        UseFullGlyphHeight = false,
                        Colour = colours.Green1,
                    },
                    titleSeparator = new Box
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        RelativeSizeAxes = Axes.X,
                        Height = 2,
                        Colour = colours.Green1
                    },
                    records = new FillFlowContainer<PlayerRecord>
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Width = 500,
                        // Known before the records are, so that nothing moves once they arrive.
                        Height = (matchInfo.PlayerIds.Length + matchInfo.OpponentIds.Length) * (PlayerRecord.HEIGHT + 2),
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(2),
                    },
                    new FillFlowContainer
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Children = new Drawable[]
                        {
                            quitButton = new ShearedButton
                            {
                                Width = 100,
                                Text = RankedPlayStrings.Quit,
                                Action = () => QuitRequested?.Invoke(),
                                DarkerColour = colours.Red3,
                                LighterColour = colours.Red4,
                            },
                            playAgainButton = new ShearedButton
                            {
                                Width = 200,
                                Text = RankedPlayStrings.PlayAgain,
                                Action = playAgain,
                                DarkerColour = colours.Green3,
                                LighterColour = colours.Green4,
                            },
                        }
                    }
                }
            };

            AddRangeInternal(new[]
            {
                winSample = new DrawableSample(audio.Samples.Get(@"Multiplayer/Matchmaking/Ranked/win")),
                loseSample = new DrawableSample(audio.Samples.Get(@"Multiplayer/Matchmaking/Ranked/lose"))
            });

            if (matchInfo.RoomState.WinningUserId == null)
            {
                titleText.Text = RankedPlayStrings.Draw;
                titleText.Colour = titleSeparator.Colour = colours.Orange1;
            }
            else if (matchInfo.PlayerWon)
            {
                titleText.Text = RankedPlayStrings.Victory;
                titleText.Colour = titleSeparator.Colour = colours.Green1;
            }
            else
            {
                titleText.Text = RankedPlayStrings.Defeat;
                titleText.Colour = titleSeparator.Colour = colours.Red1;
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Client.RoomUpdated += updatePlayAgain;
            updatePlayAgain();

            showRecords().FireAndForget();
        }

        private async Task showRecords()
        {
            double enteredAt = Time.Current;
            int side = matchInfo.PlayerIds.Length;
            bool?[] results = matchInfo.PlayerIds.Concat(matchInfo.OpponentIds).Select(getResult).ToArray();

            var users = await matchInfo.GetUsersWithRecords().ConfigureAwait(false);

            Schedule(() =>
            {
                records.ChildrenEnumerable = users.Select((u, i) => new PlayerRecord(u, i < side ? RankedPlayColourScheme.BLUE : RankedPlayColourScheme.RED, results[i]));

                foreach (var record in records)
                    Scheduler.AddDelayed(record.CountResult, Math.Max(1000, enteredAt + 2000 - Time.Current));
            });
        }

        /// <summary>
        /// Whether a player won or lost this match, null if it doesn't count for them.
        /// </summary>
        private bool? getResult(int userId)
        {
            if (isInviteRoom)
                return null;

            if (matchInfo.RoomState.DisconnectedUsers.Contains(userId))
                return false;

            return matchInfo.RoomState.WinningUserId is int winner ? matchInfo.RoomState.GetSide(userId) == winner : null;
        }

        /// <summary>
        /// Whether the room was made by a player, rather than by the queue.
        /// </summary>
        private bool isInviteRoom => Client.Room?.Host != null && Client.Room.Users.Contains(Client.Room.Host);

        private void updatePlayAgain()
        {
            if (Client.Room == null)
                return;

            if (!isInviteRoom)
            {
                playAgainButton.Text = RankedPlayStrings.PlayAgain;
                playAgainButton.Enabled.Value = QueueAgainRequested != null;
                return;
            }

            playAgainButton.Text = Client.IsHost ? RankedPlayStrings.PlayAgain : RankedPlayStrings.WaitingForHost;
            playAgainButton.Enabled.Value = Client.IsHost
                                            && Client.Room.Users.Count >= Client.Room.Settings.MaxParticipants;
        }

        private void playAgain()
        {
            if (isInviteRoom)
                Client.StartMatch().FireAndForget();
            else
                QueueAgainRequested?.Invoke();
        }

        protected override void Dispose(bool isDisposing)
        {
            if (Client.IsNotNull())
                Client.RoomUpdated -= updatePlayAgain;

            base.Dispose(isDisposing);
        }

        public override void OnEntering(RankedPlaySubScreen? previous)
        {
            base.OnEntering(previous);

            backgroundMusic.Mute();
            Scheduler.AddDelayed(() =>
            {
                backgroundMusic.Duck();
                backgroundMusic.Unmute(5000);
            }, 9000);

            Drawable[] pieces =
            [
                titleText,
                titleSeparator,
                records,
                playAgainButton,
                quitButton,
            ];

            // Nothing can start another match for a pair from the queue.
            if (!isInviteRoom && QueueAgainRequested == null)
                playAgainButton.Expire();

            foreach (var p in pieces)
                p.Hide();

            // schedule required due to FinishTransforms call in ShearedButton.
            ScheduleAfterChildren(() =>
            {
                bool localUserWon = matchInfo.PlayerWon;

                const double bpm = 60000 / 142.0;

                if (localUserWon)
                {
                    winSample.Play();

                    using (BeginDelayedSequence(400))
                    {
                        pieces[0].FadeIn();
                        pieces[1].FadeIn();

                        using (BeginDelayedSequence(bpm * 1))
                            pieces[2].FadeIn();

                        using (BeginDelayedSequence(bpm * 2))
                        {
                            pieces[3].FadeIn();
                            pieces[4].FadeIn();
                        }
                    }
                }
                else
                {
                    loseSample.Play();

                    using (BeginDelayedSequence(400))
                    {
                        using (BeginDelayedSequence(bpm * 0))
                            pieces[0].FadeIn();
                        using (BeginDelayedSequence(bpm * 0.5))
                            pieces[1].FadeIn();
                        using (BeginDelayedSequence(bpm * 1))
                            pieces[2].FadeIn();

                        using (BeginDelayedSequence(bpm * 2))
                        {
                            pieces[3].FadeIn();
                            pieces[4].FadeIn();
                        }
                    }
                }
            });
        }
    }
}
