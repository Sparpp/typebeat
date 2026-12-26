// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Localisation;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The map review notifications (backlog 556) against a faked activity feed: the one-time pass over reviews from
    /// before notifications existed, the notifications after it and their wording, the summary past three, the cursor
    /// kept per player and across restarts, paging, the settings, and a failed check staying silent. Also the reviewer's
    /// half (backlog 572): the owner's answers and their counts, their own summary, and each setting on its own.
    /// </summary>
    public partial class TestSceneMapReviewNotifier : OsuTestScene
    {
        private const long owner_id = 55;
        private const long other_owner_id = 56;
        private const long set_id = 7001;
        private const long other_set_id = 7002;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private FakeActivityFeed feed = null!;
        private ReviewTestSetup.RecordingNotifications notifications = null!;
        private TemporaryNativeStorage? storage;
        private OsuConfigManager? config;
        private TestNotifier? notifier;

        private const string juliet = @"Cavetown - Juliet";

        private IEnumerable<string> texts => notifications.Texts;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("set up the feed and a fresh install", () =>
            {
                Clear();
                notifier = null;

                config?.Dispose();
                storage?.Dispose();
                storage = new TemporaryNativeStorage($@"map-review-notifier-{Guid.NewGuid():N}");
                config = new OsuConfigManager(storage);

                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = (int)owner_id, Username = @"mapper" };

                feed = new FakeActivityFeed();
                dummyApi.HandleRequest = feed.Handle;
                notifications = new ReviewTestSetup.RecordingNotifications();
            });
        }

        [Test]
        public void TestTheFirstCheckTellsOfEarlierReviewsOnce()
        {
            AddStep("two reviews from before notifications", () =>
            {
                feed.Add(review(@"dummy", 43, minutesAgo: 600));
                feed.Add(addedFlags(@"other", 3, minutesAgo: 300));
            });

            startNotifier();

            AddAssert("asked from before any review", () => feed.Requests.Single().Since, () => Is.EqualTo(MapReviewNotifier.BACKFILL_SINCE));
            AddAssert("told, marked as from before", () => texts, () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.ReviewedBeforeNotifications(@"dummy", juliet, 43).ToString(),
                MapReviewNotificationStrings.AddedFlagsBeforeNotifications(@"other", juliet, 3).ToString(),
            }));

            checkNow();

            AddAssert("asked from where the first answer ended", () => feed.Requests.Last().Since, () => Is.EqualTo(feed.CursorAt(feed.Now)));
            AddAssert("not told again", () => notifications.Posted, () => Has.Count.EqualTo(2));
        }

        [Test]
        public void TestLaterActivityIsToldOneNotificationEach()
        {
            startNotifier();
            AddAssert("nothing from before", () => notifications.Posted, () => Is.Empty);

            AddStep("a review, flags added to another, and a one-flag review", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"dummy", 43, minutesAgo: 3));
                feed.Add(addedFlags(@"dummy", 3, minutesAgo: 2));
                feed.Add(review(@"third", 1, minutesAgo: 1, setId: other_set_id, artist: string.Empty, title: @"Untitled"));
            });

            checkNow();

            AddAssert("one each, worded plainly", () => texts, () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.Reviewed(@"dummy", juliet, 43).ToString(),
                MapReviewNotificationStrings.AddedFlags(@"dummy", juliet, 3).ToString(),
                MapReviewNotificationStrings.Reviewed(@"third", @"Untitled", 1).ToString(),
            }));
        }

        [Test]
        public void TestMoreThanThreeAreSummedUp()
        {
            startNotifier();

            AddStep("four new reviews", () =>
            {
                feed.Advance(minutes: 5);
                for (int i = 0; i < 4; i++)
                    feed.Add(review($@"reviewer {i}", 2, minutesAgo: 4 - i));
            });

            checkNow();
            AddAssert("one summary", () => texts, () => Is.EqualTo(new[] { MapReviewNotificationStrings.NewReviews(4, juliet).ToString() }));

            AddStep("two new reviews and two with added flags", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"a", 2, minutesAgo: 4));
                feed.Add(review(@"b", 2, minutesAgo: 3));
                feed.Add(addedFlags(@"c", 2, minutesAgo: 2));
                feed.Add(addedFlags(@"d", 2, minutesAgo: 1));
            });

            checkNow();
            AddAssert("one more summary", () => texts.Last(), () => Is.EqualTo(MapReviewNotificationStrings.ReviewsWithNewFlags(4, juliet).ToString()));
            AddAssert("two in all", () => notifications.Posted, () => Has.Count.EqualTo(2));
        }

        [Test]
        public void TestMoreThanThreeEarlierReviewsAreSummedUp()
        {
            AddStep("five reviews from before notifications", () =>
            {
                for (int i = 0; i < 5; i++)
                    feed.Add(review($@"reviewer {i}", 2, minutesAgo: 1000 - i));
            });

            startNotifier();

            AddAssert("one summary, marked as from before", () => texts, () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.ReviewsBeforeNotifications(5, juliet).ToString(),
            }));
        }

        [Test]
        public void TestTheOneTimePassReadsEveryPage()
        {
            AddStep("seven reviews from before notifications, two to an answer", () =>
            {
                feed.PageSize = 2;
                for (int i = 0; i < 7; i++)
                    feed.Add(review($@"reviewer {i}", 2, minutesAgo: 1000 - i));
            });

            startNotifier();

            AddAssert("asked until caught up", () => feed.Requests, () => Has.Count.EqualTo(4));
            AddAssert("every one counted in the summary", () => texts, () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.ReviewsBeforeNotifications(7, juliet).ToString(),
            }));

            checkNow();
            AddAssert("asked from the end of the last answer", () => feed.Requests.Last().Since, () => Is.EqualTo(feed.CursorAt(feed.Now)));
            AddAssert("not told again", () => notifications.Posted, () => Has.Count.EqualTo(1));
        }

        [Test]
        public void TestAPassLongerThanOneCheckContinuesAtTheNext()
        {
            AddStep("twelve reviews from before notifications, one to an answer", () =>
            {
                feed.PageSize = 1;
                for (int i = 0; i < 12; i++)
                    feed.Add(review($@"reviewer {i}", 2, minutesAgo: 1000 - i));
            });

            startNotifier();

            AddAssert("stopped at the page limit", () => feed.Requests, () => Has.Count.EqualTo(MapReviewNotifier.MAX_PAGES_PER_CHECK));
            AddAssert("told of those", () => texts, () => Is.EqualTo(new[] { MapReviewNotificationStrings.ReviewsBeforeNotifications(10, juliet).ToString() }));

            checkNow();

            AddAssert("went on from the tenth review", () => feed.Requests[MapReviewNotifier.MAX_PAGES_PER_CHECK].Since,
                () => Is.EqualTo(feed.CursorAt(feed.Now.AddMinutes(-(1000 - 9)))));
            AddAssert("the rest, still marked as from before", () => texts.Skip(1), () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.ReviewedBeforeNotifications(@"reviewer 10", juliet, 2).ToString(),
                MapReviewNotificationStrings.ReviewedBeforeNotifications(@"reviewer 11", juliet, 2).ToString(),
            }));
        }

        [Test]
        public void TestAnUnfinishedPassIsNotStartedAgainAfterOffAndOn()
        {
            AddStep("twelve reviews from before notifications, one to an answer", () =>
            {
                feed.PageSize = 1;
                for (int i = 0; i < 12; i++)
                    feed.Add(review($@"reviewer {i}", 2, minutesAgo: 1000 - i));
            });

            startNotifier();
            AddAssert("the pass is unfinished", () => feed.Requests, () => Has.Count.EqualTo(MapReviewNotifier.MAX_PAGES_PER_CHECK));

            turnBothOff();
            AddStep("turn review notifications on", () => config!.SetValue(OsuSetting.NotifyOnMapReview, true));
            AddUntilStep("asked again", () => feed.Requests.Count == MapReviewNotifier.MAX_PAGES_PER_CHECK + 1 && !notifier!.IsChecking);

            AddAssert("from now", () => feed.Requests.Last().Since, () => Is.Null);
            AddAssert("nothing more told", () => notifications.Posted, () => Has.Count.EqualTo(1));
        }

        [Test]
        public void TestAReviewStraddlingTwoAnswersIsOneNotification()
        {
            startNotifier();

            AddStep("a review and its added flags, one to an answer", () =>
            {
                feed.PageSize = 1;
                feed.Advance(minutes: 5);
                feed.Add(review(@"dummy", 40, minutesAgo: 4, reviewId: 900));
                feed.Add(addedFlags(@"dummy", 3, minutesAgo: 2, reviewId: 900));
            });

            checkNow();

            AddAssert("read both answers", () => feed.Requests, () => Has.Count.EqualTo(3));
            AddAssert("one notification counting both", () => texts, () => Is.EqualTo(new[] { MapReviewNotificationStrings.Reviewed(@"dummy", juliet, 43).ToString() }));
        }

        [Test]
        public void TestBothSettingsOffStopTheAskingAndItStartsFromThenWhenOneIsBackOn()
        {
            AddStep("a review from before notifications", () => feed.Add(review(@"dummy", 43, minutesAgo: 600)));
            startNotifier();
            AddAssert("told once", () => notifications.Posted, () => Has.Count.EqualTo(1));

            AddStep("turn review notifications off", () => config!.SetValue(OsuSetting.NotifyOnMapReview, false));
            checkNow();
            AddAssert("still asking, for the answers", () => feed.Requests.Last().Since, () => Is.Not.Null);

            AddStep("turn answer and upload notifications off too", () =>
            {
                config!.SetValue(OsuSetting.NotifyOnMapReviewAnswer, false);
                config!.SetValue(OsuSetting.NotifyOnMapUpload, false);
            });
            AddStep("a review and an answer while off", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"quiet", 2, minutesAgo: 1));
                feed.Add(answered(@"quiet owner", fixedCount: 1, minutesAgo: 1));
            });

            checkNow(expectRequest: false);
            AddAssert("nothing asked while all are off", () => feed.Requests, () => Has.Count.EqualTo(2));

            AddStep("turn answer notifications on", () => config!.SetValue(OsuSetting.NotifyOnMapReviewAnswer, true));
            AddUntilStep("asked again", () => feed.Requests.Count == 3 && !notifier!.IsChecking);
            AddAssert("from now, not from before", () => feed.Requests.Last().Since, () => Is.Null);
            AddAssert("neither the review nor the answer while off, nor the earlier ones again", () => notifications.Posted, () => Has.Count.EqualTo(1));

            AddStep("turn review notifications on", () => config!.SetValue(OsuSetting.NotifyOnMapReview, true));
            AddStep("a review and an answer after", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"after", 2, minutesAgo: 2));
                feed.Add(answered(@"owner after", fixedCount: 1, minutesAgo: 1));
            });

            checkNow();
            AddAssert("from the cursor it was given", () => feed.Requests.Last().Since, () => Is.Not.Null);
            AddAssert("both told as new", () => texts.Skip(1), () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.Reviewed(@"after", juliet, 2).ToString(),
                answerText(@"owner after", juliet, fixedCount: 1),
            }));
        }

        [Test]
        public void TestOffFromTheStartAsksNothing()
        {
            turnBothOff();
            AddStep("a review", () => feed.Add(review(@"dummy", 43, minutesAgo: 1)));

            startNotifier(expectRequest: false);
            checkNow(expectRequest: false);

            AddAssert("nothing asked", () => feed.Requests, () => Is.Empty);
            AddAssert("nothing told", () => notifications.Posted, () => Is.Empty);
        }

        [Test]
        public void TestSignedOutAsksNothing()
        {
            startNotifier();

            AddStep("sign out", () => dummyApi.Logout());
            checkNow(expectRequest: false);

            AddAssert("only the signed-in check", () => feed.Requests, () => Has.Count.EqualTo(1));
        }

        [Test]
        public void TestTheCursorIsKeptPerPlayerAndAcrossRestarts()
        {
            string firstCursor = string.Empty;

            startNotifier();
            AddStep("note the cursor", () => firstCursor = feed.CursorAt(feed.Now));

            AddStep("another player signs in", () =>
            {
                feed.Advance(minutes: 5);
                dummyApi.LocalUser.Value = new APIUser { Id = (int)other_owner_id, Username = @"other mapper" };
            });
            AddUntilStep("asked for them", () => feed.Requests.Count == 2 && !notifier!.IsChecking);
            AddAssert("their own one-time pass", () => feed.Requests.Last().Since, () => Is.EqualTo(MapReviewNotifier.BACKFILL_SINCE));

            AddStep("the first player signs back in", () =>
            {
                feed.Advance(minutes: 5);
                dummyApi.LocalUser.Value = new APIUser { Id = (int)owner_id, Username = @"mapper" };
            });
            AddUntilStep("asked for them", () => feed.Requests.Count == 3 && !notifier!.IsChecking);
            AddAssert("from their own cursor", () => feed.Requests.Last().Since, () => Is.EqualTo(firstCursor));

            AddStep("a review", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"dummy", 43, minutesAgo: 1));
            });

            AddStep("restart the game", () =>
            {
                Clear();
                notifier = null;
            });

            startNotifier();
            AddAssert("from the stored cursor", () => feed.Requests.Last().Since, () => Is.Not.EqualTo(MapReviewNotifier.BACKFILL_SINCE).And.Not.Null);
            AddAssert("told as new", () => texts, () => Is.EqualTo(new[] { MapReviewNotificationStrings.Reviewed(@"dummy", juliet, 43).ToString() }));
        }

        [Test]
        public void TestAFailedCheckIsSilentAndRetried()
        {
            AddStep("a review from before notifications", () => feed.Add(review(@"dummy", 43, minutesAgo: 600)));
            AddStep("the server is down", () => feed.Down = true);

            startNotifier();

            AddAssert("nothing told", () => notifications.Posted, () => Is.Empty);

            AddStep("the server is back", () => feed.Down = false);
            checkNow();

            AddAssert("the one-time pass is tried again", () => feed.Requests.Last().Since, () => Is.EqualTo(MapReviewNotifier.BACKFILL_SINCE));
            AddAssert("and told", () => texts, () => Is.EqualTo(new[] { MapReviewNotificationStrings.ReviewedBeforeNotifications(@"dummy", juliet, 43).ToString() }));
        }

        [Test]
        public void TestAnAnswerWithNoCursorIsNotTaken()
        {
            AddStep("the server answers with something else", () => feed.AnswerWithoutCursor = true);
            startNotifier();

            AddStep("the server answers properly", () => feed.AnswerWithoutCursor = false);
            AddStep("a review from before notifications", () => feed.Add(review(@"dummy", 43, minutesAgo: 600)));
            checkNow();

            AddAssert("the one-time pass is still to come", () => feed.Requests.Last().Since, () => Is.EqualTo(MapReviewNotifier.BACKFILL_SINCE));
            AddAssert("told", () => notifications.Posted, () => Has.Count.EqualTo(1));
        }

        [Test]
        public void TestClickingGoesToTheMap()
        {
            startNotifier();

            AddStep("a review on each of two sets", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"dummy", 43, minutesAgo: 2));
                feed.Add(review(@"other", 2, minutesAgo: 1, setId: other_set_id));
            });

            checkNow();

            AddStep("click the second", () => notifications.Posted[1].Activated!.Invoke());
            AddAssert("its review is opened", () => notifier!.PresentedReviews.Single() is var (set, review, withAnswered) && set == other_set_id && review > 0 && !withAnswered);
            AddAssert("not its set", () => notifier!.Presented, () => Is.Empty);

            AddStep("four reviews on two sets", () =>
            {
                feed.Advance(minutes: 5);
                for (int i = 0; i < 3; i++)
                    feed.Add(review($@"reviewer {i}", 2, minutesAgo: 4 - i));
                feed.Add(review(@"reviewer 3", 2, minutesAgo: 1, setId: other_set_id, title: @"Other"));
            });

            checkNow();
            AddAssert("one for each set", () => texts.Skip(2), () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.NewReviews(3, juliet).ToString(),
                MapReviewNotificationStrings.Reviewed(@"reviewer 3", @"Cavetown - Other", 2).ToString(),
            }));

            AddStep("click the first", () => notifications.Posted[2].Activated!.Invoke());
            AddAssert("its set is shown", () => notifier!.Presented, () => Is.EqualTo(new[] { set_id }));
            AddStep("click the second", () => notifications.Posted[3].Activated!.Invoke());
            AddAssert("its review is opened", () => notifier!.PresentedReviews.Last().SetId, () => Is.EqualTo(other_set_id));

            AddStep("four reviews on one set", () =>
            {
                feed.Advance(minutes: 5);
                for (int i = 0; i < 4; i++)
                    feed.Add(review($@"reviewer {i}", 2, minutesAgo: 4 - i));
            });

            checkNow();
            AddStep("click the summary", () => notifications.Posted.Last().Activated!.Invoke());
            AddAssert("that set is shown", () => notifier!.Presented, () => Is.EqualTo(new[] { set_id, set_id }));
            AddAssert("and no one review", () => notifier!.PresentedReviews, () => Has.Count.EqualTo(2));
        }

        // ---- the reviewer's half (backlog 572) ----

        [Test]
        public void TestAnswersAreToldOneNotificationEachWithTheirCounts()
        {
            startNotifier();

            AddStep("answers to three reviews", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(answered(@"reverie", fixedCount: 3, wontFixCount: 1, minutesAgo: 3));
                feed.Add(answered(@"reverie", reopenedCount: 1, minutesAgo: 2, setId: other_set_id, artist: string.Empty, title: @"Untitled"));
                feed.Add(answered(@"other mapper", fixedCount: 2, wontFixCount: 1, reopenedCount: 1, minutesAgo: 1));
            });

            checkNow();

            AddAssert("every ask asked for answers", () => feed.Requests.Select(r => r.Answers), () => Is.All.True);
            AddAssert("one each, by the owner, with their counts", () => texts, () => Is.EqualTo(new[]
            {
                answerText(@"reverie", juliet, fixedCount: 3, wontFixCount: 1),
                answerText(@"reverie", @"Untitled", reopenedCount: 1),
                answerText(@"other mapper", juliet, fixedCount: 2, wontFixCount: 1, reopenedCount: 1),
            }));

            AddStep("click the second", () => notifications.Posted[1].Activated!.Invoke());
            AddAssert("not just its set", () => notifier!.Presented, () => Is.Empty);
            AddAssert("its review is opened, answered flags and all", () => notifier!.PresentedReviews.Single() is var (set, review, withAnswered)
                                                                           && set == other_set_id && review > 0 && withAnswered);
        }

        [Test]
        public void TestAnswerCountsLeaveOutWhatIsZero()
        {
            AddAssert("one count alone", () => MapReviewNotificationStrings.AnswerCounts(0, 1, 0).ToString(),
                () => Is.EqualTo(MapReviewNotificationStrings.WontFixCount(1).ToString()));
            AddAssert("two counts", () => MapReviewNotificationStrings.AnswerCounts(3, 0, 1).ToString(),
                () => Does.StartWith(MapReviewNotificationStrings.FixedCount(3).ToString())
                          .And.EndWith(MapReviewNotificationStrings.ReopenedCount(1).ToString())
                          .And.Not.Contains(MapReviewNotificationStrings.WontFixCount(0).ToString()));
        }

        [Test]
        public void TestAnswersFromBeforeNotificationsAreMarked()
        {
            AddStep("an answer from before notifications", () => feed.Add(answered(@"reverie", fixedCount: 2, minutesAgo: 600)));

            startNotifier();

            AddAssert("told, marked as from before", () => texts, () => Is.EqualTo(new[]
            {
                answerText(@"reverie", juliet, fixedCount: 2, beforeNotifications: true),
            }));
        }

        [Test]
        public void TestMoreThanThreeEarlierAnswersAreSummedUpApartFromReviews()
        {
            AddStep("a review of the player's map and four answers to their reviews, from before notifications", () =>
            {
                feed.Add(review(@"dummy", 43, minutesAgo: 700));
                for (int i = 0; i < 4; i++)
                    feed.Add(answered($@"owner {i}", fixedCount: 1, minutesAgo: 600 - i));
            });

            startNotifier();

            AddAssert("the review on its own, the answers summed up, both marked", () => texts, () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.ReviewedBeforeNotifications(@"dummy", juliet, 43).ToString(),
                MapReviewNotificationStrings.AnsweredReviewsBeforeNotifications(4).ToString(),
            }));
        }

        [Test]
        public void TestMoreThanThreeAnswersAreSummedUpApartFromReviews()
        {
            startNotifier();

            AddStep("two reviews of the player's maps and four answers to their reviews", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"a", 2, minutesAgo: 4.5));
                for (int i = 0; i < 4; i++)
                    feed.Add(answered($@"owner {i}", fixedCount: 1, minutesAgo: 4 - i));
                feed.Add(review(@"b", 2, minutesAgo: 0.5));
            });

            checkNow();

            AddAssert("the reviews one each, the answers summed up", () => texts, () => Is.EqualTo(new[]
            {
                MapReviewNotificationStrings.Reviewed(@"a", juliet, 2).ToString(),
                MapReviewNotificationStrings.Reviewed(@"b", juliet, 2).ToString(),
                MapReviewNotificationStrings.AnsweredReviews(4).ToString(),
            }));

            AddStep("click the summary", () => notifications.Posted.Last().Activated!.Invoke());
            AddAssert("their one set is shown", () => notifier!.Presented, () => Is.EqualTo(new[] { set_id }));

            AddStep("four answers on two sets", () =>
            {
                feed.Advance(minutes: 5);
                for (int i = 0; i < 4; i++)
                    feed.Add(answered($@"owner {i}", wontFixCount: 1, minutesAgo: 4 - i, setId: i % 2 == 0 ? set_id : other_set_id));
            });

            checkNow();
            AddAssert("summed up for each set", () => texts.TakeLast(2), () => Is.All.EndsWith($@": {MapReviewNotificationStrings.AnsweredReviews(2)}"));

            AddStep("click the last", () => notifications.Posted.Last().Activated!.Invoke());
            AddAssert("its set is shown", () => notifier!.Presented, () => Is.EqualTo(new[] { set_id, other_set_id }));
        }

        [Test]
        public void TestAnswersStraddlingTwoAnswersAreOneNotification()
        {
            startNotifier();

            AddStep("two answers to one review, one to an answer", () =>
            {
                feed.PageSize = 1;
                feed.Advance(minutes: 5);
                feed.Add(answered(@"reverie", fixedCount: 2, minutesAgo: 4, reviewId: 900));
                feed.Add(answered(@"reverie", wontFixCount: 1, minutesAgo: 2, reviewId: 900));
            });

            checkNow();

            AddAssert("read both answers", () => feed.Requests, () => Has.Count.EqualTo(3));
            AddAssert("one notification counting both", () => texts, () => Is.EqualTo(new[]
            {
                answerText(@"reverie", juliet, fixedCount: 2, wontFixCount: 1),
            }));
        }

        [Test]
        public void TestEachSettingTellsOnlyItsOwnKind()
        {
            startNotifier();

            AddStep("turn review notifications off", () => config!.SetValue(OsuSetting.NotifyOnMapReview, false));
            AddStep("a review and an answer", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"unheard", 2, minutesAgo: 2));
                feed.Add(answered(@"reverie", fixedCount: 1, minutesAgo: 1));
            });

            checkNow();
            AddAssert("only the answer told", () => texts, () => Is.EqualTo(new[] { answerText(@"reverie", juliet, fixedCount: 1) }));

            AddStep("review notifications on, answer notifications off", () =>
            {
                config!.SetValue(OsuSetting.NotifyOnMapReview, true);
                config!.SetValue(OsuSetting.NotifyOnMapReviewAnswer, false);
            });
            AddStep("a review and an answer", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(review(@"heard", 2, minutesAgo: 2));
                feed.Add(answered(@"unheard owner", wontFixCount: 1, minutesAgo: 1));
            });

            checkNow();
            AddAssert("only the review told", () => texts.Skip(1), () => Is.EqualTo(new[] { MapReviewNotificationStrings.Reviewed(@"heard", juliet, 2).ToString() }));
            AddAssert("never started again from now", () => feed.Requests.Skip(1).Select(r => r.Since), () => Is.All.Not.Null);

            AddStep("answer notifications back on", () => config!.SetValue(OsuSetting.NotifyOnMapReviewAnswer, true));
            AddStep("another answer", () =>
            {
                feed.Advance(minutes: 5);
                feed.Add(answered(@"reverie", reopenedCount: 1, minutesAgo: 1));
            });

            checkNow();
            AddAssert("only that answer, not the one from while off", () => texts.Skip(2), () => Is.EqualTo(new[]
            {
                answerText(@"reverie", juliet, reopenedCount: 1),
            }));
        }

        private void turnBothOff() => AddStep("turn all notifications off", () =>
        {
            config!.SetValue(OsuSetting.NotifyOnMapUpload, false);
            config!.SetValue(OsuSetting.NotifyOnMapReview, false);
            config!.SetValue(OsuSetting.NotifyOnMapReviewAnswer, false);
        });

        private static string answerText(string owner, string map, int fixedCount = 0, int wontFixCount = 0, int reopenedCount = 0, bool beforeNotifications = false)
        {
            var counts = MapReviewNotificationStrings.AnswerCounts(fixedCount, wontFixCount, reopenedCount);

            return (beforeNotifications
                ? MapReviewNotificationStrings.AnsweredBeforeNotifications(owner, map, counts)
                : MapReviewNotificationStrings.Answered(owner, map, counts)).ToString();
        }

        private void startNotifier(bool expectRequest = true)
        {
            int requests = 0;

            AddStep("start the notifier", () =>
            {
                requests = feed.Requests.Count;

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies =
                    [
                        (typeof(INotificationOverlay), notifications),
                        (typeof(OsuConfigManager), config!),
                        (typeof(Storage), storage!),
                    ],
                    Child = notifier = new TestNotifier
                    {
                        FirstCheckDelay = 0,
                        CheckInterval = 1e12,
                    },
                };
            });

            if (expectRequest)
                AddUntilStep("checked", () => feed.Requests.Count > requests && !notifier!.IsChecking);
            else
                AddWaitStep("give it time to ask", 5);
        }

        private void checkNow(bool expectRequest = true)
        {
            int requests = 0;

            AddStep("check now", () =>
            {
                requests = feed.Requests.Count;
                notifier!.CheckNow();
            });

            if (expectRequest)
                AddUntilStep("checked", () => feed.Requests.Count > requests && !notifier!.IsChecking);
            else
                AddWaitStep("give it time to ask", 5);
        }

        private long nextReviewId = 100;

        private APIMapReviewActivityItem review(string reviewer, int flags, double minutesAgo, long setId = set_id, string artist = @"Cavetown",
                                                string title = @"Juliet", long? reviewId = null)
            => item(APIMapReviewActivityItem.KIND_REVIEW, reviewer, flags, minutesAgo, setId, artist, title, reviewId);

        private APIMapReviewActivityItem addedFlags(string reviewer, int flags, double minutesAgo, long? reviewId = null)
            => item(APIMapReviewActivityItem.KIND_FLAGS, reviewer, flags, minutesAgo, set_id, @"Cavetown", @"Juliet", reviewId);

        private APIMapReviewActivityItem answered(string owner, int fixedCount = 0, int wontFixCount = 0, int reopenedCount = 0, double minutesAgo = 1,
                                                  long setId = set_id, string artist = @"Cavetown", string title = @"Juliet", long? reviewId = null)
            => new APIMapReviewActivityItem
            {
                Kind = APIMapReviewActivityItem.KIND_ANSWERS,
                SetId = setId,
                Artist = artist,
                Title = title,
                ReviewId = reviewId ?? nextReviewId++,
                OwnerId = 77,
                OwnerUsername = owner,
                Fixed = fixedCount,
                WontFix = wontFixCount,
                Reopened = reopenedCount,
                At = feed.Now.AddMinutes(-minutesAgo),
            };

        private APIMapReviewActivityItem item(string kind, string reviewer, int flags, double minutesAgo, long setId, string artist, string title, long? reviewId)
            => new APIMapReviewActivityItem
            {
                Kind = kind,
                SetId = setId,
                Artist = artist,
                Title = title,
                ReviewId = reviewId ?? nextReviewId++,
                ReviewerId = 66,
                ReviewerUsername = reviewer,
                Flags = flags,
                At = feed.Now.AddMinutes(-minutesAgo),
            };

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);
            config?.Dispose();
            storage?.Dispose();
        }

        private partial class TestNotifier : MapReviewNotifier
        {
            public readonly List<long> Presented = new List<long>();

            public readonly List<(long SetId, long ReviewId, bool WithAnswered)> PresentedReviews = new List<(long, long, bool)>();

            protected override void PresentSet(long setId) => Presented.Add(setId);

            protected override void PresentReview(long setId, long reviewId, bool withAnswered) => PresentedReviews.Add((setId, reviewId, withAnswered));
        }

        /// <summary>
        /// Stands in for <c>GET /api/v2/me/map-review-activity</c> on a clock of its own: the items after the cursor up to
        /// now, oldest first, a page at a time, with the cursor and <c>more</c> as the server sends them, and answer items
        /// only to a request that asks for them.
        /// </summary>
        private class FakeActivityFeed
        {
            public DateTimeOffset Now { get; private set; } = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

            public readonly List<GetMapReviewActivityRequest> Requests = new List<GetMapReviewActivityRequest>();

            public int PageSize = 50;

            public bool Down;

            public bool AnswerWithoutCursor;

            private readonly List<APIMapReviewActivityItem> activity = new List<APIMapReviewActivityItem>();

            public void Add(APIMapReviewActivityItem item) => activity.Add(item);

            public void Advance(double minutes) => Now = Now.AddMinutes(minutes);

            public string CursorAt(DateTimeOffset time) => time.UtcDateTime.ToString(@"yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffff'Z'", CultureInfo.InvariantCulture);

            public bool Handle(APIRequest request)
            {
                if (request is not GetMapReviewActivityRequest ask)
                    return false;

                Requests.Add(ask);

                if (Down)
                {
                    ask.TriggerFailure(ReviewTestSetup.Refusal(HttpStatusCode.ServiceUnavailable, @"down"));
                    return true;
                }

                if (AnswerWithoutCursor)
                {
                    ask.TriggerSuccess(new APIMapReviewActivity());
                    return true;
                }

                if (ask.Since == null)
                {
                    ask.TriggerSuccess(new APIMapReviewActivity { Cursor = CursorAt(Now) });
                    return true;
                }

                var after = DateTimeOffset.Parse(ask.Since, CultureInfo.InvariantCulture);
                var due = activity.Where(i => i.At > after && i.At <= Now && (ask.Answers || !i.IsAnswers)).OrderBy(i => i.At).ToList();
                var page = due.Take(PageSize).ToList();
                bool more = due.Count > PageSize;

                ask.TriggerSuccess(new APIMapReviewActivity
                {
                    Cursor = CursorAt(more ? page[^1].At : Now),
                    More = more,
                    Items = page.Select(copy).ToList(),
                });

                return true;
            }

            private static APIMapReviewActivityItem copy(APIMapReviewActivityItem i) => new APIMapReviewActivityItem
            {
                Kind = i.Kind,
                SetId = i.SetId,
                Artist = i.Artist,
                Title = i.Title,
                ReviewId = i.ReviewId,
                ReviewerId = i.ReviewerId,
                ReviewerUsername = i.ReviewerUsername,
                Flags = i.Flags,
                OwnerId = i.OwnerId,
                OwnerUsername = i.OwnerUsername,
                Fixed = i.Fixed,
                WontFix = i.WontFix,
                Reopened = i.Reopened,
                At = i.At,
            };
        }
    }
}
