// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Online.Placeholders;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The leaderboard of an open song select follows signing in and out: the player's own score is only on it with a login, and some of
    /// its scopes ask for one.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectLeaderboardLogin : ScreenTestScene
    {
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        // One on this scene's API.
        [Cached]
        private readonly LeaderboardManager leaderboardManager = new LeaderboardManager();

        private DummyAPIAccess dummyAPI => (DummyAPIAccess)API;

        private OsuScreen songSelect = null!;

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(beatmapStore);
            Add(leaderboardManager);
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("answer for scores", () => dummyAPI.HandleRequest = request =>
            {
                if (request is not GetScoresRequest scores)
                    return false;

                scores.TriggerSuccess(new APIScoresCollection
                {
                    ScoresCount = 2,
                    Scores = new List<SoloScoreInfo> { score(1, 50), score(2, DummyAPIAccess.DUMMY_USER_ID) },
                    UserScore = dummyAPI.IsLoggedIn ? new APIScoreWithPosition { Position = 2, Score = score(2, DummyAPIAccess.DUMMY_USER_ID) } : null!,
                });
                return true;
            });

            AddStep("a ranked map", () => realm.Write(r =>
            {
                if (r.All<BeatmapSetInfo>().Any(s => s.OnlineID == 7000))
                    return;

                var set = new BeatmapSetInfo { OnlineID = 7000, Status = BeatmapOnlineStatus.Ranked };
                set.Beatmaps.Add(new BeatmapInfo(r.Find<RulesetInfo>("typebeat")!, new BeatmapDifficulty(), new BeatmapMetadata { Title = "login", Artist = "test" })
                {
                    OnlineID = 70000,
                    Status = BeatmapOnlineStatus.Ranked,
                    BeatmapSet = set,
                });
                r.Add(set);
            }));
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("nothing to answer", () =>
            {
                dummyAPI.HandleRequest = null;
                config.SetValue(OsuSetting.BeatmapDetailTab, BeatmapDetailTab.Local);
            });
        }

        [Test]
        public void TestBoardFollowsTheLogin([Values] bool classic, [Values(BeatmapDetailTab.Friends, BeatmapDetailTab.Global)] BeatmapDetailTab scope)
        {
            AddStep("signed out", () =>
            {
                dummyAPI.SessionVerificationMethod = null;
                dummyAPI.Logout();
            });
            openSongSelect(classic, scope);
            AddUntilStep("the board of a guest", () => isGuestBoard(scope));

            AddStep("sign in", () => dummyAPI.Login("player", "password"));
            AddUntilStep("nothing asks to sign in", signInShown, () => Is.False);
            AddUntilStep("the player's own score is on it", ownScores, () => Is.EqualTo(1));

            LeaderboardScores? shown = null;
            double back = 0;
            AddStep("lose the connection", () =>
            {
                shown = leaderboardManager.Scores.Value;
                dummyAPI.SetState(APIState.Failing);
            });
            AddWaitStep("wait", 3);
            AddStep("it comes back", () =>
            {
                dummyAPI.SetState(APIState.Online);
                back = Time.Current;
            });
            AddUntilStep("wait a second", () => Time.Current - back > 1000);
            AddAssert("the board was left alone", () => leaderboardManager.Scores.Value, () => Is.SameAs(shown));

            AddStep("sign out", () => dummyAPI.Logout());
            AddUntilStep("the board of a guest again", () => isGuestBoard(scope));
        }

        /// <summary>The country and team boards are gone; a settings file can still name them.</summary>
        [Test]
        public void TestABoardThatIsGoneFallsBackToGlobal([Values] bool classic, [Values(BeatmapDetailTab.Country, BeatmapDetailTab.Team)] BeatmapDetailTab scope)
        {
            openSongSelect(classic, scope);
            AddUntilStep("the global board", rows, () => Is.EqualTo(2));
            AddAssert("asked for as such", () => leaderboardManager.CurrentCriteria?.Scope, () => Is.EqualTo(BeatmapLeaderboardScope.Global));
        }

        [Test]
        public void TestSelectedModsOnlyFiltersTheLocalScores()
        {
            AddStep("\"Selected mods\" on", () => config.SetValue(OsuSetting.BeatmapDetailModsFilter, true));
            openSongSelect(true, BeatmapDetailTab.Global);
            AddUntilStep("the global board", rows, () => Is.EqualTo(2));
            AddAssert("it cannot be used there", () => !selectedMods().Active.Value && !selectedMods().Enabled.Value);

            AddStep("local scores", () => scope().Value = BeatmapLeaderboardScope.Local);
            AddUntilStep("it is on there", () => selectedMods().Active.Value && selectedMods().Enabled.Value);
            AddUntilStep("it filters", () => leaderboardManager.CurrentCriteria?.ExactMods, () => Is.Not.Null);

            AddStep("global scores", () => scope().Value = BeatmapLeaderboardScope.Global);
            AddUntilStep("the global board", rows, () => Is.EqualTo(2));
            AddAssert("the setting was left alone", () => config.Get<bool>(OsuSetting.BeatmapDetailModsFilter));
            AddStep("\"Selected mods\" off", () => config.SetValue(OsuSetting.BeatmapDetailModsFilter, false));

            ShearedToggleButton selectedMods() => songSelect.ChildrenOfType<Classic.BeatmapDetailsArea.Header>().Single().ChildrenOfType<ShearedToggleButton>().Single();
            Bindable<BeatmapLeaderboardScope> scope() => songSelect.ChildrenOfType<ShearedDropdown<BeatmapLeaderboardScope>>().Single().Current;
        }

        private void openSongSelect(bool classic, BeatmapDetailTab scope)
        {
            AddStep("open song select", () =>
            {
                config.SetValue(OsuSetting.BeatmapDetailTab, scope);
                LoadScreen(songSelect = classic ? new Classic.SoloSongSelect() : new SoloSongSelect());
            });
            AddUntilStep("a map is selected", () => songSelect.IsLoaded && !Beatmap.IsDefault);
        }

        private bool isGuestBoard(BeatmapDetailTab scope) => ownScores() == 0 && (scope == BeatmapDetailTab.Global ? rows() == 2 : signInShown());

        private bool signInShown() => songSelect.ChildrenOfType<LoginPlaceholder>().Any(p => p.LifetimeEnd == double.MaxValue);

        private int rows() => list<BeatmapLeaderboardScore>().Length + list<Classic.BeatmapLeaderboardScore>().Length;

        private int ownScores() => list<BeatmapLeaderboardScore>().Count(s => s.Highlight == BeatmapLeaderboardScore.HighlightType.Own)
                                   + list<Classic.BeatmapLeaderboardScore>().Count(s => s.Highlight == Classic.BeatmapLeaderboardScore.HighlightType.Own);

        /// <summary>
        /// The scores in the list, without the ones on their way out and the personal best under it.
        /// </summary>
        private T[] list<T>()
            where T : Drawable
            => songSelect.ChildrenOfType<T>().Where(s => s.LifetimeEnd == double.MaxValue && s.FindClosestParent<OsuScrollContainer>() != null).ToArray();

        private static SoloScoreInfo score(int id, int user) => new SoloScoreInfo
        {
            ID = (ulong)id,
            UserID = user,
            User = new APIUser { Id = user, Username = $"user {user}" },
            TotalScore = 1000000 - id,
            Accuracy = 0.9,
            MaxCombo = 10,
            Passed = true,
            Rank = ScoreRank.A,
            EndedAt = DateTimeOffset.Now,
            Mods = Array.Empty<APIMod>(),
            Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 10 },
            MaximumStatistics = new Dictionary<HitResult, int> { [HitResult.Great] = 10 },
        };
    }
}
