// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;

namespace typebeat.Game.Online
{
    /// <summary>
    /// Tells a map's owner when one of their maps is reviewed, or a reviewer adds flags to a review they already
    /// sent (backlog 556), unless <see cref="OsuSetting.NotifyOnMapReview"/> is off, and tells a reviewer when the
    /// map's owner answers the flags of their review (backlog 572), unless <see cref="OsuSetting.NotifyOnMapReviewAnswer"/>
    /// is off. Also tells who works on a map about others' uploads of it (<see cref="OsuSetting.NotifyOnMapUpload"/>), and
    /// a player who is invited to a difficulty (no setting of its own, so told while any of these is on), who can answer right there. It
    /// asks the server for all of it at once (<see cref="GetMapReviewActivityRequest"/>) soon after they sign in and then every five minutes while they
    /// stay signed in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each answer carries a cursor for the next ask, kept per player in <see cref="MapReviewActivityStore"/>, so a
    /// restart does not tell the player again and whatever happened while they were away is told on the next
    /// sign-in. A player's very first check asks from <see cref="BACKFILL_SINCE"/> instead, a one-time pass that
    /// tells them, marked as such, about the reviews and answers from before these notifications existed.
    /// </para>
    /// <para>
    /// The asking goes on while any setting is on, and each kind is told only while its own setting is on: what
    /// one setting would have told while it was off is dropped, so turning it back on starts from then. Turning all
    /// off stops the asking and drops the cursors; turning any back on starts from then, without that pass again.
    /// A server from before answers ignores the request for them and sends none.
    /// </para>
    /// <para>
    /// Everything here is quiet: a failed ask posts nothing, changes nothing and is tried again at the next check,
    /// and the server's answer to a signed-in player is never 401 or 403, so it cannot sign them out.
    /// </para>
    /// </remarks>
    public partial class MapReviewNotifier : Component
    {
        /// <summary>
        /// How long after signing in (or turning a setting on while all were off) the first check waits, so it does not
        /// compete with everything else signing in starts.
        /// </summary>
        public const double FIRST_CHECK_DELAY = 10_000;

        public const double CHECK_INTERVAL = 5 * 60 * 1000;

        /// <summary>
        /// Answers one check reads while the server says there is more. Past it the rest waits for the next check,
        /// which starts from where this one stopped.
        /// </summary>
        public const int MAX_PAGES_PER_CHECK = 10;

        /// <summary>
        /// Past this many items of one kind at once (reviews of the player's maps, answers to the player's reviews, or uploads),
        /// one notification per map sums them up instead of a stack of them.
        /// </summary>
        public const int MAX_SEPARATE_NOTIFICATIONS = 3;

        /// <summary>
        /// Where a player's very first check starts: before any review can exist, since map reviews went live in
        /// December 2026. Their first check therefore brings every review of their maps, and every answer to their own
        /// reviews, from before these notifications existed, once (the cursor it stores means it never happens again for
        /// them on this install).
        /// </summary>
        public const string BACKFILL_SINCE = @"2026-12-01T00:00:00Z";

        /// <summary>
        /// <see cref="FIRST_CHECK_DELAY"/>, settable for tests.
        /// </summary>
        public double FirstCheckDelay { get; set; } = FIRST_CHECK_DELAY;

        /// <summary>
        /// <see cref="CHECK_INTERVAL"/>, settable for tests.
        /// </summary>
        public double CheckInterval { get; set; } = CHECK_INTERVAL;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private INotificationOverlay notifications { get; set; } = null!;

        [Resolved]
        private BeatmapManager? beatmaps { get; set; }

        [Resolved]
        private OsuGame? game { get; set; }

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        /// <summary>
        /// <see cref="OsuSetting.NotifyOnMapReview"/>: the owner's notifications.
        /// </summary>
        private readonly Bindable<bool> reviewsEnabled = new Bindable<bool>();

        /// <summary>
        /// <see cref="OsuSetting.NotifyOnMapReviewAnswer"/>: the reviewer's notifications.
        /// </summary>
        private readonly Bindable<bool> answersEnabled = new Bindable<bool>();

        /// <summary>
        /// <see cref="OsuSetting.NotifyOnMapUpload"/>: others' uploads of the player's maps.
        /// </summary>
        private readonly Bindable<bool> uploadsEnabled = new Bindable<bool>();

        /// <summary>
        /// Whether any setting was on when last looked at, so only turning all off, or one back on from all off,
        /// starts or stops the asking.
        /// </summary>
        private bool asking;

        private IBindable<APIState> apiState = null!;
        private IBindable<APIUser> localUser = null!;

        private MapReviewActivityStore store = null!;

        /// <summary>
        /// When the next check is due, on this component's clock, or null while none can be made.
        /// </summary>
        private double? nextCheckAt;

        /// <summary>
        /// The check whose answer is awaited. An answer to any other is dropped, which is how a sign-out, a change of
        /// player or every setting being turned off discards a check already sent.
        /// </summary>
        private Check? running;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config, Storage storage)
        {
            store = new MapReviewActivityStore(storage);

            config.BindWith(OsuSetting.NotifyOnMapReview, reviewsEnabled);
            config.BindWith(OsuSetting.NotifyOnMapReviewAnswer, answersEnabled);
            config.BindWith(OsuSetting.NotifyOnMapUpload, uploadsEnabled);
            apiState = api.State.GetBoundCopy();
            localUser = api.LocalUser.GetBoundCopy();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            asking = anyEnabled;
            reviewsEnabled.BindValueChanged(_ => onSettingChanged());
            answersEnabled.BindValueChanged(_ => onSettingChanged());
            uploadsEnabled.BindValueChanged(_ => onSettingChanged());

            // The API changes these off the update thread.
            apiState.BindValueChanged(_ => Schedule(reschedule));
            localUser.BindValueChanged(_ => Schedule(reschedule), true);
        }

        protected override void Update()
        {
            base.Update();

            if (nextCheckAt is double due && Time.Current >= due)
                CheckNow();
        }

        /// <summary>
        /// Checks now if a check may be made and none is awaited, and starts the interval to the next one from now.
        /// </summary>
        public void CheckNow()
        {
            if (!canCheck)
            {
                nextCheckAt = null;
                return;
            }

            nextCheckAt = Time.Current + CheckInterval;

            if (running != null)
                return;

            long userId = api.LocalUser.Value.OnlineID;
            var (cursor, passMade) = store.Get(userId);

            // Until the one-time pass is made, a check continues it (or starts it from the beginning); after it, a
            // check with no cursor starts from now.
            running = new Check(userId, isPass: !passMade);
            send(running, passMade ? cursor : cursor ?? BACKFILL_SINCE);
        }

        /// <summary>
        /// Whether a check is waiting on the server.
        /// </summary>
        internal bool IsChecking => running != null;

        private bool anyEnabled => reviewsEnabled.Value || answersEnabled.Value || uploadsEnabled.Value;

        private bool canCheck => anyEnabled && api.State.Value == APIState.Online && api.LocalUser.Value.OnlineID > APIUser.SYSTEM_USER_ID;

        private void onSettingChanged()
        {
            if (anyEnabled == asking)
                return;

            asking = anyEnabled;

            if (!asking)
                store.ForgetCursors();

            reschedule();
        }

        private void reschedule()
        {
            abandon();
            nextCheckAt = canCheck ? Time.Current + FirstCheckDelay : null;
        }

        private void abandon()
        {
            if (running == null)
                return;

            var request = running.Request;
            running = null;
            request?.Cancel();
        }

        private void send(Check check, string? since)
        {
            var request = new GetMapReviewActivityRequest(since, answers: true, uploads: true, invites: true);
            check.Request = request;

            request.Success += answer => onAnswer(check, request, since, answer);
            request.Failure += _ => onFailure(check, request);

            api.Queue(request);
        }

        private void onAnswer(Check check, GetMapReviewActivityRequest request, string? since, APIMapReviewActivity answer)
        {
            if (running != check || check.Request != request)
                return;

            // Not this feed's answer: a server without the route answers the path with the player's profile.
            if (string.IsNullOrEmpty(answer.Cursor))
            {
                onFailure(check, request);
                return;
            }

            check.Take(answer);

            if (answer.More && check.Pages < MAX_PAGES_PER_CHECK && answer.Cursor != since)
            {
                send(check, answer.Cursor);
                return;
            }

            finish(check, caughtUp: !answer.More);
        }

        private void onFailure(Check check, GetMapReviewActivityRequest request)
        {
            if (running != check || check.Request != request)
                return;

            // Whatever the earlier answers of this check brought is still told; the rest waits for the next check.
            if (check.Cursor != null)
                finish(check, caughtUp: false);
            else
                running = null;
        }

        private void finish(Check check, bool caughtUp)
        {
            running = null;

            store.Set(check.UserId, check.Cursor!, passMade: !check.IsPass || caughtUp);
            post(check.Items, check.IsPass);
        }

        /// <summary>
        /// Tells each kind whose setting is on, each on its own: up to <see cref="MAX_SEPARATE_NOTIFICATIONS"/> items one
        /// notification each, past it one per map, which sums up the map's when there are several.
        /// </summary>
        private void post(IReadOnlyList<APIMapReviewActivityItem> items, bool beforeNotifications)
        {
            if (reviewsEnabled.Value)
                post(items.Where(i => !i.IsAnswers && !i.IsUpload && !i.IsInvite).ToList(), i => itemText(i, beforeNotifications), (all, _) => summaryText(all, beforeNotifications), i => PresentReview(i.SetId, i.ReviewId, withAnswered: false));

            // An answer item counting nothing has nothing to tell.
            if (answersEnabled.Value)
            {
                post(items.Where(i => i.IsAnswers && i.Fixed + i.WontFix + i.Reopened > 0).ToList(), i => answerText(i, beforeNotifications),
                    (all, onlyMap) => answersSummaryText(all, onlyMap, beforeNotifications), i => PresentReview(i.SetId, i.ReviewId, withAnswered: true));
            }

            // An upload has no review: its id reads as 0, which opens the map without selecting one.
            // Older ones are no news, and nothing would mark them as old.
            if (uploadsEnabled.Value && !beforeNotifications)
            {
                post(items.Where(i => i.IsUpload).ToList(), i => MapReviewNotificationStrings.Uploaded(i.UploaderUsername, mapName(i)),
                    (all, onlyMap) => summaryOf(all, onlyMap, MapReviewNotificationStrings.NewUploads(all.Count)), i => PresentReview(i.SetId, i.ReviewId, withAnswered: false));
            }

            // One each however many, as each needs its own answer.
            long userId = api.LocalUser.Value.OnlineID;

            foreach (var invite in items.Where(i => i.IsInvite))
                notifications.Post(new MapReviewNotification(CollaboratorStrings.Invited(invite.OwnerUsername, invite.Difficulty, mapName(invite)), () => offer(invite, userId)));
        }

        private void offer(APIMapReviewActivityItem invite, long userId)
        {
            dialogOverlay?.Push(new CollaboratorInviteDialog(invite.OwnerUsername, invite.Difficulty, mapName(invite),
                accept: () => answer(MapCollaboratorsRequest.Accept(invite.SetId, invite.BeatmapId), () =>
                {
                    game?.RefreshMapReviews((int)invite.SetId);
                    notifications.Post(new SimpleNotification
                    {
                        Text = CollaboratorStrings.Accepted(invite.Difficulty, mapName(invite)),
                        Activated = () =>
                        {
                            game?.ShowBeatmapSet((int)invite.SetId);
                            return true;
                        },
                    });
                }),
                decline: () => answer(MapCollaboratorsRequest.End(invite.SetId, invite.BeatmapId, userId))));

            void answer(MapCollaboratorsRequest request, Action? done = null)
            {
                // Another player may have signed in since.
                if (api.LocalUser.Value.OnlineID != userId)
                    return;

                request.Success += _ => done?.Invoke();
                request.Failure += e => notifications.Post(new SimpleErrorNotification { Text = CollaboratorStrings.FailureOf(e) });
                api.Queue(request);
            }
        }

        private void post(IReadOnlyList<APIMapReviewActivityItem> items, Func<APIMapReviewActivityItem, LocalisableString> text,
                          Func<IReadOnlyList<APIMapReviewActivityItem>, bool, LocalisableString> summary, Action<APIMapReviewActivityItem> present)
        {
            if (items.Count == 0)
                return;

            if (items.Count > MAX_SEPARATE_NOTIFICATIONS)
            {
                var maps = items.GroupBy(i => i.SetId).Select(map => map.ToArray()).ToArray();

                foreach (var map in maps)
                {
                    if (map.Length == 1)
                        postItem(map[0]);
                    else
                        notifications.Post(new MapReviewNotification(summary(map, maps.Length == 1), () => PresentSet(map[0].SetId)));
                }

                return;
            }

            foreach (var item in items)
                postItem(item);

            void postItem(APIMapReviewActivityItem item) => notifications.Post(new MapReviewNotification(text(item), () => present(item)));
        }

        private static string mapName(APIMapReviewActivityItem item)
            => string.IsNullOrWhiteSpace(item.Artist) ? item.Title : $@"{item.Artist} - {item.Title}";

        private static LocalisableString itemText(APIMapReviewActivityItem item, bool beforeNotifications)
        {
            string map = mapName(item);

            if (item.IsAddedFlags)
            {
                return beforeNotifications
                    ? MapReviewNotificationStrings.AddedFlagsBeforeNotifications(item.ReviewerUsername, map, item.Flags)
                    : MapReviewNotificationStrings.AddedFlags(item.ReviewerUsername, map, item.Flags);
            }

            return beforeNotifications
                ? MapReviewNotificationStrings.ReviewedBeforeNotifications(item.ReviewerUsername, map, item.Flags)
                : MapReviewNotificationStrings.Reviewed(item.ReviewerUsername, map, item.Flags);
        }

        private static LocalisableString summaryText(IReadOnlyList<APIMapReviewActivityItem> items, bool beforeNotifications)
        {
            string map = mapName(items[0]);

            if (beforeNotifications)
                return MapReviewNotificationStrings.ReviewsBeforeNotifications(items.Count, map);

            return items.Any(i => i.IsAddedFlags)
                ? MapReviewNotificationStrings.ReviewsWithNewFlags(items.Count, map)
                : MapReviewNotificationStrings.NewReviews(items.Count, map);
        }

        private static LocalisableString answersSummaryText(IReadOnlyList<APIMapReviewActivityItem> items, bool onlyMap, bool beforeNotifications)
        {
            var text = beforeNotifications
                ? MapReviewNotificationStrings.AnsweredReviewsBeforeNotifications(items.Count)
                : MapReviewNotificationStrings.AnsweredReviews(items.Count);

            return summaryOf(items, onlyMap, text);
        }

        private static LocalisableString summaryOf(IReadOnlyList<APIMapReviewActivityItem> items, bool onlyMap, LocalisableString text)
            => onlyMap ? text : LocalisableString.Interpolate($@"{mapName(items[0])}: {text}");

        private static LocalisableString answerText(APIMapReviewActivityItem item, bool beforeNotifications)
        {
            var counts = MapReviewNotificationStrings.AnswerCounts(item.Fixed, item.WontFix, item.Reopened);

            return beforeNotifications
                ? MapReviewNotificationStrings.AnsweredBeforeNotifications(item.OwnerUsername, mapName(item), counts)
                : MapReviewNotificationStrings.Answered(item.OwnerUsername, mapName(item), counts);
        }

        /// <summary>
        /// What clicking a notification about one review does: opens the map in the editor with that review showing, when the map
        /// is in the local library, or else its page (<see cref="OsuGame.PresentMapReview"/>). For answers to the player's own review, that is with
        /// its answered flags on show.
        /// </summary>
        protected virtual void PresentReview(long setId, long reviewId, bool withAnswered)
        {
            if (setId > 0 && setId <= int.MaxValue)
                game?.PresentMapReview((int)setId, reviewId, withAnswered);
        }

        /// <summary>
        /// What clicking a notification summing up several reviews of one set does: shows the set at song select when it is in
        /// the local library, or else its page.
        /// </summary>
        protected virtual void PresentSet(long setId)
        {
            if (game == null || beatmaps == null || setId <= 0 || setId > int.MaxValue)
                return;

            int onlineId = (int)setId;
            var local = beatmaps.QueryBeatmapSet(s => s.OnlineID == onlineId && !s.DeletePending);

            if (local != null)
                game.PresentBeatmap(local.PerformRead(s => s.Detach()));
            else
                game.ShowBeatmapSet(onlineId);
        }

        protected override void Dispose(bool isDisposing)
        {
            abandon();
            base.Dispose(isDisposing);
        }

        /// <summary>
        /// One check: possibly several answers, read one after another while the server says there is more, whose
        /// items are merged per review (and kind), uploads per map and uploader, and told together at the end.
        /// </summary>
        private class Check
        {
            public readonly long UserId;

            /// <summary>
            /// Whether this check belongs to the player's one-time pass over the reviews from before notifications.
            /// </summary>
            public readonly bool IsPass;

            public GetMapReviewActivityRequest? Request;

            /// <summary>
            /// The cursor of the last answer read, null before the first.
            /// </summary>
            public string? Cursor;

            public int Pages;

            public readonly List<APIMapReviewActivityItem> Items = new List<APIMapReviewActivityItem>();

            public Check(long userId, bool isPass)
            {
                UserId = userId;
                IsPass = isPass;
            }

            public void Take(APIMapReviewActivity answer)
            {
                Pages++;
                Cursor = answer.Cursor;

                foreach (var item in answer.Items)
                {
                    if (item.IsInvite)
                    {
                        Items.Add(item);
                        continue;
                    }

                    // A review whose submissions or answers straddle two answers is one item, as the server sends within
                    // one. Answers to a review and flags added to one are never merged with each other.
                    // Uploads have no review, so they are one item per map and uploader.
                    var earlier = Items.FirstOrDefault(i => i.IsUpload == item.IsUpload && i.IsAnswers == item.IsAnswers
                                                                                       && (item.IsUpload
                                                                                           ? i.SetId == item.SetId && i.UploaderId == item.UploaderId
                                                                                           : i.ReviewId == item.ReviewId));

                    if (earlier == null)
                    {
                        Items.Add(item);
                        continue;
                    }

                    earlier.Flags += item.Flags;
                    earlier.Fixed += item.Fixed;
                    earlier.WontFix += item.WontFix;
                    earlier.Reopened += item.Reopened;
                    earlier.At = item.At;
                }
            }
        }

        private partial class MapReviewNotification : SimpleNotification
        {
            public MapReviewNotification(LocalisableString text, Action present)
            {
                Text = text;

                Activated = () =>
                {
                    present();
                    return true;
                };
            }

            [BackgroundDependencyLoader]
            private void load(OsuColour colours)
            {
                Icon = FontAwesome.Solid.Flag;
                IconColour = colours.Orange1;
            }
        }
    }
}
