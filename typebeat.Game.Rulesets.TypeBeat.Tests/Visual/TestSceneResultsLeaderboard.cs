// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.MatrixExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Testing;
using osu.Framework.Utils;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The leaderboard on the results screen: where it goes after a play, and what a click on a row does.
    /// </summary>
    [TestFixture]
    public partial class TestSceneResultsLeaderboard : OsuManualInputManagerTestScene
    {
        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private ResultsLeaderboard leaderboard = null!;
        private ScoreInfo[] scores = null!;

        [TestCase(1)]
        [TestCase(3)]
        [TestCase(5)]
        [TestCase(30)]
        [TestCase(50)]
        public void GoesToThePlayAndOpensIt(int rank)
        {
            create(50);
            AddStep("present after the play", () => leaderboard.Present(scores[rank - 1], true, true));
            AddUntilStep("the top shows first", () => row(1)?.IsPresent == true && leaderboard.ScreenSpaceDrawQuad.Contains(row(1)!.ScreenSpaceDrawQuad.Centre));
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddAssert("its panel is open", () => leaderboard.OpenPanel?.Score == scores[rank - 1]);
            AddAssert("row in view", () => leaderboard.ScreenSpaceDrawQuad.Contains(row(rank)!.ScreenSpaceDrawQuad.TopLeft));
            AddAssert("panel in view", () => leaderboard.ScreenSpaceDrawQuad.Contains(leaderboard.OpenPanel!.ScreenSpaceDrawQuad.BottomRight));
        }

        [Test]
        public void ScrollingAwayLeavesThePanelClosed()
        {
            create(50);
            AddStep("present after the play", () => leaderboard.Present(scores[49], true, true));
            AddUntilStep("the list is on its way", () => row(1)?.IsPresent == true && !leaderboard.ScreenSpaceDrawQuad.Contains(row(1)!.ScreenSpaceDrawQuad.Centre));
            AddStep("scroll", () =>
            {
                InputManager.MoveMouseTo(leaderboard);
                InputManager.ScrollVerticalBy(1);
            });
            AddAssert("settled", () => leaderboard.IsSettled);
            AddWaitStep("wait", 5);
            AddAssert("nothing is open", () => leaderboard.OpenPanel == null);
        }

        [Test]
        public void ScrollsPastTheGapToThePlay()
        {
            create(51);
            AddStep("last one is 127th", () =>
            {
                scores[50].Position = 127;
                leaderboard.PersonalBest = (scores[50], 400);
                leaderboard.Present(scores[50], true, true);
            });
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddAssert("at the end of the list", () => leaderboard.IsScrolledToEnd);
            AddAssert("its panel is open", () => leaderboard.OpenPanel?.Score == scores[50]);
            AddAssert("the play is all in view", () => leaderboard.ScreenSpaceDrawQuad.Contains(row(51)!.ScreenSpaceDrawQuad.TopLeft) && leaderboard.ScreenSpaceDrawQuad.Contains(row(51)!.ScreenSpaceDrawQuad.BottomRight));
        }

        [Test]
        public void AnOpenedScoreStartsInTheMiddle()
        {
            create(50);
            AddStep("present", () => leaderboard.Present(scores[29], false, false));
            AddUntilStep("the score shows", () => row(30)?.IsPresent == true);
            AddWaitStep("wait", 2);
            AddAssert("in the middle", () => isInTheMiddle(30));
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddAssert("nothing is open", () => leaderboard.OpenPanel == null);
        }

        [Test]
        public void MenuOfARowHasTheUsualSize([Values] bool personalBest)
        {
            int rank = personalBest ? 51 : 30;

            create(51);
            AddStep("present", () =>
            {
                scores[50].Position = 127;
                leaderboard.PersonalBest = (scores[50], 400);
                leaderboard.ShowReplay = _ => { };
                leaderboard.Present(scores[rank - 1], false, false);
            });
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddStep("right click", () =>
            {
                InputManager.MoveMouseTo(row(rank)!);
                InputManager.Click(MouseButton.Right);
            });
            AddUntilStep("a menu is open", () => leaderboard.ChildrenOfType<OsuContextMenu>().Any(m => m.State == MenuState.Open));
            AddAssert("not enlarged", () => leaderboard.ChildrenOfType<OsuContextMenu>().Single(m => m.State == MenuState.Open).DrawInfo.Matrix.ExtractScale().X,
                () => Is.EqualTo(leaderboard.DrawInfo.Matrix.ExtractScale().X).Within(0.01f));
        }

        [Test]
        public void OnePanelIsOpenAtATime()
        {
            create(50);
            AddStep("present", () => leaderboard.Present(scores[29], false, false));
            AddUntilStep("settled", () => leaderboard.IsSettled);

            click(30);
            AddUntilStep("its panel is open", () => leaderboard.OpenPanel?.Score == scores[29]);
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddAssert("all in view", () => leaderboard.ScreenSpaceDrawQuad.Contains(leaderboard.OpenPanel!.ScreenSpaceDrawQuad.BottomRight));

            click(29);
            AddAssert("the other is open", () => leaderboard.OpenPanel?.Score == scores[28]);
            AddAssert("and selected", () => leaderboard.SelectedScore.Value == scores[28]);
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddUntilStep("the first is closed", () => leaderboard.ChildrenOfType<ScorePanel>().Single(p => p.Score == scores[29]).Parent!.DrawHeight == 0);

            click(29);
            AddAssert("none is open", () => leaderboard.OpenPanel == null);
            AddAssert("back to the score of the screen", () => leaderboard.SelectedScore.Value == scores[29]);
        }

        [Test]
        public void StatisticsOpenTheSelectedScore([Values] bool beforeTheScores)
        {
            create(20);
            AddStep("select", () => leaderboard.SelectedScore.Value = scores[4]);

            if (beforeTheScores)
                AddStep("open the statistics", () => leaderboard.Isolate());

            AddStep("present", () => leaderboard.Present(scores[4], true, true));

            if (!beforeTheScores)
            {
                AddUntilStep("settled", () => leaderboard.IsSettled);
                AddStep("open the statistics", () => leaderboard.Isolate());
            }

            AddUntilStep("the score is open", () => leaderboard.OpenPanel?.Score == scores[4]);
            AddUntilStep("at the top, alone", () => row(5)!.ScreenSpaceDrawQuad.TopLeft.Y - leaderboard.ScreenSpaceDrawQuad.TopLeft.Y < row(5)!.ScreenSpaceDrawQuad.Height
                                                    && leaderboard.ChildrenOfType<BeatmapLeaderboardScore>().Where(r => r.Score != scores[4]).All(r => r.Parent!.Parent!.Parent!.Alpha == 0));

            AddStep("close the statistics", () => leaderboard.Restore());
            AddUntilStep("the others are back", () => leaderboard.IsSettled && leaderboard.ChildrenOfType<BeatmapLeaderboardScore>().All(r => r.Parent!.Parent!.Parent!.Alpha == 1));
            AddAssert("the score is still open", () => leaderboard.OpenPanel?.Score == scores[4]);
        }

        private void create(int count) => AddStep("create", () =>
        {
            scores = Enumerable.Range(1, count).Select(i => new ScoreInfo(new BeatmapInfo { Ruleset = new TypeBeatRuleset().RulesetInfo }, new TypeBeatRuleset().RulesetInfo)
            {
                OnlineID = i,
                User = new APIUser { Id = 1000 + i, Username = $"Player {i}" },
                TotalScore = 1_000_000 - i * 1000,
                Accuracy = 0.95,
                Position = i,
                Date = DateTimeOffset.Now,
                Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 100 },
            }).ToArray();

            Child = leaderboard = new ResultsLeaderboard { RelativeSizeAxes = Axes.Both };
            leaderboard.AddScores(scores);
        });

        private BeatmapLeaderboardScore? row(int rank) => leaderboard.ChildrenOfType<BeatmapLeaderboardScore>().SingleOrDefault(r => r.Score == scores[rank - 1]);

        private bool isInTheMiddle(int rank) => Precision.AlmostEquals(row(rank)!.ScreenSpaceDrawQuad.Centre.Y, leaderboard.ScreenSpaceDrawQuad.Centre.Y, 2);

        private void click(int rank) => AddStep($"click #{rank}", () =>
        {
            InputManager.MoveMouseTo(row(rank)!);
            InputManager.Click(MouseButton.Left);
        });
    }
}
