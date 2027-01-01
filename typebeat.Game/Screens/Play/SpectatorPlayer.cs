// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.Replays.Types;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.Danmu;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Ranking;

namespace typebeat.Game.Screens.Play
{
    public abstract partial class SpectatorPlayer : Player
    {
        [Resolved]
        protected SpectatorClient SpectatorClient { get; private set; } = null!;

        private readonly Score score;

        protected override DanmuMode DanmuMode => DanmuMode.Watch;

        protected override long? DanmuWatchedUser => score.ScoreInfo.User?.OnlineID;

        /// <summary>
        /// The watched session's frames as the spectator client logs them (see
        /// <see cref="Spectate.SpectatorGameplayState.Frames"/>), which playback takes in order.
        /// </summary>
        private readonly IReadOnlyList<LegacyReplayFrame> sessionFrames;

        /// <summary>
        /// The watched session's frame log, which the results screen follows the user's next play from.
        /// </summary>
        protected IReadOnlyList<LegacyReplayFrame> SessionFrames => sessionFrames;

        /// <summary>
        /// How many of <see cref="sessionFrames"/> playback has taken.
        /// </summary>
        private int framesTaken;

        public bool ShowSettingsOverlay { get; init; } = true;

        /// <summary>
        /// The id the server stored the watched play under, once it says so
        /// (<see cref="SpectatorClient.OnUserScoreProcessed"/>), which the results screen presents
        /// the replayed score as.
        /// </summary>
        private long? storedScoreId;

        protected SpectatorPlayer(Score score, IReadOnlyList<LegacyReplayFrame> sessionFrames, PlayerConfiguration? configuration = null)
            : base(configuration)
        {
            this.score = score;
            this.sessionFrames = sessionFrames;
        }

        /// <summary>
        /// Whether the watched session is still the user's latest. The watcher plays from the song's
        /// start, behind the stream, so the user may well have begun their next play while this one is
        /// still being watched; what arrives from then on (frames, the stored score) is that play's.
        /// </summary>
        protected bool IsLatestSession => ReferenceEquals(SpectatorClient.GetReceivedFrames(score.ScoreInfo.User.OnlineID), sessionFrames);

        [BackgroundDependencyLoader]
        private void load()
        {
            // From load rather than from the start of playback: the player's submission is stored when
            // their play ends, which is usually well before a watcher, who plays from the song's start
            // and behind the stream, gets there. Only while this session is the user's latest, though:
            // their next play's is stored long before a watcher who is far enough behind finishes this
            // one.
            SpectatorClient.OnUserScoreProcessed += userScoreProcessed;

            if (ShowSettingsOverlay && GameplayClockContainer != null)
            {
                var replayOverlay = new ReplayOverlay();
                GameplayClockContainer.Add(replayOverlay);

                // TODO: This should be customised for `MultiplayerSpectatorPlayer` to be static and only show the player name.
                // Or maybe we should completely redesign this to show the user avatar and other things if that happens.
                OsuTextFlowContainer message = new OsuTextFlowContainer(cp => cp.Font = OsuFont.Style.Body) { AutoSizeAxes = Axes.Both };
                message.AddText("Watching ");
                message.AddText(Score.ScoreInfo.User.Username, s => s.Font = s.Font.With(weight: FontWeight.SemiBold));
                message.AddText(" play ");
                message.AddText(Beatmap.Value.BeatmapInfo.GetDisplayTitleRomanisable(), s => s.Font = s.Font.With(weight: FontWeight.SemiBold));

                replayOverlay.SetMessage(new ScrollingMessage(message)
                {
                    Y = 96,
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                });
            }
        }

        /// <summary>
        /// type!beat watches a play FROM ITS FIRST FRAME, where upstream starts gameplay at the newest
        /// frame to arrive and drops everything before it. The typing engine judges each keystroke
        /// against the state every earlier keystroke left (the caret, the open line, the run's combo
        /// claims), and the session's opening CONFIG frames select the rules it judges under, so a
        /// stream picked up part-way cannot be judged at all. The whole session so far (the backlog
        /// the server sends a late watcher, and whatever arrived while this player loaded) is taken
        /// from the client's log here, and every later bundle follows it; both on the update thread,
        /// before the clock starts, so nothing falls between them. Waiting for a frame that has not
        /// arrived yet PAUSES playback (the replay handler holds the clock at the newest frame while
        /// <see cref="Replays.Replay.HasReceivedAllFrames"/> is false), which is what keeps a slow
        /// stream from being judged as missed keystrokes.
        /// </summary>
        protected override void LoadComplete()
        {
            base.LoadComplete();

            DrawableRuleset.FrameStableClock.WaitingOnFrames.BindValueChanged(waiting =>
            {
                if (GameplayClockContainer is MasterGameplayClockContainer master)
                {
                    if (master.UserPlaybackRate.Value > 1 && waiting.NewValue)
                        master.UserPlaybackRate.Value = 1;
                }
            }, true);

            if (LoadedBeatmapSuccessfully)
            {
                takeNewFrames();
                SpectatorClient.OnNewFrames += userSentFrames;
            }
        }

        private void userScoreProcessed(int userId, long scoreId)
        {
            if (userId == score.ScoreInfo.User.OnlineID && IsLatestSession)
                storedScoreId = scoreId;
        }

        private void userSentFrames(int userId, FrameDataBundle bundle)
        {
            if (userId != score.ScoreInfo.User.OnlineID)
                return;

            if (!LoadedBeatmapSuccessfully)
                return;

            if (!this.IsCurrentScreen())
                return;

            // Taken from the session's own log rather than from the bundle: a bundle of the user's NEXT
            // session goes to that session's log, so the play being watched never takes its frames.
            takeNewFrames();
        }

        private void takeNewFrames()
        {
            bool wasEmpty = score.Replay.Frames.Count == 0;

            for (; framesTaken < sessionFrames.Count; framesTaken++)
            {
                var frame = sessionFrames[framesTaken];

                IConvertibleReplayFrame convertibleFrame = GameplayState.Ruleset.CreateConvertibleReplayFrame()!;
                convertibleFrame.FromLegacy(frame, GameplayState.Beatmap);

                var convertedFrame = (ReplayFrame)convertibleFrame;
                convertedFrame.Time = frame.Time;
                convertedFrame.Header = frame.Header;

                insertInTimeOrder(score.Replay.Frames, convertedFrame);
            }

            // The replay was attached empty (PrepareReplay runs before any frame can be taken), so the
            // ruleset has had nothing to read the session's header frames from at attach time (type!beat
            // reads its Japanese scoring and the Conductor's wall-stamp axis there). Attach it again now
            // that they are here. Nothing has played yet: on an empty replay that is still arriving the
            // replay handler gives the frame-stable clock no time at all, so no child of it, the
            // ruleset's replay feed included, has been updated before this.
            if (wasEmpty && score.Replay.Frames.Count > 0)
                DrawableRuleset?.SetReplayScore(score);
        }

        /// <summary>
        /// Add <paramref name="frame"/> after every frame not later than it, which is where a stable
        /// sort of the whole stream puts it, so a stream that grows by appending ends up in exactly the
        /// order playback of the complete replay sorts it into (see
        /// <c>FramedReplayInputHandler</c>, which sorts once, when it is created).
        /// </summary>
        private static void insertInTimeOrder(List<ReplayFrame> frames, ReplayFrame frame)
        {
            int index = frames.Count;

            while (index > 0 && frames[index - 1].Time > frame.Time)
                index--;

            frames.Insert(index, frame);
        }

        protected override Score CreateScore(IBeatmap beatmap) => score;

        protected override ResultsScreen CreateResults(ScoreInfo score)
        {
            // Presented as the stored score, so the results screen's leaderboard places it where the
            // server did instead of listing the same play twice.
            if (storedScoreId is long id)
                score.OnlineID = id;

            return new SpectatorResultsScreen(score, sessionFrames);
        }

        protected override void PrepareReplay()
        {
            // Attached EMPTY, which holds the clock until the first frames are taken (LoadComplete).
            // The score is the spectator screen's and is handed to a new player each time the user
            // presses watch again, so whatever an earlier player was given is dropped here.
            score.Replay.Frames.Clear();
            framesTaken = 0;
            DrawableRuleset?.SetReplayScore(score);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            SpectatorClient.OnNewFrames -= userSentFrames;
            SpectatorClient.OnUserScoreProcessed -= userScoreProcessed;

            return base.OnExiting(e);
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (SpectatorClient.IsNotNull())
            {
                SpectatorClient.OnNewFrames -= userSentFrames;
                SpectatorClient.OnUserScoreProcessed -= userScoreProcessed;
            }
        }
    }
}
