// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Rulesets;
using typebeat.Game.Scoring;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public partial class ResultsScreen : RankedPlaySubScreen
    {
        public override LocalisableString StageHeading => RankedPlayStrings.Results;

        public override bool ShowBeatmapBackground => true;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private ScoreManager scoreManager { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        [Resolved]
        private RankedPlayMatchInfo matchInfo { get; set; } = null!;

        [Resolved]
        private BeatmapLookupCache beatmapLookupCache { get; set; } = null!;

        [Resolved]
        private IBindable<WorkingBeatmap> globalBeatmap { get; set; } = null!;

        [Resolved]
        private IBindable<RulesetInfo> globalRuleset { get; set; } = null!;

        [Resolved]
        private UserLookupCache userLookupCache { get; set; } = null!;

        private LoadingSpinner loadingSpinner = null!;
        private MainPanel? mainPanel;

        [BackgroundDependencyLoader]
        private void load()
        {
            CornerPieceVisibility.Value = Visibility.Hidden;

            AddRangeInternal(new Drawable[]
            {
                loadingSpinner = new LoadingSpinner
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre
                },
            });
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            loadingSpinner.Show();

            // Joining after the song started skips the screen which normally selects the beatmap.
            if (Client.Room != null && globalBeatmap.Value.BeatmapInfo.OnlineID != Client.Room.CurrentPlaylistItem.BeatmapID)
                SelectCurrentBeatmap();

            fetchFinalScores().FireAndForget();
        }

        private async Task fetchFinalScores()
        {
            try
            {
                if (Client.Room == null)
                    return;

                int beatmapId = Client.Room.CurrentPlaylistItem.BeatmapID;
                int[] playerIds = matchInfo.PlayerIds;
                int[] opponentIds = matchInfo.OpponentIds;
                RankedPlayDamageInfo playerDamage = matchInfo.Player.DamageInfo!;
                RankedPlayDamageInfo opponentDamage = matchInfo.Opponent.DamageInfo!;

                TaskCompletionSource<List<MultiplayerScore>> scoreLookup = new TaskCompletionSource<List<MultiplayerScore>>();

                var request = new IndexPlaylistScoresRequest(Client.Room.RoomID, Client.Room.Settings.PlaylistItemId);

                request.Success += req => scoreLookup.SetResult(req.Scores);
                request.Failure += scoreLookup.SetException;

                api.Queue(request);

                List<MultiplayerScore> apiScores = await scoreLookup.Task.ConfigureAwait(false);

                ScoreInfo[] scores = apiScores.Select(s => s.CreateScoreInfo(scoreManager, rulesets, globalBeatmap.Value.BeatmapInfo)).ToArray();

                Debug.Assert(scores.Length <= playerIds.Length + opponentIds.Length);

                APIUser?[] users = await userLookupCache.GetUsersAsync([..playerIds, ..opponentIds]).ConfigureAwait(false);

                ScoreInfo getScore(int userId) => scores.SingleOrDefault(s => s.UserID == userId) ?? new ScoreInfo
                {
                    Rank = ScoreRank.F,
                    Ruleset = globalRuleset.Value,
                    User = users.FirstOrDefault(u => u?.Id == userId) ?? APIUser.UnknownUser(userId)
                };

                // Should complete instantaneously due to prior lookups.
                APIBeatmap beatmap = (await beatmapLookupCache.GetBeatmapAsync(beatmapId).ConfigureAwait(false))!;

                Schedule(() =>
                {
                    LoadComponentAsync(new MainPanel
                    {
                        RelativeSizeAxes = Axes.Both,
                        // A little bit of room for the countdown timer...
                        Margin = new MarginPadding { Top = 45 },
                        PlayerScores = playerIds.Select(getScore).ToArray(),
                        OpponentScores = opponentIds.Select(getScore).ToArray(),
                        PlayerDamageInfo = playerDamage,
                        OpponentDamageInfo = opponentDamage,
                        Beatmap = beatmap,
                    }, loaded =>
                    {
                        AddInternal(loaded);
                        mainPanel = loaded;
                    });
                });
            }
            catch (Exception e)
            {
                Logger.Error(e, "Failed to load scores for playlist item.");
                throw;
            }
            finally
            {
                Scheduler.Add(() => loadingSpinner.Hide());
            }
        }

        public override void OnExiting(RankedPlaySubScreen? next)
        {
            mainPanel?.StopAllSamples();
            base.OnExiting(next);
        }
    }
}
