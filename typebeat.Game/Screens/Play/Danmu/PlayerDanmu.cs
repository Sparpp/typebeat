// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Logging;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.UI;
using osuTK;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// The danmu of one play: the difficulty's danmu flying over the play, and the box. In a solo or room play the player
    /// writes in the box (<see cref="DanmuMode.Write"/>); in a replay or while spectating the box shows what the player typed
    /// into it (<see cref="DanmuMode.Watch"/>), and a danmu they sent flies when they sent it.
    /// </summary>
    public partial class PlayerDanmu : CompositeDrawable, IKeyBindingHandler<GlobalAction>
    {
        /// <summary>
        /// The top of the band danmu fly in: below the top row of the HUD (the score and health at the left, the accuracy at the
        /// right, the pace counters between) and below the replay ticker of a replay or a spectated play.
        /// </summary>
        public const float BAND_TOP = 125;

        /// <summary>How far above the bottom of the screen the box sits, clear of the song's progress bar.</summary>
        public const float BOX_BOTTOM = 80;

        /// <summary>How long after sending the danmu's state is read, to hear whether the check refused it.</summary>
        public const double STATE_CHECK_DELAY = 3000;

        private readonly DanmuMode mode;
        private readonly DrawableRuleset drawableRuleset;
        private readonly IDanmuGameplay gameplay;
        private readonly Func<long?> scoreToken;
        private readonly long? excludeUser;

        /// <summary>Whether the HUD is shown; danmu hide with it.</summary>
        public readonly BindableBool HudShown = new BindableBool(true);

        public DanmuLayer Layer { get; }

        public DanmuBox Box { get; }

        public DanmuAnswer Answer { get; }

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private GameplayState gameplayState { get; set; } = null!;

        [Resolved]
        private ScoreProcessor? scoreProcessor { get; set; }

        [Resolved]
        private HealthProcessor? healthProcessor { get; set; }

        [Resolved]
        private LyricFontManager? fontManager { get; set; }

        private readonly Bindable<bool> showDanmu = new Bindable<bool>(true);

        private long beatmapId => gameplayState.Beatmap.BeatmapInfo.OnlineID;

        /// <param name="mode">What the player does with danmu in this play.</param>
        /// <param name="drawableRuleset">The play's ruleset, which has to offer <see cref="IDanmuGameplay"/>.</param>
        /// <param name="scoreToken">The play's score token, once it has one (a danmu is sent with it).</param>
        /// <param name="excludeUser">The player whose replay this is: their saved danmu is left out, the replayed one flies.</param>
        public PlayerDanmu(DanmuMode mode, DrawableRuleset drawableRuleset, Func<long?>? scoreToken = null, long? excludeUser = null)
        {
            this.mode = mode;
            this.drawableRuleset = drawableRuleset;
            gameplay = (IDanmuGameplay)drawableRuleset;
            this.scoreToken = scoreToken ?? (() => null);
            this.excludeUser = excludeUser;

            RelativeSizeAxes = Axes.Both;

            InternalChildren = new Drawable[]
            {
                Layer = new DanmuLayer
                {
                    TimeSource = () => drawableRuleset.FrameStableClock.CurrentTime,
                    Rate = () => drawableRuleset.FrameStableClock.GetTrueGameplayRate(),
                },
                Box = new DanmuBox
                {
                    Y = -BOX_BOTTOM,
                    Alpha = 0,
                    ReadOnly = mode != DanmuMode.Write,
                },
                Answer = new DanmuAnswer { Y = -BOX_BOTTOM },
            };
        }

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            config.BindWith(OsuSetting.ShowDanmu, showDanmu);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            showDanmu.BindValueChanged(_ => updateVisibility());
            HudShown.BindValueChanged(_ => updateVisibility(), true);

            Box.Current.BindValueChanged(text => textChanged(text.OldValue, text.NewValue));
            Box.OnCommit += (_, _) => send();
            Box.Abandoned += () => close(DanmuFrameKind.Cancel);

            drawableRuleset.IsPaused.BindValueChanged(paused =>
            {
                if (paused.NewValue)
                    close(DanmuFrameKind.Cancel);
            });

            fetch();
        }

        private void updateVisibility()
        {
            Layer.Alpha = showDanmu.Value && HudShown.Value ? 1 : 0;

            if (mode == DanmuMode.Watch)
                Box.Alpha = showDanmu.Value && tape.IsOpen ? 1 : 0;
        }

        #region Fetching

        private bool signedIn => api.IsLoggedIn && api.LocalUser.Value.OnlineID > 1;

        private void fetch()
        {
            if (!signedIn || beatmapId <= 0)
                return;

            var request = new GetBeatmapDanmuRequest(beatmapId, mode == DanmuMode.Watch ? excludeUser : null);

            request.Success += list => Schedule(() =>
            {
                var danmu = list.Danmu.Select(d => ((double)d.Time, d.Text)).ToList();

                // The glyphs are looked for off the update thread, as the menu's lyrics do, so nothing stalls mid-song.
                Task.Run(() => fontManager?.EnsureCoverage(danmu.SelectMany(d => d.Text))).ContinueWith(_ => Schedule(() =>
                {
                    foreach (var (time, text) in danmu)
                        Layer.Add(time, text);
                }));
            });
            request.Failure += e => Logger.Log($"Could not fetch the danmu of beatmap {beatmapId}: {e.Message}");

            api.Queue(request);
        }

        #endregion

        protected override void Update()
        {
            base.Update();

            float? stackTop = gameplay.LyricStackTopScreenSpace;

            Layer.BandTop = BAND_TOP;
            Layer.BandBottom = stackTop is float top ? Layer.ToLocalSpace(new Vector2(0, top)).Y : BAND_TOP;

            if (mode == DanmuMode.Write)
            {
                if (writing && playHasEnded)
                    close(DanmuFrameKind.Cancel);
            }
            else
                playTape();
        }

        #region Writing

        private bool writing;

        /// <summary>The gameplay clock's time the box opened at, which is the danmu's time.</summary>
        private int openedAt;

        /// <summary>What the replay holds of the box's text.</summary>
        private string recorded = string.Empty;

        private bool playHasEnded => gameplayState.HasCompleted || scoreProcessor?.HasCompleted.Value == true || healthProcessor?.HasFailed == true;

        // Phones show danmu but do not post them, even with a keyboard plugged in.
        private bool canWrite => mode == DanmuMode.Write && !RuntimeInfo.IsMobile && signedIn && beatmapId > 0 && !drawableRuleset.HasReplayLoaded.Value
                                 && !drawableRuleset.IsPaused.Value && drawableRuleset.FrameStableClock.IsRunning && !playHasEnded;

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Action != GlobalAction.WriteDanmu || e.Repeat)
                return false;

            if (writing)
            {
                close(DanmuFrameKind.Cancel);
                return true;
            }

            if (!canWrite)
                return false;

            open();
            return true;
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        private void open()
        {
            writing = true;
            openedAt = (int)Math.Round(drawableRuleset.FrameStableClock.CurrentTime);
            recorded = string.Empty;

            // The play lets go of the keyboard first, so the box's text input is the only one there is.
            drawableRuleset.GameplayInputSuspended.Value = true;
            gameplay.RecordDanmuFrame(DanmuFrameKind.Open, 0);

            Answer.Dismiss();
            Box.Text = string.Empty;
            Box.Alpha = 1;
            GetContainingFocusManager()?.ChangeFocus(Box);
        }

        private void textChanged(string from, string to)
        {
            if (!writing || mode != DanmuMode.Write)
                return;

            foreach (var (kind, value) in DanmuTape.EditFrames(recorded, to))
                gameplay.RecordDanmuFrame(kind, value);

            recorded = to;
        }

        private void send()
        {
            if (!writing)
                return;

            // Sent as the server takes it: folded as chat folds a message.
            string text = DanmuText.Fold(Box.Text);

            if (!DanmuText.IsValid(text))
            {
                close(DanmuFrameKind.Cancel);
                return;
            }

            int time = openedAt;
            close(DanmuFrameKind.Send);
            post(time, text);
        }

        /// <summary>Shuts the box, recording how (<see cref="DanmuFrameKind.Send"/> or <see cref="DanmuFrameKind.Cancel"/>), and gives the play its keyboard back.</summary>
        private void close(DanmuFrameKind how)
        {
            if (!writing)
                return;

            writing = false;
            gameplay.RecordDanmuFrame(how, 0);

            // The box lets go of the keyboard before the play takes it back, so their text inputs never overlap.
            Box.Close();
            Box.Alpha = 0;
            Box.Text = string.Empty;
            recorded = string.Empty;

            drawableRuleset.GameplayInputSuspended.Value = false;

            if (waitingAnswer is string message)
            {
                waitingAnswer = null;
                tell(message);
            }
        }

        private void post(int time, string text)
        {
            if (scoreToken() is not long token)
            {
                Logger.Log("A danmu was not sent: the play has no score token.");
                return;
            }

            var request = new PostBeatmapDanmuRequest(beatmapId, time, text, token);

            request.Success += posted => Schedule(() =>
            {
                Layer.AddNow(posted.Text);

                if (posted.Erased > 0)
                    tell(DanmuStrings.ErasedOldest(posted.Erased).ToString());

                Scheduler.AddDelayed(() => checkState(posted.Id), STATE_CHECK_DELAY);
            });
            // A refusal from the server: silenced, no linked Discord account, too many posts.
            request.Failure += e =>
            {
                if (e is APIException refusal)
                    tell(refusal.Message);
                else
                    Logger.Log($"Could not send a danmu: {e.Message}");
            };

            api.Queue(request);
        }

        private void checkState(long id)
        {
            var request = new GetDanmuStateRequest(id);

            request.Success += state =>
            {
                if (state.State == APIDanmuState.REFUSED && !string.IsNullOrEmpty(state.Message))
                    tell(state.Message);
            };
            request.Failure += e => Logger.Log($"Could not read the state of danmu {id}: {e.Message}");

            api.Queue(request);
        }

        /// <summary>An answer that came while the next danmu was being written, told once the box is shut.</summary>
        private string? waitingAnswer;

        /// <summary>
        /// Tells the player what the server answered, where the box was: a notification is held back until the player stops
        /// typing. Once the play is over it is a notification, as chat tells one.
        /// </summary>
        private void tell(string message)
        {
            if (writing)
                waitingAnswer = message;
            else if (!IsDisposed && !playHasEnded)
                Answer.Show(message);
            else
                Logger.Log(message, level: LogLevel.Important);
        }

        protected override void Dispose(bool isDisposing)
        {
            if (writing)
            {
                writing = false;
                drawableRuleset.GameplayInputSuspended.Value = false;
            }

            base.Dispose(isDisposing);
        }

        #endregion

        #region Watching

        /// <summary>The box as the tape has it now.</summary>
        private readonly DanmuTape tape = new DanmuTape();

        /// <summary>A second reading of the tape, ahead of the clock, which finds every send as the frames arrive.</summary>
        private readonly DanmuTape sendReader = new DanmuTape();

        private IReadOnlyList<ReplayFrame>? tapeFrames;
        private int tapeIndex;
        private int sendIndex;
        private double tapeTime = double.NegativeInfinity;

        private void playTape()
        {
            var frames = drawableRuleset.ReplayScore?.Replay.Frames;

            if (frames == null)
                return;

            if (!ReferenceEquals(frames, tapeFrames))
            {
                tapeFrames = frames;
                tapeIndex = sendIndex = 0;
                tape.Reset();
                sendReader.Reset();
                tapeTime = double.NegativeInfinity;
            }

            // Sends, as soon as their frames are here: each flies from the time it was sent, wherever the clock is.
            for (; sendIndex < frames.Count; sendIndex++)
            {
                if (frames[sendIndex] is IDanmuReplayFrame { DanmuKind: DanmuFrameKind kind } frame && sendReader.Apply(kind, frame.DanmuValue, frame.Time) is string sent)
                    Layer.Add(frame.Time, sent);
            }

            double now = drawableRuleset.FrameStableClock.CurrentTime;

            if (now < tapeTime)
            {
                tapeIndex = 0;
                tape.Reset();
            }

            tapeTime = now;

            for (; tapeIndex < frames.Count && frames[tapeIndex].Time <= now; tapeIndex++)
            {
                if (frames[tapeIndex] is IDanmuReplayFrame { DanmuKind: DanmuFrameKind kind } frame)
                    tape.Apply(kind, frame.DanmuValue, frame.Time);
            }

            if (Box.Text != tape.Text)
                Box.Text = tape.Text;

            updateVisibility();
        }

        #endregion
    }

    /// <summary>What a player does with danmu in a play.</summary>
    public enum DanmuMode
    {
        /// <summary>No danmu at all (the editor's test play, the multi-spectator grid).</summary>
        None,

        /// <summary>A solo or room play: danmu fly, and the player may write one.</summary>
        Write,

        /// <summary>A replay or a spectated play: danmu fly, and the box shows what the player typed into it.</summary>
        Watch,
    }
}
