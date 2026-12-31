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
using osuTK;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Ranking;
using typebeat.Game.Screens.Select;
using typebeat.Game.Skinning;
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
        public void GoesToThePlayAndShowsItsDetails(int rank)
        {
            var buildUps = new List<Vector2>();

            create(50);
            AddStep("present after the play", () =>
            {
                leaderboard.DetailsBuildingUp = buildUps.Add;
                leaderboard.Present(scores[rank - 1], true, true);
            });
            AddUntilStep("the top shows first", () => row(1)?.IsPresent == true && leaderboard.ScreenSpaceDrawQuad.Contains(row(1)!.ScreenSpaceDrawQuad.Centre));
            AddUntilStep("its details show", () => leaderboard.ShownDetails?.Score == scores[rank - 1]);
            AddUntilStep("all of them", () => leaderboard.IsAtRest);
            AddAssert("and no score", () => !scores.Any(isVisible));
            AddAssert("they came out of the middle", () => buildUps.Count == 1 && Vector2.Distance(buildUps[0], leaderboard.ShownDetails!.PictureScreenSpaceCentre) < 1);
        }

        [Test]
        public void TheListStaysWithoutDetails()
        {
            create(50);
            AddStep("present after the play", () => leaderboard.Present(scores[29], true, false));
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddWaitStep("wait", 5);
            AddAssert("the score is in the middle", () => isInTheMiddle(30));
            AddAssert("without details", () => leaderboard.IsAtRest && leaderboard.ShownDetails == null);
        }

        [Test]
        public void ScrollingAwayShowsNoDetails()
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
            AddAssert("no details", () => leaderboard.ShownDetails == null);
        }

        [Test]
        public void ScrollsPastTheGapToThePlay()
        {
            create(51);
            AddStep("last one is 127th", () =>
            {
                scores[50].Position = 127;
                leaderboard.PersonalBest = (scores[50], 400);
                leaderboard.Present(scores[50], true, false);
            });
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddAssert("at the end of the list", () => leaderboard.IsScrolledToEnd);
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
            AddAssert("no details", () => leaderboard.ShownDetails == null);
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
        public void AClickShowsDetailsRightAway()
        {
            create(50);
            AddStep("present", () => leaderboard.Present(scores[29], false, false));
            AddUntilStep("settled", () => leaderboard.IsSettled);

            click(29);
            AddUntilStep("its details show", () => leaderboard.ShownDetails?.IsAtRest == true);
            AddAssert("they are the ones of the score", () => leaderboard.ShownDetails!.Score == scores[28]);
            AddAssert("and it is selected", () => leaderboard.SelectedScore.Value == scores[28]);
            AddAssert("no score shows", () => !scores.Any(isVisible));

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the next one's show", () => leaderboard.ShownDetails?.IsAtRest == true && leaderboard.ShownDetails.Score == scores[29]);
            AddUntilStep("and only those", () => leaderboard.ChildrenOfType<ScoreDetails>().Count(d => d.IsPresent) == 1);

            AddStep("press left", () => InputManager.Key(Key.Left));
            AddUntilStep("the first one's show", () => leaderboard.ShownDetails?.IsAtRest == true && leaderboard.ShownDetails.Score == scores[28]);

            AddStep("click the picture", () =>
            {
                InputManager.MoveMouseTo(leaderboard.ShownDetails!.PictureScreenSpaceCentre);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("the list is back", () => leaderboard.IsSettled);
            AddAssert("with the score of the screen", () => leaderboard.SelectedScore.Value == scores[29]);
            assertListIsBack(29);
        }

        /// <param name="rank">The one the user has opened.</param>
        /// <param name="late">Whether the others only come in once its details show.</param>
        [Test]
        public void StartsWithTheDetailsOfAScore([Values(1, 30, 51)] int rank, [Values] bool late)
        {
            bool sawRow = false;

            create(51, rank);
            AddStep("present", () =>
            {
                sawRow = false;
                leaderboard.Parent!.OnUpdate += look;
                leaderboard.PresentDetails(scores[rank - 1]);

                if (!late)
                    addTheOthers();
            });
            AddUntilStep("its details show", () => leaderboard.ShownDetails?.IsAtRest == true && leaderboard.ShownDetails.Score == scores[rank - 1]);

            if (late)
                AddStep("the others come in", addTheOthers);

            AddUntilStep("all rows are there", () => leaderboard.ChildrenOfType<BeatmapLeaderboardScore>().Count() == 51);
            AddWaitStep("wait", 3);
            AddStep("stop looking", () => leaderboard.Parent!.OnUpdate -= look);
            AddAssert("no row has shown", () => !sawRow);
            AddAssert("still the same details", () => leaderboard.ShownDetails?.IsAtRest == true && leaderboard.ChildrenOfType<ScoreDetails>().Count() == 1);

            AddStep("scroll", () =>
            {
                InputManager.MoveMouseTo(leaderboard);
                InputManager.ScrollVerticalBy(1);
            });
            AddUntilStep("the score is in view", () => isVisible(scores[rank - 1]) && leaderboard.ScreenSpaceDrawQuad.Contains(row(rank)!.ScreenSpaceDrawQuad.Centre));
            AddUntilStep("the details are gone", () => !leaderboard.ChildrenOfType<ScoreDetails>().Any(d => d.IsPresent && d.HasPicture));
            AddAssert("the row has its picture", () => row(rank)!.Picture!.Alpha == 1);
            AddAssert("the user's best has its place above it", () => leaderboard.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString().Contains("127") && t.Text.ToString().Contains("400")));

            void addTheOthers()
            {
                scores[50].Position = 127;
                leaderboard.PersonalBest = (scores[50], 400);
                leaderboard.AddScores(scores);
            }

            void look(Drawable _) => sawRow |= scores.Any(isVisible);
        }

        [Test]
        public void GoesThroughTheDetailsFasterThanTheyLoad()
        {
            bool sawRow = false, sawNothing = false;

            create(50);
            AddStep("present", () => leaderboard.Present(scores[9], false, false));
            AddUntilStep("settled", () => leaderboard.IsSettled);
            AddStep("show details", () => leaderboard.ShowDetails(scores[9]));
            AddUntilStep("they show", () => leaderboard.ShownDetails?.IsAtRest == true);
            AddStep("go on at once", () =>
            {
                sawRow = sawNothing = false;
                leaderboard.Parent!.OnUpdate += look;

                for (int i = 0; i < 5; i++)
                    InputManager.Key(Key.Right);
            });
            AddUntilStep("the last one's show", () => leaderboard.ShownDetails?.IsAtRest == true && leaderboard.ShownDetails.Score == scores[14]);
            AddStep("stop looking", () => leaderboard.Parent!.OnUpdate -= look);
            AddAssert("no row showed in between", () => !sawRow);
            AddAssert("there were always some", () => !sawNothing);
            AddUntilStep("and only those", () => leaderboard.ChildrenOfType<ScoreDetails>().Count(d => d.IsPresent && d.HasPicture) == 1);

            // Before the leaderboard updates, so at what it has just drawn.
            void look(Drawable _)
            {
                sawRow |= scores.Any(isVisible);
                sawNothing |= leaderboard.ChildrenOfType<ScoreDetails>().All(d => d.Alpha < 0.1f);
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(50)]
        public void ScrollingBringsTheListBack(int count)
        {
            create(count);
            AddStep("present after the play", () => leaderboard.Present(scores[^1], true, true));
            AddUntilStep("its details show", () => leaderboard.ShownDetails?.IsAtRest == true);
            AddStep("scroll", () =>
            {
                InputManager.MoveMouseTo(leaderboard);
                InputManager.ScrollVerticalBy(1);
            });
            AddAssert("the list is back", () => leaderboard.IsSettled);
            assertListIsBack(count);
        }

        [Test]
        public void TheBuildUpStartsOnceThePictureIsInTheMiddle()
        {
            var startedAt = new List<float?>();

            create(50);
            AddStep("present after the play", () =>
            {
                startedAt.Clear();
                leaderboard.DetailsBuildingUp = _ => startedAt.Add(leaderboard.ShownDetails?.PictureProgress);
                leaderboard.Present(scores[29], true, true);
            });
            AddUntilStep("its details show", () => leaderboard.ShownDetails?.IsAtRest == true);
            AddAssert("started once, there", () => startedAt.SequenceEqual(new float?[] { 1 }));
        }

        [Test]
        public void TheRankIsHeardOnceTheBuildUpIsOver()
        {
            create(50);
            AddStep("present after the play", () => leaderboard.Present(scores[29], true, true));
            AddUntilStep("the picture is in the middle", () => leaderboard.ShownDetails?.PictureProgress == 1);
            AddAssert("not heard yet", () => !isRankHeard(29));
            AddUntilStep("its details show", () => leaderboard.ShownDetails?.IsAtRest == true);
            AddAssert("heard", () => isRankHeard(29));

            AddStep("press right", () => InputManager.Key(Key.Right));
            AddUntilStep("the next one's show", () => leaderboard.ShownDetails?.IsAtRest == true && leaderboard.ShownDetails.Score == scores[30]);
            AddAssert("without the sound", () => !isRankHeard(30));

            bool isRankHeard(int index) => leaderboard.ChildrenOfType<ScoreDetails>().Single(d => d.Score == scores[index]).ChildrenOfType<PoolableSkinnableSample>().Single().Played;
        }

        [Test]
        public void ScrollingEndsTheBuildUp()
        {
            int started = 0;
            int dismissed = 0;

            create(50);
            AddStep("present after the play", () =>
            {
                started = dismissed = 0;
                leaderboard.DetailsBuildingUp = _ => started++;
                leaderboard.DetailsDismissed = () => dismissed++;
                leaderboard.Present(scores[29], true, true);
            });
            AddUntilStep("the picture has left its row", () => leaderboard.ShownDetails?.PictureProgress > 0);
            AddStep("scroll", () =>
            {
                InputManager.MoveMouseTo(leaderboard);
                InputManager.ScrollVerticalBy(1);
            });
            AddAssert("the list is back", () => leaderboard.IsSettled && dismissed == 1);
            assertListIsBack(30);
            AddWaitStep("wait", 10);
            AddAssert("and stays", () => leaderboard.IsSettled && started == 0 && dismissed == 1);
        }

        [Test]
        public void ScrollingDuringTheBuildUpKeepsTheRankQuiet()
        {
            double scrolledAt = 0;

            create(50);
            AddStep("present after the play", () => leaderboard.Present(scores[29], true, true));
            AddUntilStep("the picture is in the middle", () => leaderboard.ShownDetails?.PictureProgress == 1);
            AddStep("scroll", () =>
            {
                scrolledAt = leaderboard.Time.Current;
                InputManager.MoveMouseTo(leaderboard);
                InputManager.ScrollVerticalBy(1);
            });
            AddUntilStep("wait for when it would be over", () => leaderboard.Time.Current - scrolledAt > MenuSkyStars.Whirl.DURATION * 1000 + 200);
            AddAssert("nothing was heard", () => leaderboard.ChildrenOfType<ScoreDetails>().SelectMany(d => d.ChildrenOfType<PoolableSkinnableSample>()).All(s => !s.Played));
        }

        /// <param name="rank">The one whose details were shown.</param>
        private void assertListIsBack(int rank)
        {
            AddUntilStep("the details are gone", () => !leaderboard.ChildrenOfType<ScoreDetails>().Any(d => d.IsPresent && d.HasPicture));
            AddAssert("their row has its picture", () => row(rank)!.Picture!.Alpha == 1);
            AddUntilStep("the rows are where they were", () => scores.Select((s, i) => (Score: s, Top: row(i + 1)!.ScreenSpaceDrawQuad.TopLeft.Y)).ToArray() is var rows
                                                               && rows.All(r => isVisible(r.Score) || !leaderboard.ScreenSpaceDrawQuad.Contains(row(Array.IndexOf(scores, r.Score) + 1)!.ScreenSpaceDrawQuad.Centre))
                                                               && Enumerable.Range(1, rows.Length - 1).All(i => Precision.AlmostEquals(rows[i].Top - rows[i - 1].Top, rowDistance, 0.5f)));
        }

        /// <summary>
        /// Between the tops of two rows, on the screen.
        /// </summary>
        private float rowDistance => (BeatmapLeaderboardScore.HEIGHT + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES) * leaderboard.DrawInfo.Matrix.ExtractScale().Y;

        /// <summary>
        /// Whether any of a score's row can be seen.
        /// </summary>
        private bool isVisible(ScoreInfo score)
        {
            var drawable = row(Array.IndexOf(scores, score) + 1);

            for (Drawable? d = drawable; d != null && d != leaderboard; d = d.Parent)
            {
                if (d.Alpha <= 0.01f || d.DrawWidth <= 0.01f)
                    return false;
            }

            return drawable != null && leaderboard.ScreenSpaceDrawQuad.AABBFloat.IntersectsWith(drawable.ScreenSpaceDrawQuad.AABBFloat);
        }

        /// <param name="count">How many scores there are.</param>
        /// <param name="only">The one that the leaderboard has so far, or all of them.</param>
        private void create(int count, int? only = null) => AddStep("create", () =>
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
            leaderboard.AddScores(only is int rank ? [scores[rank - 1]] : scores);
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
