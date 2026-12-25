// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Placeholders;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.BeatmapSet;
using typebeat.Game.Overlays.BeatmapSet.Scores;
using typebeat.Game.Overlays.Comments;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A map's page whose map, scores or comments do not arrive (a map deleted on the site, a site that restarts) used to turn its
    /// spinner forever. Each part says so and can be asked for again, as the profile page and song select's leaderboards do.
    /// </summary>
    [TestFixture]
    public partial class TestSceneBeatmapSetOverlayFailedFetch : OsuTestScene
    {
        private BeatmapSetOverlay overlay = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        // The kinds of request that fail, and the sets that are not answered until a test does.
        private readonly HashSet<Type> failing = new HashSet<Type>();
        private readonly HashSet<int> held = new HashSet<int>();
        private readonly Dictionary<int, GetBeatmapSetRequest> setRequests = new Dictionary<int, GetBeatmapSetRequest>();
        private readonly List<int> commentPages = new List<int>();
        private CommentPostRequest? post;

        // The comment every page holds, when set.
        private int? repeated;
        private bool repeatedHasMore;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("mock the server", () =>
            {
                failing.Clear();
                held.Clear();
                setRequests.Clear();
                commentPages.Clear();

                post = null;
                repeated = null;

                dummyApi.SetState(APIState.Online);
                dummyApi.HandleRequest = handle;
            });

            AddStep("create the overlay", () => Child = overlay = new BeatmapSetOverlay());
            AddUntilStep("loaded", () => overlay.IsLoaded);
        }

        private bool handle(APIRequest request)
        {
            if (request is GetCommentsRequest)
                commentPages.Add((int)typeof(GetCommentsRequest).GetField(@"page", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(request)!);

            if (request is GetBeatmapSetRequest set)
            {
                setRequests[set.ID] = set;

                if (held.Contains(set.ID))
                    return true;
            }

            if (request is CommentPostRequest posting)
            {
                post = posting;
                return true;
            }

            if (request is CommentDeleteRequest delete)
            {
                delete.TriggerSuccess(new CommentBundle());
                return true;
            }

            if (failing.Contains(request.GetType()))
            {
                request.TriggerFailure(new InvalidOperationException(@"no answer"));
                return true;
            }

            switch (request)
            {
                case GetBeatmapSetRequest setRequest:
                    setRequest.TriggerSuccess(createSet(setRequest.ID));
                    return true;

                case GetScoresRequest scores:
                    scores.TriggerSuccess(new APIScoresCollection { Scores = new List<SoloScoreInfo>() });
                    return true;

                case GetCommentsRequest comments:
                    comments.TriggerSuccess(new CommentBundle
                    {
                        Comments = new List<Comment>
                        {
                            new Comment { Id = repeated ?? commentPages.Count, Message = @"a comment", User = new APIUser { Id = 5, Username = @"someone" }, CreatedAt = DateTimeOffset.Now }
                        },
                        HasMore = repeated == null ? commentPages.Last() < 3 : repeatedHasMore,
                        Total = 3,
                        TopLevelCount = 3,
                    });
                    return true;

                default:
                    return false;
            }
        }

        [Test]
        public void TestAMapThatDoesNotArriveCanBeAskedForAgain()
        {
            AddStep("maps fail", () => failing.Add(typeof(GetBeatmapSetRequest)));
            AddStep("open map 1", () => overlay.FetchAndShowBeatmapSet(1));

            AddUntilStep("no spinner turns", () => !headerLoading());
            AddUntilStep("the failure is shown", () => failureIn(overlay) != null);

            AddStep("maps arrive", () => failing.Clear());
            AddStep("ask again", () => click(failureIn(overlay)!));
            AddUntilStep("map 1 shown", () => shownSet(), () => Is.EqualTo(1));
            AddUntilStep("no failure left", () => failureIn(overlay) == null && !headerLoading());
        }

        [Test]
        public void TestAFailedMapIsNotLeftBehind()
        {
            AddStep("maps fail", () => failing.Add(typeof(GetBeatmapSetRequest)));
            AddStep("open map 1", () => overlay.FetchAndShowBeatmapSet(1));
            AddUntilStep("the failure is shown", () => failureIn(overlay) != null);

            AddStep("maps arrive", () => failing.Clear());
            AddStep("open map 2", () => overlay.FetchAndShowBeatmapSet(2));
            AddUntilStep("map 2 shown", () => shownSet(), () => Is.EqualTo(2));
            AddUntilStep("no failure left", () => failureIn(overlay) == null && !headerLoading());
        }

        /// <summary>
        /// The answer for the map opened before stayed on the page as if it were the one asked for.
        /// </summary>
        [Test]
        public void TestTheAnswerForAnotherMapIsNotShown()
        {
            AddStep("map 1 takes its time", () => held.Add(1));
            AddStep("open map 1", () => overlay.FetchAndShowBeatmapSet(1));
            AddUntilStep("map 1 asked for", () => setRequests.ContainsKey(1));

            AddStep("maps fail", () => failing.Add(typeof(GetBeatmapSetRequest)));
            AddStep("open map 2", () => overlay.FetchAndShowBeatmapSet(2));
            AddUntilStep("the failure is shown", () => failureIn(overlay) != null);

            AddStep("map 1 arrives", () => setRequests[1].TriggerSuccess(createSet(1)));
            AddWaitStep("let it land", 5);
            AddAssert("map 1 not shown", () => shownSet(), () => Is.Null);
        }

        /// <summary>
        /// The set is asked for again when another account signs in. Without an answer the map stays as it was.
        /// </summary>
        [Test]
        public void TestAFailedRefetchKeepsTheMap()
        {
            AddStep("open map 1", () => overlay.FetchAndShowBeatmapSet(1));
            AddUntilStep("map 1 shown", () => shownSet(), () => Is.EqualTo(1));

            AddStep("maps fail", () =>
            {
                setRequests.Clear();
                failing.Add(typeof(GetBeatmapSetRequest));
            });
            AddStep("another account", () => dummyApi.LocalUser.Value = new APIUser { Id = 777, Username = @"another" });
            AddUntilStep("map 1 asked for again", () => setRequests.ContainsKey(1));
            AddWaitStep("let it land", 5);
            AddAssert("map 1 still shown", () => shownSet(), () => Is.EqualTo(1));
            AddAssert("no failure", () => failureIn(overlay) == null);
        }

        [Test]
        public void TestScoresThatDoNotArriveCanBeAskedForAgain()
        {
            AddStep("scores fail", () => failing.Add(typeof(GetScoresRequest)));
            AddStep("open map 1", () => overlay.FetchAndShowBeatmapSet(1));
            AddUntilStep("map 1 shown", () => shownSet(), () => Is.EqualTo(1));
            scrollTo(() => scores());

            AddUntilStep("the scores do not load any more", () => !scoresLoading());
            AddUntilStep("the failure is shown", () => failureIn(scores()) != null);

            AddStep("scores arrive", () => failing.Clear());
            AddStep("ask again", () => click(failureIn(scores())!));
            AddUntilStep("no scores yet, said so", () => scores().ChildrenOfType<NoScoresPlaceholder>().Single().Alpha == 1);
            AddUntilStep("no failure left", () => failureIn(scores()) == null && !scoresLoading());
        }

        [Test]
        public void TestCommentsThatDoNotArriveCanBeAskedForAgain()
        {
            AddStep("comments fail", () => failing.Add(typeof(GetCommentsRequest)));
            AddStep("open map 1", () => overlay.FetchAndShowBeatmapSet(1));
            scrollTo(() => comments());

            AddUntilStep("the failure is shown", () => comments() != null && failureIn(comments()!) != null);
            AddUntilStep("nothing loads", () => moreButton().Alpha, () => Is.Zero);

            AddStep("comments arrive", () => failing.Clear());
            AddStep("ask again", () => click(failureIn(comments()!)!));
            AddUntilStep("the comment is there", () => comments()!.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(1));
            AddUntilStep("no failure left", () => failureIn(comments()!) == null);
            AddUntilStep("more can be asked for", () => !moreButton().IsLoading);
        }

        [Test]
        public void TestAFailedPageOfCommentsCanBeAskedForAgain()
        {
            AddStep("open map 1", () => overlay.FetchAndShowBeatmapSet(1));
            scrollTo(() => comments());
            AddUntilStep("the comment is there", () => comments()?.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(1));
            AddUntilStep("more can be asked for", () => !moreButton().IsLoading);

            AddStep("comments fail", () =>
            {
                commentPages.Clear();
                failing.Add(typeof(GetCommentsRequest));
            });
            AddStep("show more", () => moreButton().TriggerClick());
            AddUntilStep("asked for page 2", () => commentPages, () => Is.EqualTo(new[] { 2 }));
            AddUntilStep("the button can be pressed again", () => !moreButton().IsLoading);
            AddAssert("the comment is still there", () => comments()!.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(1));

            AddStep("comments arrive", () => failing.Clear());
            AddStep("show more", () => moreButton().TriggerClick());
            AddUntilStep("the next comment is there", () => comments()!.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(2));
            AddAssert("it was page 2", () => commentPages, () => Is.EqualTo(new[] { 2, 2 }));
        }

        /// <summary>
        /// A comment posted or deleted meanwhile moves the others from page to page.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestAPageOfCommentsAlreadyShownDoesNotLoadForever(bool more)
        {
            openAndScroll(1);
            AddUntilStep("more can be asked for", () => !moreButton().IsLoading);

            AddStep("the next page repeats the first", () =>
            {
                repeated = commentPages.Count;
                repeatedHasMore = more;
            });
            AddStep("show more", () => moreButton().TriggerClick());
            AddUntilStep("asked for page 2", () => commentPages.Last(), () => Is.EqualTo(2));

            if (!more)
            {
                AddUntilStep("nothing more to ask for", () => moreButton().Alpha, () => Is.Zero);
                return;
            }

            AddUntilStep("the button can be pressed again", () => !moreButton().IsLoading);
            AddStep("the next page is new", () => repeated = null);
            AddStep("show more", () => moreButton().TriggerClick());
            AddUntilStep("the next comment is there", () => comments()!.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(2));
            AddAssert("it was page 3", () => commentPages.Last(), () => Is.EqualTo(3));
        }

        /// <summary>
        /// All maps share one page, and with it one box for a new comment.
        /// </summary>
        [Test]
        public void TestACommentStaysWithItsMap()
        {
            openAndScroll(1);
            AddStep("type a comment", () => commentBox().Text = @"for map 1");
            AddStep("another account", () => dummyApi.LocalUser.Value = new APIUser { Id = 778, Username = @"another" });
            AddWaitStep("let it land", 5);
            AddAssert("still there", () => commentBox().Text, () => Is.EqualTo(@"for map 1"));

            openAndScroll(2);
            AddAssert("not taken along", () => commentBox().Text, () => Is.Empty);

            AddStep("type a comment", () => commentBox().Text = @"for map 2");
            AddStep("post it", () => postButton().TriggerClick());
            AddUntilStep("sent for map 2", () => post?.CommentableId, () => Is.EqualTo(2));
            AddAssert("one at a time", () => postButton().Enabled.Value, () => Is.False);

            openAndScroll(3);
            AddStep("type a comment", () => commentBox().Text = @"for map 3");
            AddUntilStep("it can be posted", () => postButton().Enabled.Value);
            AddStep("map 2's comment is posted", () => post!.TriggerSuccess(new CommentBundle
            {
                Comments = new List<Comment> { new Comment { Id = 1000, Message = @"for map 2", User = new APIUser { Id = 5, Username = @"someone" }, CreatedAt = DateTimeOffset.Now } },
            }));
            AddWaitStep("let it land", 5);
            AddAssert("not shown here", () => comments()!.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(1));
            AddAssert("the text is still there", () => commentBox().Text, () => Is.EqualTo(@"for map 3"));
        }

        [Test]
        public void TestTheNumberOfCommentsFollowsYourOwn()
        {
            openAndScroll(1);
            AddUntilStep("three comments in all", () => commentCount(), () => Is.EqualTo(3));

            AddStep("type a comment", () => commentBox().Text = @"mine");
            AddUntilStep("it can be posted", () => postButton().Enabled.Value);
            AddStep("post it", () => postButton().TriggerClick());
            AddUntilStep("sent", () => post != null);
            AddStep("it is posted", () => post!.TriggerSuccess(new CommentBundle
            {
                Comments = new List<Comment> { new Comment { Id = 1000, Message = @"mine", User = new APIUser { Id = 5, Username = @"someone" }, CreatedAt = DateTimeOffset.Now } },
            }));
            AddUntilStep("four now", () => commentCount(), () => Is.EqualTo(4));
            AddUntilStep("two of them listed", () => comments()!.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(2));

            foreach (int left in new[] { 3, 2 })
            {
                AddStep("delete one", () => typeof(DrawableComment).GetMethod(@"deleteCommentRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
                                                                    .Invoke(comments()!.ChildrenOfType<DrawableComment>().First(), null));
                AddUntilStep($"{left} left", () => commentCount(), () => Is.EqualTo(left));
                AddUntilStep("it is gone", () => comments()!.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(left - 2));
            }
        }

        private int commentCount() => comments()!.ChildrenOfType<TotalCommentsCounter>().Single().Current.Value;

        private void openAndScroll(int id)
        {
            AddStep($"open map {id}", () => overlay.FetchAndShowBeatmapSet(id));
            AddUntilStep($"map {id} shown", () => shownSet(), () => Is.EqualTo(id));
            scrollTo(() => comments());
            AddUntilStep("the comment is there", () => comments()?.ChildrenOfType<DrawableComment>().Count(), () => Is.EqualTo(1));
        }

        private OsuTextBox commentBox() => comments()!.ChildrenOfType<OsuTextBox>().Single();

        private RoundedButton postButton() => comments()!.ChildrenOfType<CommentEditor>().Single().ChildrenOfType<RoundedButton>().First();

        /// <summary>A part of the page that is out of sight does not run, the same as in the game.</summary>
        private void scrollTo(Func<Drawable?> part)
        {
            AddUntilStep("the page is there", () => part()?.IsLoaded == true);
            AddRepeatStep("scroll to it", () => overlay.ChildrenOfType<OverlayScrollContainer>().Single().ScrollIntoView(part()!, false), 5);
        }

        private APIBeatmapSet createSet(int id)
        {
            var set = CreateAPIBeatmapSet();
            set.OnlineID = id;

            foreach (var beatmap in set.Beatmaps)
            {
                beatmap.OnlineID = id * 10;
                beatmap.OnlineBeatmapSetID = id;
                beatmap.Status = set.Status;
                beatmap.BeatmapSet = set;
            }

            return set;
        }

        private int? shownSet() => header().BeatmapSet.Value?.OnlineID;

        private BeatmapSetHeaderContent header() => overlay.ChildrenOfType<BeatmapSetHeaderContent>().Single();

        private bool headerLoading() => header().ChildrenOfType<LoadingSpinner>().Any(l => l.Parent == header().ChildrenOfType<Container>().First() && l.State.Value == Visibility.Visible);

        private ScoresContainer scores() => overlay.ChildrenOfType<ScoresContainer>().Single();

        private bool scoresLoading() => scores().ChildrenOfType<LoadingLayer>().Any(l => l.State.Value == Visibility.Visible);

        private CommentsContainer? comments() => overlay.ChildrenOfType<CommentsContainer>().SingleOrDefault();

        private CommentsShowMoreButton moreButton() => comments()!.ChildrenOfType<CommentsShowMoreButton>().Single();

        /// <summary>The shown "could not load" line, leaving out the parts of the page that have one of their own.</summary>
        private static ClickablePlaceholder? failureIn(Drawable part)
            => part.ChildrenOfType<ClickablePlaceholder>().SingleOrDefault(p => p is not LoginPlaceholder && p.IsPresent
                                                                               && (part is not BeatmapSetOverlay || p.FindClosestParent<BeatmapSetLayoutSection>() == null));

        private static void click(ClickablePlaceholder placeholder) => placeholder.ChildrenOfType<OsuAnimatedButton>().Single().TriggerClick();
    }
}
