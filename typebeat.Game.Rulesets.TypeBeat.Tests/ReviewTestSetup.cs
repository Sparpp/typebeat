// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using osu.Framework.Bindables;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests
{
    /// <summary>
    /// Map review test support: stamps a test map with the online identity reviews need, builds listings as an
    /// owner and as a reviewer would receive them, and stands in for the server's six review routes on a
    /// <see cref="DummyAPIAccess"/>, recording every request it is sent.
    /// </summary>
    /// <remarks>
    /// The fake server keeps <see cref="List"/> as its state and answers with copies made through JSON, so the
    /// client never shares an object with it, as over the wire. It mirrors only the server rules a client test
    /// needs (the owner cannot submit, batches count up); <see cref="Refuse"/> covers the rest.
    /// </remarks>
    public class ReviewTestSetup
    {
        public const long SET_ID = 7001;
        public const long BEATMAP_ID = 7101;

        /// <summary>
        /// A second live difficulty of the set, for tests that need one.
        /// </summary>
        public const long OTHER_BEATMAP_ID = 7102;

        /// <summary>
        /// The owner when the local player is reviewing.
        /// </summary>
        public const long OWNER_ID = 55;

        /// <summary>
        /// A player other than the owner and the local player, the author of the listings' existing reviews.
        /// </summary>
        public const long OTHER_REVIEWER_ID = 66;

        public const int ROUND = 3;

        /// <summary>
        /// The md5 every stamped difficulty and every listing agree on: 32 lowercase hex characters.
        /// </summary>
        public const string MD5 = @"0123456789abcdef0123456789abcdef";

        public const string OTHER_MD5 = @"fedcba9876543210fedcba9876543210";

        /// <summary>
        /// Gives a test difficulty the online identity of an uploaded map: a set (created when missing) that lists
        /// it, both online ids, and the md5 the listings report.
        /// </summary>
        public static void Stamp(BeatmapInfo beatmap, long setId = SET_ID, long beatmapId = BEATMAP_ID, string md5 = MD5)
        {
            beatmap.BeatmapSet ??= new BeatmapSetInfo();
            beatmap.BeatmapSet.OnlineID = (int)setId;

            if (!beatmap.BeatmapSet.Beatmaps.Contains(beatmap))
                beatmap.BeatmapSet.Beatmaps.Add(beatmap);

            beatmap.OnlineID = (int)beatmapId;
            beatmap.MD5Hash = md5;
        }

        /// <summary>
        /// A listing as the local player receives it when reviewing someone else's map: reviewable, on
        /// <see cref="ROUND"/>, with the stamped difficulty live and one review by <see cref="OTHER_REVIEWER_ID"/>.
        /// </summary>
        public static APIMapReviewList ReviewerList() => new APIMapReviewList
        {
            SetId = SET_ID,
            OwnerId = OWNER_ID,
            Reviewable = true,
            VersionNo = ROUND,
            Beatmaps = { LiveBeatmap() },
            Reviews =
            {
                CreateReview(501, OTHER_REVIEWER_ID, CreateFlag(9001), CreateFlag(9002, beatmapId: OTHER_BEATMAP_ID)),
            },
        };

        /// <summary>
        /// A listing as the owner (the local player, <paramref name="ownerId"/>) receives it: two reviews by others,
        /// one with a flag on another difficulty and one set-wide.
        /// </summary>
        public static APIMapReviewList OwnerList(long ownerId = DummyAPIAccess.DUMMY_USER_ID) => new APIMapReviewList
        {
            SetId = SET_ID,
            OwnerId = ownerId,
            Reviewable = true,
            VersionNo = ROUND,
            Beatmaps = { LiveBeatmap() },
            Reviews =
            {
                CreateReview(501, OTHER_REVIEWER_ID,
                    CreateFlag(9001),
                    CreateFlag(9002, beatmapId: OTHER_BEATMAP_ID),
                    CreateFlag(9003, scope: MapReviewWire.SCOPE_SET)),
                CreateReview(502, OTHER_REVIEWER_ID + 1, CreateFlag(9004, batch: 2)),
            },
        };

        public static APIMapReviewBeatmap LiveBeatmap(long id = BEATMAP_ID, string checksum = MD5) => new APIMapReviewBeatmap
        {
            Id = id,
            Version = @"Normal",
            Checksum = checksum,
        };

        public static APIMapReview CreateReview(long id, long userId, params APIMapReviewFlag[] flags) => new APIMapReview
        {
            Id = id,
            VersionNo = ROUND,
            Current = true,
            UserId = userId,
            User = new APIUser { Id = (int)userId, Username = $@"player {userId}" },
            CreatedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch,
            Flags = flags.ToList(),
        };

        /// <summary>
        /// A submitted flag: a whole-word "too early" on the first word of the first line unless told otherwise.
        /// </summary>
        public static APIMapReviewFlag CreateFlag(long id, long beatmapId = BEATMAP_ID, string scope = MapReviewWire.SCOPE_WORD, string status = MapReviewWire.STATUS_OPEN,
                                                  int batch = 1)
        {
            var flag = CreateDraft(scope);
            flag.Id = id;
            flag.BeatmapId = MapReviewWire.NamesNoDifficulty(scope) ? null : beatmapId;
            flag.Status = status;
            flag.Batch = batch;
            flag.CreatedAt = DateTimeOffset.UnixEpoch;
            return flag;
        }

        /// <summary>
        /// An unsent flag as a placing gesture would build it, before the session stamps its identity.
        /// </summary>
        public static APIMapReviewFlag CreateDraft(string scope = MapReviewWire.SCOPE_WORD)
        {
            var flag = new APIMapReviewFlag
            {
                Kind = MapReviewWire.KIND_EARLY,
                Severity = MapReviewWire.SEVERITY_MUST_FIX,
                Scope = scope,
            };

            if (scope == MapReviewWire.SCOPE_WORD)
            {
                flag.LineIndex = 0;
                flag.UnitIndex = 0;
                flag.Part = MapReviewWire.PART_WHOLE;
                flag.LineText = @"hello world";
                flag.WordText = @"hello";
                flag.AnchorMs = 1000;
                flag.WordStartMs = 1000;
                flag.WordEndMs = 1900;
                flag.TargetMs = 1100;
            }

            // A setting is flagged with a note only.
            if (scope == MapReviewWire.SCOPE_SETTING)
            {
                flag.Kind = MapReviewWire.KIND_OTHER;
                flag.SettingScreen = MapReviewWire.SCREEN_SETUP;
                flag.SettingKey = @"setup/Resources/Background";
                flag.SettingLabel = @"Resources: Background";
            }

            return flag;
        }

        /// <summary>
        /// Deletes every player's unsent flags from <paramref name="storage"/>, and the review copies with their held edits
        /// and base records. They are kept on disk per player, set or difficulty, so a test that left some would hand them to
        /// the next; call this in a scene's set-up steps, before the editor loads.
        /// </summary>
        public static void ClearReviewFiles(Storage storage)
        {
            storage.DeleteDirectory(ReviewDraftStore.DIRECTORY);
            storage.DeleteDirectory(ReviewCopyCache.DIRECTORY);
        }

        public static APIException Refusal(HttpStatusCode status, string message) => new APIException(message, null, status);

        /// <summary>
        /// The server's state: what a listing returns, and what the writes change.
        /// </summary>
        public APIMapReviewList List { get; set; } = ReviewerList();

        /// <summary>
        /// Every review request received, in order, answered or not.
        /// </summary>
        public readonly List<APIRequest> Requests = new List<APIRequest>();

        /// <summary>
        /// While set, writes are recorded but left unanswered (in flight) until <see cref="ReleaseHeld"/>.
        /// </summary>
        public bool HoldWrites { get; set; }

        /// <summary>
        /// While set, listings are recorded but left unanswered until <see cref="ReleaseHeld"/>.
        /// </summary>
        public bool HoldListings { get; set; }

        /// <summary>
        /// When it returns an exception for a request, that request fails with it instead of being answered.
        /// </summary>
        public Func<APIRequest, Exception?>? Refuse { get; set; }

        private readonly List<APIRequest> held = new List<APIRequest>();

        /// <summary>
        /// Who sent each request, as the real server reads it from the token the request went out with.
        /// </summary>
        private readonly Dictionary<APIRequest, long> callers = new Dictionary<APIRequest, long>();

        private DummyAPIAccess? api;

        private long nextFlagId = 20000;
        private long nextReviewId = 800;

        public IEnumerable<T> RequestsOf<T>() where T : APIRequest => Requests.OfType<T>();

        /// <summary>
        /// Answers the six review requests on <paramref name="dummyApi"/>; anything else goes to
        /// <paramref name="otherRequests"/> (unhandled when null).
        /// </summary>
        public void Install(DummyAPIAccess dummyApi, Func<APIRequest, bool>? otherRequests = null)
        {
            api = dummyApi;

            dummyApi.HandleRequest = request =>
            {
                if (!isReviewRequest(request))
                    return otherRequests?.Invoke(request) ?? false;

                Requests.Add(request);
                callers[request] = callerId;

                if (request is GetMapReviewsRequest ? HoldListings : HoldWrites)
                {
                    held.Add(request);
                    return true;
                }

                answer(request);
                return true;
            };
        }

        /// <summary>
        /// Answers every held request now, in the order they arrived.
        /// </summary>
        public void ReleaseHeld()
        {
            var toAnswer = held.ToList();
            held.Clear();

            foreach (var request in toAnswer)
                answer(request);
        }

        private static bool isReviewRequest(APIRequest request) => request is GetMapReviewsRequest or SubmitMapReviewRequest or WithdrawMapReviewFlagRequest
                                                                       or EditMapReviewFlagRequest or ResolveMapReviewFlagRequest or HideMapReviewRequest
                                                                       or DeleteMapReviewRequest;

        private long callerId => api?.LocalUser.Value.OnlineID ?? DummyAPIAccess.DUMMY_USER_ID;

        private long callerOf(APIRequest request) => callers.TryGetValue(request, out long caller) ? caller : callerId;

        private void answer(APIRequest request)
        {
            if (Refuse?.Invoke(request) is Exception refusal)
            {
                request.TriggerFailure(refusal);
                return;
            }

            switch (request)
            {
                case GetMapReviewsRequest get:
                    get.TriggerSuccess(copy(List));
                    break;

                case SubmitMapReviewRequest submit:
                    if (List.OwnerId == callerOf(submit))
                    {
                        submit.TriggerFailure(Refusal(HttpStatusCode.UnprocessableEntity, @"You can't review your own map."));
                        break;
                    }

                    submit.TriggerSuccess(copy(acceptSubmission(submit)));
                    break;

                case WithdrawMapReviewFlagRequest withdraw:
                    if (reviewOfFlag(withdraw.FlagId) is not APIMapReview withdrawnFrom)
                    {
                        withdraw.TriggerFailure(Refusal(HttpStatusCode.NotFound, @"not found"));
                        break;
                    }

                    withdrawnFrom.Flags.RemoveAll(f => f.Id == withdraw.FlagId);
                    withdraw.TriggerSuccess(copy(withdrawnFrom));
                    break;

                case EditMapReviewFlagRequest edit:
                    if (reviewOfFlag(edit.FlagId) is not APIMapReview editedIn)
                    {
                        edit.TriggerFailure(Refusal(HttpStatusCode.NotFound, @"not found"));
                        break;
                    }

                    // Only what the reviewer says changes; a detail left out of the body is cleared.
                    var change = JObject.Parse(edit.Body);
                    var edited = editedIn.Flags.Single(f => f.Id == edit.FlagId);
                    edited.Kind = change["kind"]!.Value<string>()!;
                    edited.Severity = change["severity"]!.Value<string>()!;
                    edited.TargetMs = change["target_ms"]?.Value<double>();
                    edited.TargetCount = change["target_count"]?.Value<int>();
                    edited.TargetSplit = change["target_split"]?.Value<string>();
                    edited.Text = change["text"]?.Value<string>();
                    edit.TriggerSuccess(copy(editedIn));
                    break;

                case ResolveMapReviewFlagRequest resolve:
                    if (reviewOfFlag(resolve.FlagId) is not APIMapReview resolvedIn)
                    {
                        resolve.TriggerFailure(Refusal(HttpStatusCode.NotFound, @"not found"));
                        break;
                    }

                    var flag = resolvedIn.Flags.Single(f => f.Id == resolve.FlagId);
                    flag.Status = resolve.Status;
                    flag.ResolutionNote = resolve.Note;
                    flag.ResolvedAt = resolve.Status == MapReviewWire.STATUS_OPEN ? null : DateTimeOffset.UnixEpoch;
                    resolve.TriggerSuccess(copy(resolvedIn));
                    break;

                case HideMapReviewRequest hide:
                    var hidden = List.Reviews.Single(r => r.Id == hide.ReviewId);
                    hidden.Hidden = hide.Hidden;
                    hide.TriggerSuccess(copy(hidden));
                    break;

                case DeleteMapReviewRequest delete:
                    List.Reviews.RemoveAll(r => r.Id == delete.ReviewId);
                    delete.TriggerSuccess(new APIMapReviewDeleted { Deleted = true });
                    break;
            }
        }

        private APIMapReview acceptSubmission(SubmitMapReviewRequest submit)
        {
            var body = JObject.Parse(submit.Body);
            var flags = body["flags"]!.ToObject<List<APIMapReviewFlag>>()!;

            long caller = callerOf(submit);
            var review = List.Reviews.FirstOrDefault(r => r.UserId == caller && r.Current);

            if (review == null)
            {
                review = CreateReview(nextReviewId++, caller);
                review.VersionNo = body["version_no"]!.Value<int>();
                List.Reviews.Insert(0, review);
            }

            int batch = review.Flags.Count == 0 ? 1 : review.Flags.Max(f => f.Batch) + 1;

            foreach (var flag in flags)
            {
                flag.Id = nextFlagId++;
                flag.Status = MapReviewWire.STATUS_OPEN;
                flag.Batch = batch;
                flag.CreatedAt = DateTimeOffset.UnixEpoch;
                review.Flags.Add(flag);
            }

            return review;
        }

        private APIMapReview? reviewOfFlag(long flagId) => List.Reviews.FirstOrDefault(r => r.Flags.Any(f => f.Id == flagId));

        private static T copy<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value))!;

        /// <summary>
        /// Keeps every notification posted, so a test can read the session's feedback.
        /// </summary>
        public class RecordingNotifications : INotificationOverlay
        {
            public readonly List<Notification> Posted = new List<Notification>();

            public IEnumerable<string> Texts => Posted.OfType<SimpleNotification>().Select(n => n.Text.ToString());

            public void Post(Notification notification) => Posted.Add(notification);

            public void Hide()
            {
            }

            public IBindable<int> UnreadCount { get; } = new Bindable<int>();

            public IEnumerable<Notification> AllNotifications => Posted;
        }
    }
}
