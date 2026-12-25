// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Metadata;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets;
using typebeat.Game.Scoring;
using Realms;

namespace typebeat.Game.Screens.Spectate
{
    /// <summary>
    /// A <see cref="OsuScreen"/> which spectates one or more users.
    /// </summary>
    public abstract partial class SpectatorScreen : OsuScreen
    {
        protected IReadOnlyList<int> Users => users;

        private readonly List<int> users = new List<int>();

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        [Resolved]
        private SpectatorClient spectatorClient { get; set; } = null!;

        [Resolved]
        private MetadataClient metadataClient { get; set; } = null!;

        [Resolved]
        private UserLookupCache userLookupCache { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private readonly IBindableDictionary<int, SpectatorState> userStates = new BindableDictionary<int, SpectatorState>();

        private readonly Dictionary<int, APIUser> userMap = new Dictionary<int, APIUser>();
        private readonly Dictionary<int, SpectatorGameplayState> gameplayStates = new Dictionary<int, SpectatorGameplayState>();

        /// <summary>
        /// Each user whose play has been resolved to a local beatmap but not started yet, because the
        /// stream has not delivered its first frame (see <see cref="tryStartGameplay"/>).
        /// </summary>
        private readonly Dictionary<int, PendingStart> pendingStarts = new Dictionary<int, PendingStart>();

        private IDisposable? realmSubscription;
        private IDisposable? userWatchToken;

        /// <summary>
        /// Creates a new <see cref="SpectatorScreen"/>.
        /// </summary>
        /// <param name="users">The users to spectate.</param>
        protected SpectatorScreen(params int[] users)
        {
            this.users.AddRange(users);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            userWatchToken = metadataClient.BeginWatchingUserPresence();

            userLookupCache.GetUsersAsync(users.ToArray()).ContinueWith(task => Schedule(() =>
            {
                var foundUsers = task.GetResultSafely();

                foreach (var u in foundUsers)
                {
                    if (u == null)
                        continue;

                    userMap[u.Id] = u;
                }

                spectatorClient.OnNewFrames += onNewFrames;

                userStates.BindTo(spectatorClient.WatchedUserStates);
                userStates.BindCollectionChanged(onUserStatesChanged);

                // A user watched elsewhere already has a state. An ended play is not this screen's to end: it is the last one,
                // and the next is still to come.
                foreach ((int id, var state) in userStates)
                {
                    if (state.State == SpectatedUserState.Playing)
                        onUserStateChanged(id, state);
                }

                realmSubscription = realm.RegisterForNotifications(
                    realm => realm.All<BeatmapSetInfo>().Where(s => !s.DeletePending), beatmapsChanged);

                foreach ((int id, var _) in userMap)
                    spectatorClient.WatchUser(id);
            }));
        }

        private void beatmapsChanged(IRealmCollection<BeatmapSetInfo> items, ChangeSet? changes)
        {
            if (changes?.InsertedIndices == null) return;

            foreach (int c in changes.InsertedIndices) beatmapUpdated(items[c]);
        }

        private void beatmapUpdated(BeatmapSetInfo beatmapSet)
        {
            foreach ((int userId, _) in userMap)
            {
                if (!userStates.TryGetValue(userId, out var userState))
                    continue;

                // Only a play in progress is started: a finished one would be watched from its stream
                // with no end to it.
                if (userState.State != SpectatedUserState.Playing)
                    continue;

                if (beatmapSet.Beatmaps.Any(b => b.OnlineID == userState.BeatmapID))
                    startGameplay(userId);
            }
        }

        private void onUserStatesChanged(object? sender, NotifyDictionaryChangedEventArgs<int, SpectatorState> e)
        {
            switch (e.Action)
            {
                case NotifyDictionaryChangedAction.Add:
                case NotifyDictionaryChangedAction.Replace:
                    foreach ((int userId, SpectatorState state) in e.NewItems.AsNonNull())
                        onUserStateChanged(userId, state);
                    break;
            }
        }

        private void onUserStateChanged(int userId, SpectatorState newState)
        {
            if (newState.RulesetID == null || newState.BeatmapID == null)
                return;

            if (!userMap.ContainsKey(userId))
                return;

            pendingStarts.Remove(userId);

            switch (newState.State)
            {
                case SpectatedUserState.Playing:
                    // The play being watched, if any, is an earlier session now. Its end has already come
                    // (and the watcher, who plays from the song's start, may still be finishing it), or
                    // never will: either way the end of THIS session must not reach it.
                    gameplayStates.Remove(userId);

                    OnNewPlayingUserState(userId, newState);
                    startGameplay(userId);
                    break;

                case SpectatedUserState.Passed:
                    markReceivedAllFrames(userId);
                    PassGameplay(userId);
                    break;

                case SpectatedUserState.Failed:
                    failGameplay(userId);
                    break;

                case SpectatedUserState.Quit:
                    quitGameplay(userId);
                    break;
            }
        }

        /// <summary>
        /// Resolve a play in progress to the local copy of its beatmap, then start it once its stream
        /// has delivered the session's first frame (<see cref="tryStartGameplay"/>).
        /// </summary>
        /// <remarks>
        /// Upstream resolves the beatmap by its online id alone. type!beat checks the local copy against
        /// the server's checksum first: the watcher's engine judges the player's keystrokes against the
        /// lyrics and timing of the copy it loaded, so an outdated or locally modified copy would
        /// re-judge the same keystrokes into a different play, with no sign of it. Such a copy is not
        /// played (<see cref="OnLocalBeatmapOutdated"/> is told, so the screen can offer the update),
        /// exactly as a missing one is not, and the download landing starts the play
        /// (<see cref="beatmapUpdated"/>). The server is asked each time, not <see cref="BeatmapLookupCache"/>:
        /// that keeps its first answer for as long as the game runs, and the map may have been updated
        /// since. When the lookup fails the copy is held to the online version
        /// this client last recorded for it (<see cref="BeatmapInfo.MatchesOnlineVersion"/>).
        /// </remarks>
        private void startGameplay(int userId)
        {
            Debug.Assert(userMap.ContainsKey(userId));

            var spectatorState = userStates[userId];

            pendingStarts.Remove(userId);

            var resolvedRuleset = rulesets.AvailableRulesets.FirstOrDefault(r => r.OnlineID == spectatorState.RulesetID)?.CreateInstance();
            if (resolvedRuleset == null)
                return;

            Debug.Assert(spectatorState.BeatmapID != null);
            int beatmapId = spectatorState.BeatmapID.Value;

            var lookup = new GetBeatmapsRequest(new[] { beatmapId });

            api.PerformAsync(lookup).ContinueWith(_ => Schedule(() =>
            {
                // The user's state moved on (they quit, or began another play) while this was looked up.
                if (!isCurrentState(userId, spectatorState))
                    return;

                string? onlineChecksum = lookup.Response?.Beatmaps?.FirstOrDefault(b => b.OnlineID == beatmapId)?.Checksum;

                var resolvedBeatmap = string.IsNullOrEmpty(onlineChecksum)
                    ? beatmaps.QueryBeatmap($@"{nameof(BeatmapInfo.OnlineID)} == $0 AND ({nameof(BeatmapInfo.LastOnlineUpdate)} == nil OR {nameof(BeatmapInfo.MD5Hash)} == {nameof(BeatmapInfo.OnlineMD5Hash)})", beatmapId)
                    : beatmaps.QueryBeatmap($@"{nameof(BeatmapInfo.OnlineID)} == $0 AND {nameof(BeatmapInfo.MD5Hash)} == $1", beatmapId, onlineChecksum);

                if (resolvedBeatmap == null)
                {
                    var outdatedCopy = beatmaps.QueryBeatmap(b => b.OnlineID == beatmapId);

                    if (outdatedCopy != null)
                    {
                        Logger.Log($"Not spectating user {userId} on beatmap {beatmapId}: the local copy differs from the server's.");
                        OnLocalBeatmapOutdated(userId, outdatedCopy);
                    }

                    return;
                }

                pendingStarts[userId] = new PendingStart(spectatorState, resolvedRuleset, resolvedBeatmap);
                tryStartGameplay(userId);
            }));
        }

        private bool isCurrentState(int userId, SpectatorState state)
            => userMap.ContainsKey(userId) && userStates.TryGetValue(userId, out var current) && ReferenceEquals(current, state);

        private void onNewFrames(int userId, FrameDataBundle bundle)
        {
            if (pendingStarts.ContainsKey(userId))
                tryStartGameplay(userId);
        }

        /// <summary>
        /// Start a resolved play, once its stream has delivered its first frame, and only if the
        /// ruleset can judge a stream that opens with that frame.
        /// </summary>
        /// <remarks>
        /// Upstream starts the moment the playing state arrives and plays whatever frames come. A
        /// type!beat stream that does not open with the session's header frames was picked up part-way
        /// (its player's connection dropped and came back mid-play, which the server takes for a new
        /// session), and playing it would show a score the player never had
        /// (<see cref="Rulesets.Ruleset.CanSpectateFrom"/>). Such a session is not started at all; the
        /// screen keeps waiting, for the user's next play. Waiting for the first frame costs nothing:
        /// the watcher plays from the song's start either way, and until a frame arrives it would only
        /// sit on a stalled clock.
        /// </remarks>
        private void tryStartGameplay(int userId)
        {
            if (!pendingStarts.TryGetValue(userId, out var pending))
                return;

            if (!isCurrentState(userId, pending.State))
            {
                pendingStarts.Remove(userId);
                return;
            }

            IReadOnlyList<LegacyReplayFrame> frames = spectatorClient.GetReceivedFrames(userId);

            if (frames.Count == 0)
                return;

            pendingStarts.Remove(userId);

            if (!pending.Ruleset.CanSpectateFrom(frames[0]))
            {
                Logger.Log($"Not spectating user {userId}'s current play: its stream does not open with the session's first frame.");
                return;
            }

            var user = userMap[userId];

            var score = new Score
            {
                ScoreInfo = new ScoreInfo
                {
                    BeatmapInfo = pending.Beatmap,
                    User = user,
                    Mods = pending.State.Mods.Select(m => m.ToMod(pending.Ruleset)).ToArray(),
                    Ruleset = pending.Ruleset.RulesetInfo,
                },
                Replay = new Replay { HasReceivedAllFrames = false },
            };

            var gameplayState = new SpectatorGameplayState(score, pending.Ruleset, beatmaps.GetWorkingBeatmap(pending.Beatmap), frames);

            gameplayStates[userId] = gameplayState;
            StartGameplay(userId, gameplayState);
        }

        private sealed record PendingStart(SpectatorState State, Ruleset Ruleset, BeatmapInfo Beatmap);

        /// <summary>
        /// Marks an existing gameplay session as received all frames.
        /// </summary>
        private void markReceivedAllFrames(int userId)
        {
            if (gameplayStates.TryGetValue(userId, out var gameplayState))
                gameplayState.Score.Replay.HasReceivedAllFrames = true;
        }

        private void failGameplay(int userId)
        {
            if (!userMap.ContainsKey(userId))
                return;

            if (!gameplayStates.ContainsKey(userId))
                return;

            markReceivedAllFrames(userId);

            gameplayStates.Remove(userId);
            FailGameplay(userId);
        }

        private void quitGameplay(int userId)
        {
            if (!userMap.ContainsKey(userId))
                return;

            if (!gameplayStates.ContainsKey(userId))
                return;

            markReceivedAllFrames(userId);

            gameplayStates.Remove(userId);
            QuitGameplay(userId);
        }

        /// <summary>
        /// Invoked when a spectated user's state has changed to a new state indicating the player is currently playing.
        /// Thread safety is not guaranteed, so this should be scheduled as required.
        /// </summary>
        /// <param name="userId">The user whose state has changed.</param>
        /// <param name="spectatorState">The new state.</param>
        protected abstract void OnNewPlayingUserState(int userId, SpectatorState spectatorState);

        /// <summary>
        /// Invoked when a spectated user's play is not started because the local copy of its beatmap
        /// differs from the server's (outdated, or locally modified).
        /// </summary>
        /// <param name="userId">The user whose play was not started.</param>
        /// <param name="localCopy">The local copy that does not match.</param>
        protected virtual void OnLocalBeatmapOutdated(int userId, BeatmapInfo localCopy) { }

        /// <summary>
        /// Starts gameplay for a user.
        /// Thread safety is not guaranteed, so this should be scheduled as required.
        /// </summary>
        /// <param name="userId">The user to start gameplay for.</param>
        /// <param name="spectatorGameplayState">The gameplay state.</param>
        protected abstract void StartGameplay(int userId, SpectatorGameplayState spectatorGameplayState);

        /// <summary>
        /// Fired when a user passes gameplay.
        /// </summary>
        /// <param name="userId">The user which passed.</param>
        protected virtual void PassGameplay(int userId) { }

        /// <summary>
        /// Quits gameplay for a user.
        /// Thread safety is not guaranteed, so this should be scheduled as required.
        /// </summary>
        /// <param name="userId">The user to quit gameplay for.</param>
        protected abstract void QuitGameplay(int userId);

        /// <summary>
        /// Fails gameplay for a user.
        /// Thread safety is not guaranteed, so this should be scheduled as required.
        /// </summary>
        /// <param name="userId">The user to fail gameplay for.</param>
        protected abstract void FailGameplay(int userId);

        /// <summary>
        /// Stops spectating a user.
        /// </summary>
        /// <param name="userId">The user to stop spectating.</param>
        protected void RemoveUser(int userId)
        {
            if (!userStates.ContainsKey(userId))
                return;

            quitGameplay(userId);

            users.Remove(userId);
            userMap.Remove(userId);

            spectatorClient.StopWatchingUser(userId);
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (spectatorClient.IsNotNull())
            {
                spectatorClient.OnNewFrames -= onNewFrames;

                foreach ((int userId, var _) in userMap)
                    spectatorClient.StopWatchingUser(userId);
            }

            realmSubscription?.Dispose();
            userWatchToken?.Dispose();
        }
    }
}
