// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JetBrains.Annotations;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Logging;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Input;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.Ranking;

namespace typebeat.Game.Screens.Play
{
    /// <summary>
    /// A player instance which supports submitting scores to an online store.
    /// </summary>
    public abstract partial class SubmittingPlayer : Player
    {
        /// <summary>
        /// The token to be used for the current submission. This is fetched via a request created by <see cref="CreateTokenRequest"/>.
        /// </summary>
        private long? token;

        protected override long? DanmuScoreToken => token;

        /// <summary>The waits in milliseconds before a lost token request is repeated. The first repeat only follows a change of the API host.</summary>
        private static readonly int[] token_retry_waits = { 0, 1000, 2000 };

        [Resolved]
        private IAPIProvider api { get; set; }

        [Resolved]
        private SpectatorClient spectatorClient { get; set; }

        [Resolved]
        private SessionStatics statics { get; set; }

        [Resolved(canBeNull: true)]
        [CanBeNull]
        private UserStatisticsWatcher userStatisticsWatcher { get; set; }

        [Resolved(canBeNull: true)]
        [CanBeNull]
        private INotificationOverlay notifications { get; set; }

        [Resolved(canBeNull: true)]
        [CanBeNull]
        private ReplayUploader replayUploader { get; set; }

        [Resolved(canBeNull: true)]
        [CanBeNull]
        private IOnScreenKeyboard onScreenKeyboard { get; set; }

        private readonly Lock scoreSubmissionLock = new Lock();
        private TaskCompletionSource<bool> scoreSubmissionSource;

        /// <summary>
        /// The copy of the play that was sent. The stored one can be another copy, when the play was left just as it ended.
        /// </summary>
        private Score submittedScore;

        /// <summary>
        /// The copy of a passed play that is stored on this device and shown in the results.
        /// </summary>
        private Score storedScore;

        protected SubmittingPlayer(PlayerConfiguration configuration = null)
            : base(configuration)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            if (DrawableRuleset == null)
            {
                // base load must have failed (e.g. due to an unknown mod); bail.
                return;
            }

            AddInternal(new PlayerTouchInputDetector());

            // Only the phone apps have one.
            if (onScreenKeyboard != null && GameplayState.Ruleset.GetMobileMod() is Mod mobileMod)
                Score.ScoreInfo.Mods = Score.ScoreInfo.Mods.Append(mobileMod).ToArray();

            // We probably want to move this display to something more global.
            // Probably using the OSD somehow.
            AddInternal(new GameplayOffsetControl
            {
                Margin = new MarginPadding(20),
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
            });
        }

        protected override GameplayClockContainer CreateGameplayClockContainer(WorkingBeatmap beatmap, double gameplayStart) => new MasterGameplayClockContainer(beatmap, gameplayStart)
        {
            ShouldValidatePlaybackRate = true,
        };

        protected override void LoadAsyncComplete()
        {
            base.LoadAsyncComplete();
            handleTokenRetrieval();
        }

        private bool handleTokenRetrieval()
        {
            // Token request construction should happen post-load to allow derived classes to potentially prepare DI backings that are used to create the request.
            if (Mods.Value.Any(m => !m.UserPlayable))
            {
                handleTokenFailure(new InvalidOperationException("Non-user playable mod selected."));
                return false;
            }

            // A LOCAL-ONLY mod (backlog 331) takes the very same path: no token is ever requested, so
            // nothing can be submitted, and the play is still imported into the local score list with
            // its replay by Player, which never looks at the token.
            if (IsLocalOnly(Mods.Value, Beatmap.Value.BeatmapInfo))
            {
                handleTokenFailure(new InvalidOperationException("Local-only mod selected."));
                return false;
            }

            if (!api.IsLoggedIn || api.State.Value == APIState.Failing)
            {
                handleTokenFailure(new InvalidOperationException("Online functionality is not available."), displayNotification: api.State.Value == APIState.Failing);
                return false;
            }

            var req = CreateTokenRequest();

            if (req == null)
            {
                handleTokenFailure(new InvalidOperationException("Request could not be constructed."));
                return false;
            }

            // A debug build plays against production but never submits to it (see ScoreSubmissionGate): no token is
            // requested, so nothing can be submitted, and the play is still saved locally.
            if (!ScoreSubmissionGate.AllowsSubmission(ScoreSubmissionGate.IsDevelopmentBuild, api.Endpoints.APIUrl))
            {
                Logger.Log($"Score submission disabled: development build targeting {api.Endpoints.APIUrl}");
                handleTokenFailure(new InvalidOperationException(ScoreSubmissionGate.REFUSAL_MESSAGE), displayNotification: true);
                return false;
            }

            string routeWhenSent = api.Endpoints.APIUrl;
            long asked = Environment.TickCount64;
            var failure = runTokenRequest(req);

            foreach (int wait in token_retry_waits)
            {
                // If that attempt is what moved the session on to the fallback API host, the token was
                // lost to a route the game has now abandoned, and the play would go unsubmitted for a
                // reason that has already stopped being true: one repeat at once, on the new host.
                // A server that is restarting, or a connection that was away for a moment, gets the short
                // waits, while the loader is still there. Never later: the server counts the play's time
                // from its token.
                bool again = wait == 0
                    ? FailureClassifier.TOKEN_FAILOVER.Matches(failure) && api.Endpoints.APIUrl != routeWhenSent
                    : FailureClassifier.RESEND.Matches(failure) && api.State.Value == APIState.Online && Environment.TickCount64 - asked < 10000;

                // A fresh request each time, as a completed one can never fire again.
                if (!again || CreateTokenRequest() is not { } retry)
                    continue;

                Logger.Log($"Score submission token retrieval failed on {routeWhenSent} ({failure.Message}), trying again in {wait} ms on {api.Endpoints.APIUrl}");
                Thread.Sleep(wait);
                failure = runTokenRequest(retry);
            }

            if (failure != null)
                handleTokenFailure(failure, displayNotification: true);

            return true;

            void handleTokenFailure(Exception exception, bool displayNotification = false)
            {
                bool shouldExit = ShouldExitOnTokenRetrievalFailure(exception);

                if (displayNotification || shouldExit)
                {
                    string whatWillHappen = shouldExit
                        ? "Cannot start play"
                        : "Score will not be submitted";

                    if (string.IsNullOrEmpty(exception.Message))
                        notifications?.Post(new ScoreSubmissionFailureNotification(whatWillHappen, "Failed to retrieve a score submission token"));
                    else
                        notifications?.Post(new ScoreSubmissionFailureNotification(whatWillHappen, getUserFacingAPIError(exception)));
                }

                if (shouldExit)
                {
                    Schedule(() =>
                    {
                        ValidForResume = false;
                        this.Exit();
                    });
                }
            }
        }

        /// <summary>
        /// Whether a play under <paramref name="mods"/> on <paramref name="beatmap"/> stays on this device:
        /// it requests no token and submits nothing.
        /// </summary>
        public static bool IsLocalOnly(IEnumerable<Mod> mods, BeatmapInfo beatmap = null) => mods.Any(m => m.IsLocalOnlyFor(beatmap));

        /// <summary>
        /// Run one token request through to completion, populating <see cref="token"/> on success.
        /// </summary>
        /// <param name="req">The request to run. Must not have been performed before.</param>
        /// <returns>
        /// The failure to report, or <see langword="null"/> if the token was retrieved. A wait that expired rather
        /// than the request reporting anything is a <see cref="RequestStalledException"/>, which is
        /// transport-class by construction: nothing answered and nothing was refused.
        /// </returns>
        private Exception runTokenRequest(APIRequest<APIScoreToken> req)
        {
            var tcs = new TaskCompletionSource<Exception>();

            req.Success += r =>
            {
                Logger.Log($"Score submission token retrieved ({r.ID})");
                token = r.ID;
                tcs.TrySetResult(null);
            };
            // TrySetResult, because the request may report its own failure after the wait below has
            // already given up on it: `TriggerFailure` schedules this handler rather than running it
            // inline, and the request stays in flight on the API thread until its own timeout.
            req.Failure += ex => tcs.TrySetResult(ex);

            api.Queue(req);

            // Generally a timeout would not happen here as APIAccess will timeout first.
            if (!tcs.Task.Wait(30000))
            {
                var timeout = new RequestStalledException("Token retrieval timed out (request never run)");
                req.TriggerFailure(timeout);
                return timeout;
            }

            return tcs.Task.GetResultSafely();
        }

        /// <summary>
        /// Called when a token could not be retrieved for submission.
        /// </summary>
        /// <param name="exception">The error causing the failure.</param>
        /// <returns>Whether gameplay should be immediately exited as a result. Returning false allows the gameplay session to continue. Defaults to true.</returns>
        protected virtual bool ShouldExitOnTokenRetrievalFailure(Exception exception) => true;

        public override bool AllowCriticalSettingsAdjustment
        {
            get
            {
                // General limitations to ensure players don't do anything too weird.
                // These match stable for now.

                // TODO: the blocking conditions should probably display a message.
                if (!IsBreakTime.Value && GameplayClockContainer.CurrentTime - GameplayClockContainer.GameplayStartTime > 10000)
                    return false;

                if (GameplayClockContainer.IsPaused.Value)
                    return false;

                return base.AllowCriticalSettingsAdjustment;
            }
        }

        protected override Task ImportScore(Score score)
        {
            score.ScoreInfo.Date = DateTimeOffset.Now;
            return base.ImportScore(score);
        }

        protected override async Task PrepareScoreForResultsAsync(Score score)
        {
            await base.PrepareScoreForResultsAsync(score).ConfigureAwait(false);

            if (score.ScoreInfo.Passed)
                storedScore = score;

            bool submitted = await submitScore(score).ConfigureAwait(false);
            spectatorClient.EndPlaying(token, GameplayState);

            if (submitted)
                onScoreSubmitted();
        }

        /// <summary>
        /// Once the server has taken a passed play, tells everything that shows or keeps the play what it answered.
        /// </summary>
        private void onScoreSubmitted()
        {
            var score = storedScore;

            // A failed or abandoned play stays on this device as it was.
            if (score == null)
                return;

            score.ScoreInfo.OnlineID = submittedScore.ScoreInfo.OnlineID;
            score.ScoreInfo.Position = submittedScore.ScoreInfo.Position;
            score.ScoreInfo.PP = submittedScore.ScoreInfo.PP;

            // Submission is what makes the play count, and on this backend it is also what PRICES it: the server computes the
            // score's pp and commits the row inside the PUT that just returned above, so the profile statistics are already
            // current by the time we ask for them. osu instead waits for the spectator server to announce that its scoring
            // queue got round to the score; waiting on that here would tie the toolbar delta and the results screen's Overall
            // Ranking panel to a spectator connection the play itself never needs, and without one they would never appear.
            userStatisticsWatcher?.RegisterForStatisticsUpdateAfter(score.ScoreInfo);
            userStatisticsWatcher?.MarkScoreProcessed(score.ScoreInfo);

            try
            {
                // The play was stored before it was sent, so its replay is encoded again: the file holds the online id too.
                byte[] replayData = EncodeReplay(score);

                // The server gets the replay as well, so the score can be watched back from a leaderboard by anyone. Fire and forget.
                if (replayData != null && score.Replay?.Frames.Count > 0)
                    replayUploader?.Upload(score.ScoreInfo.OnlineID, replayData);

                scoreManager.RecordSubmission(score.ScoreInfo, replayData);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, @"Score import failed!");
            }
        }

        [Resolved]
        private RealmAccess realm { get; set; }

        [Resolved]
        private ScoreManager scoreManager { get; set; }

        protected override void StartGameplay()
        {
            base.StartGameplay();

            // User expectation is that last played should be updated when entering the gameplay loop
            // from multiplayer / playlists / solo.
            realm.WriteAsync(r =>
            {
                var realmBeatmap = r.Find<BeatmapInfo>(Beatmap.Value.BeatmapInfo.ID);
                realmBeatmap?.LastPlayed = DateTimeOffset.Now;
            });

            spectatorClient.BeginPlaying(token, GameplayState, Score);
        }

        public override bool Pause()
        {
            bool wasPaused = GameplayClockContainer.IsPaused.Value;

            bool paused = base.Pause();

            if (!wasPaused && paused)
                Score.ScoreInfo.Pauses.Add((int)Math.Round(GameplayClockContainer.CurrentTime));

            return paused;
        }

        protected override void ConcludeFailedScore(Score score)
        {
            base.ConcludeFailedScore(score);
            submitFromFailOrQuit(score);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            bool exiting = base.OnExiting(e);
            submitFromFailOrQuit(Score);
            statics.SetValue(Static.LastLocalUserScore, Score?.ScoreInfo.DeepClone());
            return exiting;
        }

        private void submitFromFailOrQuit(Score score)
        {
            if (LoadedBeatmapSuccessfully)
            {
                // compare: https://github.com/ppy/osu/blob/ccf1acce56798497edfaf92d3ece933469edcf0a/typebeat.Game/Screens/Play/Player.cs#L848-L851
                var scoreCopy = score.DeepClone();

                Task.Run(async () =>
                {
                    await submitScore(scoreCopy).ConfigureAwait(false);
                    spectatorClient.EndPlaying(token, GameplayState);
                }).FireAndForget();
            }
        }

        /// <summary>
        /// Construct a request to be used for retrieval of the score token.
        /// Can return null, at which point <see cref="ShouldExitOnTokenRetrievalFailure"/> will be fired.
        /// </summary>
        [CanBeNull]
        protected abstract APIRequest<APIScoreToken> CreateTokenRequest();

        /// <summary>
        /// Construct a request to submit the score.
        /// Will only be invoked if the request constructed via <see cref="CreateTokenRequest"/> was successful.
        /// </summary>
        /// <param name="score">The score to be submitted.</param>
        /// <param name="token">The submission token.</param>
        protected abstract APIRequest<MultiplayerScore> CreateSubmissionRequest(Score score, long token);

        /// <returns>Whether the server took the play.</returns>
        private Task<bool> submitScore(Score score)
        {
            var masterClock = GameplayClockContainer as MasterGameplayClockContainer;

            if (masterClock?.PlaybackRateValid.Value != true)
            {
                Logger.Log("Score submission cancelled due to audio playback rate discrepancy.");
                return Task.FromResult(false);
            }

            // token may be null if the request failed but gameplay was still allowed (see HandleTokenRetrievalFailure).
            if (token == null)
            {
                Logger.Log("No token, skipping score submission");
                return Task.FromResult(false);
            }

            // if the user never hit anything, this score should not be counted in any way.
            if (!score.ScoreInfo.Statistics.Any(s => s.Key.IsHit() && s.Value > 0))
            {
                Logger.Log("No hits registered, skipping score submission");
                return Task.FromResult(false);
            }

            // zero scores should also never be submitted.
            if (score.ScoreInfo.TotalScore == 0)
            {
                Logger.Log("Zero score, skipping score submission");
                return Task.FromResult(false);
            }

            // mind the timing of this.
            // once `scoreSubmissionSource` is created, it is presumed that submission is taking place in the background,
            // so all exceptional circumstances that would disallow submission must be handled above.
            lock (scoreSubmissionLock)
            {
                if (scoreSubmissionSource != null)
                    return scoreSubmissionSource.Task;

                submittedScore = score;
                scoreSubmissionSource = new TaskCompletionSource<bool>();
            }

            Logger.Log($"Beginning score submission (token:{token.Value})...");
            queueSubmission(score, api.Endpoints.APIUrl, isRetry: false);

            return scoreSubmissionSource.Task;
        }

        /// <summary>
        /// Build and queue one attempt at submitting <paramref name="score"/>, resolving
        /// <see cref="scoreSubmissionSource"/> unless the attempt is worth repeating on a host the
        /// session has moved to since.
        /// </summary>
        /// <param name="score">The score to submit.</param>
        /// <param name="routeWhenSent">The API root this attempt is being built against.</param>
        /// <param name="isRetry">Whether this attempt is itself the repeat, which is never repeated again.</param>
        /// <param name="round">Which sending this is, counted from 1. Past the first only while the server gives no answer.</param>
        /// <remarks>
        /// The play this is here for is the one whose own stall triggers the failover: the score PUT
        /// sits on the Cloudflare-proxied host for its full 30 second idle timeout, that timeout is
        /// what pins the direct-origin host (see <see cref="ApiHostSelector"/>), and without a repeat
        /// the play is lost to a route the game abandoned in the same breath. Exactly one repeat,
        /// because the pin only happens once, so a second failure is telling us something else.
        ///
        /// The repeat is a FRESH request from <see cref="CreateSubmissionRequest"/> rather than the
        /// same object performed again: an <see cref="APIRequest"/> completes exactly once (both
        /// trigger paths are gated on its completion state under a lock), so a failed one can never
        /// fire again. Each attempt's handlers close over their own request, so nothing here depends
        /// on telling two in-flight requests apart.
        ///
        /// A server that is restarting answers with a gateway error for a while, and a connection that dropped gives no answer
        /// at all. The results do not wait for that: the play counts as not submitted for them, and is sent again in the
        /// background until the server is back.
        /// </remarks>
        private void queueSubmission(Score score, string routeWhenSent, bool isRetry, int round = 1)
        {
            var request = CreateSubmissionRequest(score, token.Value);

            request.Success += s =>
            {
                score.ScoreInfo.OnlineID = s.ID;
                score.ScoreInfo.Position = s.Position;

                // The server's own price for this play, which outranks anything the client can work
                // out for itself: it is the number the leaderboards and the profile actually count,
                // and it can encode refusals the client cannot see (the play-time gate, an
                // out-of-bounds total, a blocked build). A NUMBER here means the server ran the
                // formula and this is the answer, 0 included; NULL means it did not run it, either
                // because the play can never be priced or because it cannot be priced yet, and the
                // results screen decides for itself rather than printing a zero the server never
                // asserted.
                score.ScoreInfo.PP = s.PP;

                Logger.Log($"Score submission completed! (token:{token.Value} id:{s.ID})");

                // The results went ahead without this attempt.
                if (!scoreSubmissionSource.TrySetResult(true))
                    Task.Run(onScoreSubmitted).FireAndForget();
            };

            request.Failure += e =>
            {
                if (!isRetry && ApiHostSelector.ShouldRetryOnNewHost(e, routeWhenSent, api.Endpoints.APIUrl))
                {
                    Logger.Log($"Score submission failed on {routeWhenSent}, retrying on {api.Endpoints.APIUrl} (id: {token.Value})");
                    queueSubmission(score, api.Endpoints.APIUrl, isRetry: true, round);
                    return;
                }

                // The server takes each token once: an earlier attempt arrived, and only its answer was lost.
                if ((isRetry || round > 1) && e is APIException && e.Message == @"invalid token")
                {
                    Logger.Log($"Score submission had arrived before (token:{token.Value})");
                    scoreSubmissionSource.TrySetResult(false);
                    return;
                }

                if (round < UploadRetryPolicy.MAX_GATEWAY_ROUNDS && FailureClassifier.RESEND.Matches(e) && isPlayerSignedIn())
                {
                    resubmitLater(e).FireAndForget();
                    scoreSubmissionSource.TrySetResult(false);
                    return;
                }

                giveUp(e);
            };

            api.Queue(request);

            async Task resubmitLater(Exception e)
            {
                double delay = UploadRetryPolicy.DelayBeforeGatewayRound(round + 1);

                Logger.Log($"Score submission got no answer from the server ({e.Message}), trying again in {delay:N0} ms (id: {token.Value})");
                await Task.Delay(TimeSpan.FromMilliseconds(delay)).ConfigureAwait(false);

                if (isPlayerSignedIn())
                    queueSubmission(score, api.Endpoints.APIUrl, isRetry, round + 1);
                else
                    giveUp(e);
            }

            bool isPlayerSignedIn() => api.IsLoggedIn && api.LocalUser.Value.OnlineID == score.ScoreInfo.UserID;

            void giveUp(Exception e)
            {
                Logger.Error(e, $"{getUserFacingAPIError(e)}\n\nScore was not submitted (id: {token.Value})");
                scoreSubmissionSource.TrySetResult(false);
            }
        }

        private static string getUserFacingAPIError(Exception exception)
        {
            switch (exception.Message)
            {
                case @"missing token header":
                case @"invalid client hash":
                case @"invalid verification hash":
                case @"invalid token":
                case @"outdated client":
                    return "Please ensure that you are using the latest version of the official game releases";

                case @"invalid or missing beatmap_hash":
                    return "This beatmap does not match the online version. Please update or redownload it";

                case @"expired token":
                    return "Your system clock is set incorrectly. Please check your system time, date and timezone";

                default:
                    return exception.Message;
            }
        }

        protected override ResultsScreen CreateResults(ScoreInfo score) => new SoloResultsScreen(score)
        {
            AllowRetry = true,
            IsLocalPlay = true,
        };
    }
}
