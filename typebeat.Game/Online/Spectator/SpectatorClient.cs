// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using JetBrains.Annotations;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.Replays.Types;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Online.Spectator
{
    public abstract partial class SpectatorClient : Component, ISpectatorClient
    {
        /// <summary>
        /// The maximum milliseconds between frame bundle sends.
        /// </summary>
        public const double TIME_BETWEEN_SENDS = 200;

        /// <summary>
        /// Whether the <see cref="SpectatorClient"/> is currently connected.
        /// This is NOT thread safe and usage should be scheduled.
        /// </summary>
        public abstract IBindable<bool> IsConnected { get; }

        /// <summary>
        /// The states of all users currently being watched by the local user.
        /// </summary>
        [UsedImplicitly] // Marked virtual due to mock use in testing
        public virtual IBindableDictionary<int, SpectatorState> WatchedUserStates => watchedUserStates;

        /// <summary>
        /// All users who are currently watching the local user.
        /// </summary>
        public IBindableList<SpectatorUser> WatchingUsers => watchingUsers;

        /// <summary>
        /// Whether the local user is playing.
        /// </summary>
        private bool isPlaying { get; set; }

        /// <summary>
        /// Whether the local user's play in progress is being streamed to watchers. This is NOT thread
        /// safe and should be read on the update thread.
        /// </summary>
        public bool IsStreaming => isPlaying && !streamInterrupted;

        /// <summary>
        /// Called whenever new frames arrive from the server.
        /// </summary>
        [UsedImplicitly] // Marked virtual due to mock use in testing
        public virtual event Action<int, FrameDataBundle>? OnNewFrames;

        /// <summary>
        /// Called whenever a user starts a play session, or immediately if the user is being watched and currently in a play session.
        /// </summary>
        public event Action<int, SpectatorState>? OnUserBeganPlaying;

        /// <summary>
        /// Called whenever a user finishes a play session.
        /// </summary>
        public event Action<int, SpectatorState>? OnUserFinishedPlaying;

        /// <summary>
        /// Called when this client's connection has come back, a user who was playing when it dropped is
        /// being watched again, and the server has sent nothing of that play: it ended while this client
        /// was away. <see cref="WatchedUserStates"/> still has the user as playing;
        /// <see cref="EndInterruptedSession"/> ends the play.
        /// </summary>
        /// <remarks>
        /// Not certain for a play whose player lost their connection too (they may be about to stream the
        /// rest of it as a new session, see <see cref="resumeStream"/>), so whether to end it is left to
        /// whoever is watching.
        /// </remarks>
        public event Action<int>? OnInterruptedSessionNotResent;

        /// <summary>
        /// Called whenever a user-submitted score has been fully processed.
        /// </summary>
        public event Action<int, long>? OnUserScoreProcessed;

        /// <summary>
        /// A dictionary containing all users currently being watched, with the number of watching components for each user.
        /// </summary>
        private readonly Dictionary<int, int> watchedUsersRefCounts = new Dictionary<int, int>();

        private readonly BindableDictionary<int, SpectatorState> watchedUserStates = new BindableDictionary<int, SpectatorState>();

        private readonly BindableList<SpectatorUser> watchingUsers = new BindableList<SpectatorUser>();
        private readonly SpectatorState currentState = new SpectatorState();

        private GameplayState? currentGameplayState;
        private IBeatmap? currentBeatmap;
        private Score? currentScore;
        private long? currentScoreToken;
        private ScoreProcessor? currentScoreProcessor;

        private readonly Queue<FrameDataBundle> pendingFrameBundles = new Queue<FrameDataBundle>();

        private readonly List<LegacyReplayFrame> pendingFrames = new List<LegacyReplayFrame>();

        /// <summary>
        /// The ruleset frame the newest entry of <see cref="pendingFrames"/> was converted from, which is
        /// what the redundancy collapse in <see cref="HandleFrame"/> compares against.
        /// </summary>
        private ReplayFrame? lastHandledFrame;

        /// <summary>
        /// Whether the play in progress is not being streamed right now, because the connection dropped
        /// under it, or was already away when it began, and no session has been begun for it on a new
        /// connection yet (see <see cref="interruptStream"/> and <see cref="resumeStream"/>). Cleared with
        /// the rest of the play's state.
        /// </summary>
        private bool streamInterrupted;

        /// <summary>
        /// Whether a session begun again for the play in progress (see <see cref="resumeStream"/>) has not
        /// been confirmed by the server yet.
        /// </summary>
        private bool resumingStream;

        /// <summary>
        /// Counts every interruption and every resumption, so the answer to a resumption that has been
        /// overtaken (the connection dropped again, or the play ended) is ignored.
        /// </summary>
        private int streamAttempt;

        /// <summary>
        /// Every frame received for each watched user since that user's latest play session began, in
        /// arrival order (see <see cref="GetReceivedFrames"/>).
        /// </summary>
        private readonly Dictionary<int, List<LegacyReplayFrame>> receivedFrames = new Dictionary<int, List<LegacyReplayFrame>>();

        /// <summary>
        /// Each watched user who was playing when this client's connection dropped: the state and the
        /// frame log of that session, which the server re-sends on the next connection if the session is
        /// still going (see <see cref="SessionResumption"/>).
        /// </summary>
        private readonly Dictionary<int, (SpectatorState State, List<LegacyReplayFrame> Log)> interruptedSessions = new Dictionary<int, (SpectatorState, List<LegacyReplayFrame>)>();

        /// <summary>
        /// Each watched user whose play session the server began sending again after a reconnect, and
        /// which is still being compared with the session they were playing before the drop.
        /// </summary>
        private readonly Dictionary<int, SessionResumption> resumptions = new Dictionary<int, SessionResumption>();

        /// <summary>
        /// Counts the times the connection dropped, so the answer to a watch asked for on an earlier
        /// connection is ignored.
        /// </summary>
        private int connectionDrops;

        /// <summary>
        /// How long after the server has answered a watch, in milliseconds, a session it did not send again
        /// is taken to have ended. The server sends a session in progress before it answers, but the two
        /// are not handed over in a guaranteed order.
        /// </summary>
        private const double resend_grace = 1000;

        private double lastPurgeTime;

        private Task? lastSend;

        private const int max_pending_frames = 30;

        [BackgroundDependencyLoader]
        private void load()
        {
            IsConnected.BindValueChanged(connected => Schedule(() =>
            {
                if (connected.NewValue)
                {
                    // get all the users that were previously being watched
                    var users = new Dictionary<int, int>(watchedUsersRefCounts);
                    watchedUsersRefCounts.Clear();

                    // resubscribe to watched users.
                    foreach ((int user, int watchers) in users)
                    {
                        for (int i = 0; i < watchers; i++)
                            WatchUser(user);
                    }

                    if (isPlaying && streamInterrupted)
                        resumeStream();
                }
                else
                {
                    connectionDrops++;

                    if (isPlaying)
                        interruptStream();

                    keepInterruptedSessions();

                    // The session each watched user was playing outlives this client's connection: the
                    // server re-sends it on the next one, and a watcher carries on from the same state and
                    // the same log (see SessionResumption), so neither is cleared for them.
                    foreach (int user in watchedUserStates.Keys.Where(u => !interruptedSessions.ContainsKey(u)).ToArray())
                        watchedUserStates.Remove(user);

                    foreach (int user in receivedFrames.Keys.Where(u => !interruptedSessions.ContainsKey(u)).ToArray())
                        receivedFrames.Remove(user);

                    watchingUsers.Clear();
                }
            }), true);
        }

        /// <summary>
        /// Keep the session of every watched user who is playing, as the connection drops.
        /// </summary>
        private void keepInterruptedSessions()
        {
            var kept = new Dictionary<int, (SpectatorState, List<LegacyReplayFrame>)>();

            foreach ((int user, var state) in watchedUserStates)
            {
                // A resumption still being compared is the session from before an earlier drop.
                if (resumptions.TryGetValue(user, out var resumption))
                    kept[user] = (resumption.PreviousState, resumption.PreviousLog);
                else if (state.State == SpectatedUserState.Playing && receivedFrames.TryGetValue(user, out var log))
                    kept[user] = (state, log);
            }

            resumptions.Clear();
            interruptedSessions.Clear();

            foreach ((int user, var session) in kept)
                interruptedSessions[user] = session;
        }

        Task ISpectatorClient.UserBeganPlaying(int userId, SpectatorState state)
        {
            Schedule(() =>
            {
                // A session still being compared ended without matching the one it was compared with.
                if (resumptions.Remove(userId, out var pending))
                    beginSession(userId, pending);

                if (watchedUsersRefCounts.ContainsKey(userId) && interruptedSessions.Remove(userId, out var interrupted)
                                                               && SessionResumption.CouldContinue(interrupted.State, state))
                {
                    // Possibly the session from before this client's connection dropped, which the server
                    // re-sends from its first frame: hold it until its frames say.
                    resumptions[userId] = new SessionResumption(interrupted.State, interrupted.Log, state);
                    return;
                }

                beginSession(userId, state);
            });

            return Task.CompletedTask;
        }

        /// <summary>
        /// Once the server has answered the watch of <paramref name="userId"/>: check whether it sent the
        /// session again that they were playing when the connection dropped, if there was one.
        /// </summary>
        private void checkInterruptedSessionResent(int userId, int drops) => Scheduler.AddDelayed(() =>
        {
            if (IsConnected.Value && drops == connectionDrops && interruptedSessions.ContainsKey(userId))
                OnInterruptedSessionNotResent?.Invoke(userId);
        }, resend_grace);

        /// <summary>
        /// End the play <paramref name="userId"/> was in when this client's connection dropped, as one that
        /// was quit (see <see cref="OnInterruptedSessionNotResent"/>).
        /// </summary>
        public void EndInterruptedSession(int userId)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            if (!interruptedSessions.TryGetValue(userId, out var interrupted))
                return;

            ((ISpectatorClient)this).UserFinishedPlaying(userId, new SpectatorState
            {
                BeatmapID = interrupted.State.BeatmapID,
                RulesetID = interrupted.State.RulesetID,
                Mods = interrupted.State.Mods,
                State = SpectatedUserState.Quit,
                MaximumStatistics = interrupted.State.MaximumStatistics,
            });
        }

        private void beginSession(int userId, SpectatorState state)
        {
            if (watchedUsersRefCounts.ContainsKey(userId))
            {
                watchedUserStates[userId] = state;

                // A new session starts a new frame stream (see GetReceivedFrames).
                receivedFrames[userId] = new List<LegacyReplayFrame>();
            }

            OnUserBeganPlaying?.Invoke(userId, state);
        }

        /// <summary>
        /// Begin the session a resumption turned out to be (it is not the session from before the drop),
        /// and deliver the frames it held.
        /// </summary>
        private void beginSession(int userId, SessionResumption resumption)
        {
            beginSession(userId, resumption.State);

            foreach (var bundle in resumption.HeldBundles)
                deliverFrames(userId, bundle);
        }

        Task ISpectatorClient.UserFinishedPlaying(int userId, SpectatorState state)
        {
            Schedule(() =>
            {
                if (resumptions.Remove(userId, out var pending))
                    beginSession(userId, pending);

                interruptedSessions.Remove(userId);

                if (watchedUsersRefCounts.ContainsKey(userId))
                    watchedUserStates[userId] = state;

                OnUserFinishedPlaying?.Invoke(userId, state);
            });

            return Task.CompletedTask;
        }

        Task ISpectatorClient.UserSentFrames(int userId, FrameDataBundle data)
        {
            if (data.Frames?.Count > 0)
                data.Frames[^1].Header = data.Header;

            Schedule(() =>
            {
                // Not a bundle the game sends: nothing in it could be watched.
                if (data.Frames == null)
                    return;

                if (resumptions.TryGetValue(userId, out var resumption))
                {
                    switch (resumption.Compare(data))
                    {
                        case SessionResumption.Verdict.Undecided:
                            return;

                        case SessionResumption.Verdict.AnotherSession:
                            resumptions.Remove(userId);
                            beginSession(userId, resumption);
                            return;

                        case SessionResumption.Verdict.SameSession:
                            resumptions.Remove(userId);

                            // Everything up to here is already in the log: deliver only what is new.
                            if (resumption.NewFrames.Count > 0)
                                deliverFrames(userId, new FrameDataBundle(data.Header, resumption.NewFrames));
                            return;
                    }
                }

                deliverFrames(userId, data);
            });

            return Task.CompletedTask;
        }

        private void deliverFrames(int userId, FrameDataBundle data)
        {
            if (receivedFrames.TryGetValue(userId, out var log))
                log.AddRange(data.Frames);

            OnNewFrames?.Invoke(userId, data);
        }

        Task ISpectatorClient.UserScoreProcessed(int userId, long scoreId)
        {
            Schedule(() => OnUserScoreProcessed?.Invoke(userId, scoreId));

            return Task.CompletedTask;
        }

        Task ISpectatorClient.UserStartedWatching(SpectatorUser[] users)
        {
            Schedule(() =>
            {
                foreach (var user in users)
                {
                    if (!watchingUsers.Contains(user))
                        watchingUsers.Add(user);
                }
            });

            return Task.CompletedTask;
        }

        Task ISpectatorClient.UserEndedWatching(int userId)
        {
            Schedule(() =>
            {
                watchingUsers.RemoveAll(u => u.OnlineID == userId);
            });

            return Task.CompletedTask;
        }

        public void BeginPlaying(long? scoreToken, GameplayState state, Score score)
        {
            // This schedule is only here to match the one below in `EndPlaying`.
            Schedule(() =>
            {
                // The end of a play waits for its score's submission, which a slow connection can keep going into the next play.
                if (isPlaying)
                    endCurrentPlay(currentScoreToken);

                // Whatever is still queued is the last play's, and would open the session of this one.
                pendingFrameBundles.Clear();

                // transfer state at point of beginning play
                currentState.BeatmapID = score.ScoreInfo.BeatmapInfo!.OnlineID;
                currentState.RulesetID = score.ScoreInfo.RulesetID;
                currentState.Mods = score.ScoreInfo.Mods.Select(m => new APIMod(m)).ToArray();
                currentState.State = SpectatedUserState.Playing;
                currentState.MaximumStatistics = state.ScoreProcessor.MaximumStatistics;

                setStateForScore(scoreToken, state, score);

                // Begun once the connection is back, as a play the connection drops under is.
                if (!IsConnected.Value)
                {
                    streamInterrupted = true;
                    return;
                }

                int attempt = streamAttempt;

                BeginPlayingInternal(currentScoreToken, currentState).ContinueWith(t =>
                {
                    bool success = t.GetResultSafely();

                    if (!success)
                    {
                        Schedule(() =>
                        {
                            // The connection dropped during the call (and may be streaming the play again since), or the play is over.
                            if (attempt != streamAttempt)
                                return;

                            if (!IsConnected.Value)
                            {
                                interruptStream();
                                return;
                            }

                            Logger.Log($"Clearing {nameof(SpectatorClient)} state due to failed {nameof(BeginPlayingInternal)} call.");

                            clearScoreState();

                            currentState.BeatmapID = null;
                            currentState.RulesetID = null;
                            currentState.Mods = [];
                            currentState.State = SpectatedUserState.Idle;
                            currentState.MaximumStatistics = [];
                        });
                    }
                });
            });
        }

        public void HandleFrame(ReplayFrame frame) => Schedule(() =>
        {
            if (streamInterrupted)
                return;

            if (!isPlaying)
            {
                if (IsConnected.Value)
                    Logger.Log($"Frames arrived at {nameof(SpectatorClient)} outside of gameplay scope and will be ignored.");
                return;
            }

            if (frame is IConvertibleReplayFrame convertible)
            {
                Debug.Assert(currentBeatmap != null);

                var convertedFrame = convertible.ToLegacy(currentBeatmap);

                // this reduces redundancy of frames in the resulting replay.
                // it is also done at `ReplayRecorder`, but needs to be done here as well
                // due to the flow being handled differently.
                //
                // The question is put to the RULESET's frames, exactly as the recorder puts it, and not
                // to their legacy conversions: a ruleset whose frames are discrete events declines the
                // collapse on its own frame type, and the legacy frame would otherwise overrule it.
                // type!beat's frames carry the character in MouseX, so two identical keys stamped on
                // the same millisecond (one text commit of a doubled letter) look like one legacy
                // frame, and dropping the first would hand every watcher a stream the stored replay
                // does not contain.
                if (pendingFrames.Count > 0 && lastHandledFrame?.IsEquivalentTo(frame) == true)
                    pendingFrames[^1] = convertedFrame;
                else
                    pendingFrames.Add(convertedFrame);

                lastHandledFrame = frame;
            }

            if (pendingFrames.Count > max_pending_frames)
                purgePendingFrames();
        });

        public void EndPlaying(long? scoreToken, GameplayState state)
        {
            // This method is most commonly called via Dispose(), which is can be asynchronous (via the AsyncDisposalQueue).
            // We probably need to find a better way to handle this...
            Schedule(() =>
            {
                // Not the end of a play which the next one has already ended (see BeginPlaying).
                if (isPlaying && ReferenceEquals(state, currentGameplayState))
                    endCurrentPlay(scoreToken);
            });
        }

        private void endCurrentPlay(long? scoreToken)
        {
            Debug.Assert(currentGameplayState != null);

            // The server ended the session itself when the connection dropped, and no session has
            // been begun on this connection (or the one begun was refused), so there is nothing to
            // end. A session still being begun is ended: the end follows the begin on the connection.
            if (streamInterrupted && !resumingStream)
            {
                clearScoreState();
                return;
            }

            if (pendingFrames.Count > 0)
                purgePendingFrames();

            GameplayState state = currentGameplayState;

            clearScoreState();

            SpectatedUserState finalState;

            if (state.HasPassed)
                finalState = SpectatedUserState.Passed;
            else if (state.HasFailed)
                finalState = SpectatedUserState.Failed;
            else
                finalState = SpectatedUserState.Quit;

            EndPlayingInternal(scoreToken, finalState).FireAndForget();
        }

        private void setStateForScore(long? scoreToken, GameplayState state, Score score)
        {
            isPlaying = true;

            currentGameplayState = state;
            currentBeatmap = state.Beatmap;
            currentScore = score;
            currentScoreToken = scoreToken;
            currentScoreProcessor = state.ScoreProcessor;
        }

        private void clearScoreState()
        {
            isPlaying = false;

            currentGameplayState = null;
            currentBeatmap = null;
            currentScore = null;
            currentScoreProcessor = null;
            currentScoreToken = null;
            lastHandledFrame = null;
            streamInterrupted = false;
            resumingStream = false;
            streamAttempt++;
        }

        /// <summary>
        /// Stop streaming the play in progress until the connection is back, because it dropped under it.
        /// </summary>
        /// <remarks>
        /// The server ends a session whose connection is gone (its watchers are told the play quit) and
        /// drops what it kept of it. Nothing queued is sent: its session is over on the server (a send
        /// still in flight dequeues only its own bundle, see <see cref="sendNextBundleIfRequired"/>), and
        /// nothing is collected while disconnected, so the frames from before the drop until the stream
        /// resumes are lost to it. The play itself carries on unaffected: it is still recorded, and
        /// submitted over the API, which does not go through this hub.
        /// </remarks>
        private void interruptStream()
        {
            Logger.Log($"{nameof(SpectatorClient)} stopped streaming the current play, as the connection dropped part-way through it.");

            streamInterrupted = true;
            resumingStream = false;
            streamAttempt++;

            pendingFrames.Clear();
            pendingFrameBundles.Clear();
            lastHandledFrame = null;
        }

        /// <summary>
        /// Begin a NEW session for the play in progress, with the same token and state, and stream it
        /// from here on.
        /// </summary>
        /// <remarks>
        /// Upstream re-sends the playing state too. The new session opens with no header frames and none of
        /// the frames sent before the drop, so no solo watcher judges it: the spectator screen refuses a
        /// stream that does not open with the session's first frame
        /// (<see cref="Rulesets.Ruleset.CanSpectateFrom"/>), as type!beat's engine has to judge every
        /// keystroke since the song started under its CONFIG frames.
        /// What the new session does carry is each bundle's statistics header, and that is everything the
        /// multiplayer leaderboard reads: without it the player's entry froze, on every board in the room,
        /// for the rest of the song. Frames are not streamed until the server has begun the session.
        /// </remarks>
        private void resumeStream()
        {
            Logger.Log($"{nameof(SpectatorClient)} resuming the stream of the current play as a new session.");

            resumingStream = true;
            int attempt = ++streamAttempt;

            BeginPlayingInternal(currentScoreToken, currentState).ContinueWith(t =>
            {
                bool success = t.GetResultSafely();

                Schedule(() =>
                {
                    if (attempt != streamAttempt)
                        return;

                    resumingStream = false;

                    if (success)
                        streamInterrupted = false;
                    else
                        Logger.Log($"{nameof(SpectatorClient)} could not resume the stream of the current play.");
                });
            });
        }

        public virtual void WatchUser(int userId)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            if (!watchedUsersRefCounts.TryAdd(userId, 1))
            {
                watchedUsersRefCounts[userId]++;
                return;
            }

            int drops = connectionDrops;
            WatchUserInternal(userId).FireAndForget(() => checkInterruptedSessionResent(userId, drops));
        }

        public void StopWatchingUser(int userId)
        {
            // This method is most commonly called via Dispose(), which is asynchronous.
            // Todo: This should not be a thing, but requires framework changes.
            Schedule(() =>
            {
                if (watchedUsersRefCounts.TryGetValue(userId, out int watchers) && watchers > 1)
                {
                    watchedUsersRefCounts[userId]--;
                    return;
                }

                watchedUsersRefCounts.Remove(userId);
                watchedUserStates.Remove(userId);
                receivedFrames.Remove(userId);
                interruptedSessions.Remove(userId);
                resumptions.Remove(userId);
                StopWatchingUserInternal(userId).FireAndForget();
            });
        }

        /// <summary>
        /// Every frame received for <paramref name="userId"/> since their latest play session began, in
        /// the order the server sent them; empty for a user who is not watched or has not begun one.
        /// </summary>
        /// <remarks>
        /// A ruleset whose playback has to see the WHOLE stream reads this. type!beat's engine judges
        /// every keystroke against the state every earlier keystroke left, so a watcher has to start
        /// from the session's first frame (its CONFIG header) and cannot pick a stream up part-way.
        /// The server sends a late watcher the session's backlog straight after
        /// <see cref="ISpectatorClient.UserBeganPlaying"/>, which is usually long before anything has
        /// loaded a player to receive it, so the frames are kept here as they arrive and the player
        /// takes them when it is ready, then follows <see cref="OnNewFrames"/>. Both happen on the
        /// update thread, so nothing can fall between the two.
        /// </remarks>
        public IReadOnlyList<LegacyReplayFrame> GetReceivedFrames(int userId)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            return receivedFrames.TryGetValue(userId, out var log) ? log : Array.Empty<LegacyReplayFrame>();
        }

        /// <summary>
        /// Contains the actual implementation of the "begin play" operation.
        /// </summary>
        /// <returns>Whether the server-side invocation to start play succeeded.</returns>
        protected abstract Task<bool> BeginPlayingInternal(long? scoreToken, SpectatorState state);

        protected abstract Task SendFramesInternal(long? scoreToken, FrameDataBundle bundle);

        protected abstract Task EndPlayingInternal(long? scoreToken, SpectatedUserState finalState);

        protected abstract Task WatchUserInternal(int userId);

        protected abstract Task StopWatchingUserInternal(int userId);

        protected override void Update()
        {
            base.Update();

            if (pendingFrames.Count > 0 && Time.Current - lastPurgeTime > TIME_BETWEEN_SENDS)
                purgePendingFrames();
        }

        private void purgePendingFrames()
        {
            if (pendingFrames.Count == 0)
                return;

            if (streamInterrupted)
            {
                pendingFrames.Clear();
                return;
            }

            if (!isPlaying)
            {
                // it is possible for this to happen if the `BeginPlayingInternal()` call takes a long time,
                // the client accumulates a purgeable bundle of frames in the meantime,
                // and then `BeginPlayingInternal()` finally fails and `clearScoreState()` is called to abort the streaming session.
                Logger.Log($"{nameof(SpectatorClient)} dropping pending frames as the user is no longer considered to be playing.");
                pendingFrames.Clear();
                return;
            }

            Debug.Assert(currentScore != null);
            Debug.Assert(currentScoreProcessor != null);

            var frames = pendingFrames.ToArray();
            var bundle = new FrameDataBundle(currentScore.ScoreInfo, currentScoreProcessor, frames);

            pendingFrames.Clear();
            lastPurgeTime = Time.Current;

            pendingFrameBundles.Enqueue(bundle);

            sendNextBundleIfRequired();
        }

        private void sendNextBundleIfRequired()
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            if (lastSend?.IsCompleted == false)
                return;

            if (!pendingFrameBundles.TryPeek(out var bundle))
                return;

            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();

            lastSend = tcs.Task;

            SendFramesInternal(currentScoreToken, bundle).ContinueWith(t =>
            {
                // Handle exception outside of `Schedule` to ensure it doesn't go unobserved.
                bool wasSuccessful = t.Exception == null;

                return Schedule(() =>
                {
                    // If the last bundle send wasn't successful, try again without dequeuing. A queue
                    // emptied while the send was in flight (an abandoned stream) no longer holds it, and
                    // whatever is at its head now belongs to a later play.
                    if (wasSuccessful && pendingFrameBundles.TryPeek(out var head) && ReferenceEquals(head, bundle))
                        pendingFrameBundles.Dequeue();

                    tcs.SetResult(wasSuccessful);
                    sendNextBundleIfRequired();
                });
            });
        }

        #region Disconnection handling

        /// <summary>
        /// Invoked just prior to disconnection.
        /// </summary>
        public event Action? Disconnecting;

        protected abstract Task DisconnectInternal();

        public abstract Task Reconnect();

        Task IStatefulUserHubClient.DisconnectRequested()
        {
            Schedule(() =>
            {
                Disconnecting?.Invoke();
                DisconnectInternal().FireAndForget();
            });
            return Task.CompletedTask;
        }

        Task IStatefulUserHubClient.ServerShuttingDown()
        {
            this.ReconnectWhenReady(IsConnected, () => !isPlaying && watchedUsersRefCounts.Count == 0, Reconnect);
            return Task.CompletedTask;
        }

        #endregion
    }
}
