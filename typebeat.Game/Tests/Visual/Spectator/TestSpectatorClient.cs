// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Utils;
using typebeat.Game.Online.API;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Judgements;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;

namespace typebeat.Game.Tests.Visual.Spectator
{
    public partial class TestSpectatorClient : SpectatorClient
    {
        /// <summary>
        /// Maximum number of frames sent per bundle via <see cref="SendFramesFromUser"/>.
        /// </summary>
        public const int FRAME_BUNDLE_SIZE = 10;

        /// <summary>
        /// Whether to force send operations to fail (simulating a network issue).
        /// </summary>
        public bool ShouldFailSendingFrames { get; set; }

        public int FrameSendAttempts { get; private set; }

        public override IBindable<bool> IsConnected => isConnected;
        private readonly BindableBool isConnected = new BindableBool(true);

        public IReadOnlyDictionary<int, ReplayFrame> LastReceivedUserFrames => lastReceivedUserFrames;

        private readonly Dictionary<int, ReplayFrame> lastReceivedUserFrames = new Dictionary<int, ReplayFrame>();

        private readonly Dictionary<int, int> userBeatmapDictionary = new Dictionary<int, int>();
        private readonly Dictionary<int, APIMod[]> userModsDictionary = new Dictionary<int, APIMod[]>();
        private readonly Dictionary<int, int> userNextFrameDictionary = new Dictionary<int, int>();

        /// <summary>
        /// Every bundle each playing user has sent in their current session, which is what the
        /// type!beat server keeps and replays to a watcher who joins part-way (see
        /// <see cref="WatchUserInternal"/>).
        /// </summary>
        private readonly Dictionary<int, List<FrameDataBundle>> userSessionBundles = new Dictionary<int, List<FrameDataBundle>>();

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesetStore { get; set; } = null!;

        public TestSpectatorClient()
        {
            OnNewFrames += (i, bundle) =>
            {
                if (bundle.Frames.Count > 0)
                    lastReceivedUserFrames[i] = bundle.Frames[^1];
            };
        }

        /// <summary>
        /// Starts play for an arbitrary user.
        /// </summary>
        /// <param name="userId">The user to start play for.</param>
        /// <param name="beatmapId">The playing beatmap id.</param>
        /// <param name="mods">The mods the user has applied.</param>
        public void SendStartPlay(int userId, int beatmapId, APIMod[]? mods = null)
        {
            userBeatmapDictionary[userId] = beatmapId;
            userModsDictionary[userId] = mods ?? Array.Empty<APIMod>();
            userNextFrameDictionary[userId] = 0;
            userSessionBundles[userId] = new List<FrameDataBundle>();
            sendPlayingState(userId);
        }

        /// <summary>
        /// Ends play for an arbitrary user.
        /// </summary>
        /// <param name="userId">The user to end play for.</param>
        /// <param name="state">The spectator state to end play with.</param>
        public void SendEndPlay(int userId, SpectatedUserState state = SpectatedUserState.Quit)
        {
            if (!userBeatmapDictionary.TryGetValue(userId, out int beatmapId))
                return;

            if (isConnected.Value)
            {
                ((ISpectatorClient)this).UserFinishedPlaying(userId, new SpectatorState
                {
                    BeatmapID = beatmapId,
                    RulesetID = 0,
                    Mods = userModsDictionary[userId],
                    State = state
                });
            }

            userBeatmapDictionary.Remove(userId);
            userModsDictionary.Remove(userId);

            // The server drops a session's buffer when the session ends.
            userSessionBundles.Remove(userId);
        }

        /// <summary>
        /// Sends <paramref name="frames"/> for an arbitrary user as given, in bundles of at most
        /// <paramref name="bundleSize"/> frames, and keeps them in that user's session backlog the
        /// way the type!beat server does. Each bundle's header carries an empty score.
        /// </summary>
        public void SendFrames(int userId, IEnumerable<LegacyReplayFrame> frames, int bundleSize = FRAME_BUNDLE_SIZE)
        {
            foreach (var chunk in frames.Chunk(bundleSize))
                sendBundle(userId, new FrameDataBundle(new ScoreInfo(), new ScoreProcessor(rulesetStore.GetRuleset(0)!.CreateInstance()), chunk));
        }

        /// <summary>
        /// Keep <paramref name="bundle"/> in the user's session backlog and deliver it, unless this client
        /// is disconnected: it then reaches this client only as part of the backlog on the next connection.
        /// </summary>
        private void sendBundle(int userId, FrameDataBundle bundle)
        {
            if (userSessionBundles.TryGetValue(userId, out var session))
                session.Add(bundle);

            if (isConnected.Value)
                ((ISpectatorClient)this).UserSentFrames(userId, bundle);
        }

        /// <summary>
        /// Sends frames for an arbitrary user, in bundles containing 10 frames each.
        /// This bypasses the standard queueing mechanism completely and should only be used to test cases where multiple users need to be sending data.
        /// Importantly, <see cref="ShouldFailSendingFrames"/> will have no effect.
        /// </summary>
        /// <param name="userId">The user to send frames for.</param>
        /// <param name="count">The total number of frames to send.</param>
        /// <param name="startTime">The time to start gameplay frames from.</param>
        /// <param name="initialResultCount">Add a number of misses to frame header data for testing purposes.</param>
        public void SendFramesFromUser(int userId, int count, double startTime = 0, int initialResultCount = 0)
        {
            var frames = new List<LegacyReplayFrame>();

            int currentFrameIndex = userNextFrameDictionary[userId];
            int lastFrameIndex = currentFrameIndex + count - 1;

            var scoreProcessor = new ScoreProcessor(rulesetStore.GetRuleset(0)!.CreateInstance());

            for (int i = 0; i < initialResultCount; i++)
            {
                scoreProcessor.ApplyResult(new JudgementResult(new HitObject(), new Judgement())
                {
                    Type = HitResult.Miss,
                });
            }

            for (; currentFrameIndex <= lastFrameIndex; currentFrameIndex++)
            {
                // This is done in the next frame so that currentFrameIndex is updated to the correct value.
                if (frames.Count == FRAME_BUNDLE_SIZE)
                    flush();

                var buttonState = currentFrameIndex == lastFrameIndex ? ReplayButtonState.None : ReplayButtonState.Left1;
                frames.Add(new LegacyReplayFrame(currentFrameIndex * 100 + startTime, RNG.Next(0, 512), RNG.Next(0, 512), buttonState));
            }

            flush();

            userNextFrameDictionary[userId] = currentFrameIndex;

            void flush()
            {
                if (frames.Count == 0)
                    return;

                var bundle = new FrameDataBundle(new ScoreInfo
                {
                    Combo = currentFrameIndex,
                    TotalScore = (long)(currentFrameIndex * 123478 * RNG.NextDouble(0.99, 1.01)),
                    Accuracy = RNG.NextDouble(0.98, 1),
                    Statistics = scoreProcessor.Statistics.ToDictionary(),
                }, scoreProcessor, frames.ToArray());

                if (initialResultCount > 0)
                {
                    foreach (var f in frames)
                        f.Header = bundle.Header;
                }

                scoreProcessor.ResetFromReplayFrame(frames.Last());
                sendBundle(userId, bundle);

                frames.Clear();
            }
        }

        protected override async Task<bool> BeginPlayingInternal(long? scoreToken, SpectatorState state)
        {
            // Track the local user's playing beatmap ID.
            Debug.Assert(state.BeatmapID != null);
            userBeatmapDictionary[api.LocalUser.Value.Id] = state.BeatmapID.Value;
            userModsDictionary[api.LocalUser.Value.Id] = state.Mods.ToArray();

            await ((ISpectatorClient)this).UserBeganPlaying(api.LocalUser.Value.Id, state).ConfigureAwait(false);
            return true;
        }

        protected override Task SendFramesInternal(long? scoreToken, FrameDataBundle bundle)
        {
            FrameSendAttempts++;

            if (ShouldFailSendingFrames)
                return Task.FromException(new InvalidOperationException($"Intentional fail via {nameof(ShouldFailSendingFrames)}"));

            return ((ISpectatorClient)this).UserSentFrames(api.LocalUser.Value.Id, bundle);
        }

        protected override Task EndPlayingInternal(long? scoreToken, SpectatedUserState finalState) => ((ISpectatorClient)this).UserFinishedPlaying(api.LocalUser.Value.Id, new SpectatorState
        {
            BeatmapID = userBeatmapDictionary.GetValueOrDefault(api.LocalUser.Value.Id),
            Mods = userModsDictionary.GetValueOrDefault(api.LocalUser.Value.Id) ?? [],
            State = finalState,
        });

        protected override Task WatchUserInternal(int userId)
        {
            // When newly watching a user, the server sends the playing state immediately, and the
            // type!beat server follows it with every bundle of the session so far, so a late watcher
            // starts from the session's first frame.
            if (userBeatmapDictionary.ContainsKey(userId))
            {
                sendPlayingState(userId);

                if (userSessionBundles.TryGetValue(userId, out var session))
                {
                    foreach (var bundle in session)
                        ((ISpectatorClient)this).UserSentFrames(userId, bundle);
                }
            }

            return Task.CompletedTask;
        }

        protected override Task StopWatchingUserInternal(int userId) => Task.CompletedTask;

        private void sendPlayingState(int userId)
        {
            if (!isConnected.Value)
                return;

            ((ISpectatorClient)this).UserBeganPlaying(userId, new SpectatorState
            {
                BeatmapID = userBeatmapDictionary[userId],
                RulesetID = 0,
                Mods = userModsDictionary[userId],
                State = SpectatedUserState.Playing
            });
        }

        protected override Task DisconnectInternal()
        {
            // The server ends the session of a connection that is gone.
            userBeatmapDictionary.Remove(api.LocalUser.Value.Id);
            userModsDictionary.Remove(api.LocalUser.Value.Id);

            isConnected.Value = false;
            return Task.CompletedTask;
        }

        public override Task Reconnect()
        {
            isConnected.Value = true;
            return Task.CompletedTask;
        }
    }
}
