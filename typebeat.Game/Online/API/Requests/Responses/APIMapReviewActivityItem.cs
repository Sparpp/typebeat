// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One review's activity: on one of the player's own sets, a review started or flags added to an earlier one; or, on
    /// a review the player wrote, the set owner's answers to its flags. Or no review at all: somebody else's upload of a
    /// map the player owns or collaborates on, or an invite to a difficulty.
    /// </summary>
    public class APIMapReviewActivityItem
    {
        /// <summary>
        /// A review started after the cursor.
        /// </summary>
        public const string KIND_REVIEW = @"review";

        /// <summary>
        /// Flags added after the cursor to a review started before it.
        /// </summary>
        public const string KIND_FLAGS = @"flags";

        /// <summary>
        /// The set owner's answers after the cursor to flags of a review the player wrote (backlog 572). Sent only to a
        /// request that asks for them (<see cref="GetMapReviewActivityRequest.Answers"/>).
        /// </summary>
        public const string KIND_ANSWERS = @"answers";

        /// <summary>
        /// Somebody else uploaded a new version of a map the player owns or collaborates on. Sent only to a request that
        /// asks for them (<see cref="GetMapReviewActivityRequest.Uploads"/>).
        /// </summary>
        public const string KIND_UPLOAD = @"upload";

        /// <summary>
        /// The owner of a map invited the player to a difficulty of it. Sent only to a request that asks for them
        /// (<see cref="GetMapReviewActivityRequest.Invites"/>).
        /// </summary>
        public const string KIND_INVITE = @"invite";

        /// <summary>
        /// <see cref="KIND_REVIEW"/>, <see cref="KIND_FLAGS"/>, <see cref="KIND_ANSWERS"/>, <see cref="KIND_UPLOAD"/> or
        /// <see cref="KIND_INVITE"/>. Any other value is read as a review.
        /// </summary>
        [JsonProperty("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonProperty("set_id")]
        public long SetId { get; set; }

        [JsonProperty("artist")]
        public string Artist { get; set; } = string.Empty;

        [JsonProperty("title")]
        public string Title { get; set; } = string.Empty;

        [JsonProperty("review_id")]
        public long ReviewId { get; set; }

        [JsonProperty("reviewer_id")]
        public long ReviewerId { get; set; }

        [JsonProperty("reviewer_username")]
        public string ReviewerUsername { get; set; } = string.Empty;

        /// <summary>
        /// The live flags it brought: all of a new review's, or the ones just added. Not sent with answers.
        /// </summary>
        [JsonProperty("flags")]
        public int Flags { get; set; }

        /// <summary>
        /// Answers and invites only: the set's owner, who gave them.
        /// </summary>
        [JsonProperty("owner_id")]
        public long OwnerId { get; set; }

        /// <summary>
        /// Answers and invites only.
        /// </summary>
        [JsonProperty("owner_username")]
        public string OwnerUsername { get; set; } = string.Empty;

        /// <summary>
        /// Answers only: flags whose answer changed to fixed.
        /// </summary>
        [JsonProperty("fixed")]
        public int Fixed { get; set; }

        /// <summary>
        /// Answers only: flags whose answer changed to won't fix, or whose reason for it changed.
        /// </summary>
        [JsonProperty("wont_fix")]
        public int WontFix { get; set; }

        /// <summary>
        /// Answers only: flags whose answer was taken back, leaving them open again.
        /// </summary>
        [JsonProperty("reopened")]
        public int Reopened { get; set; }

        /// <summary>
        /// Uploads only.
        /// </summary>
        [JsonProperty("uploader_id")]
        public long UploaderId { get; set; }

        /// <summary>
        /// Uploads only.
        /// </summary>
        [JsonProperty("uploader_username")]
        public string UploaderUsername { get; set; } = string.Empty;

        /// <summary>
        /// Invites only.
        /// </summary>
        [JsonProperty("beatmap_id")]
        public long BeatmapId { get; set; }

        /// <summary>
        /// Invites only: the name of the difficulty.
        /// </summary>
        [JsonProperty("difficulty")]
        public string Difficulty { get; set; } = string.Empty;

        /// <summary>
        /// When its latest flags were placed, its latest answer given, its latest version uploaded, or the invite sent.
        /// </summary>
        [JsonProperty("at")]
        public DateTimeOffset At { get; set; }

        [JsonIgnore]
        public bool IsAddedFlags => Kind == KIND_FLAGS;

        [JsonIgnore]
        public bool IsAnswers => Kind == KIND_ANSWERS;

        [JsonIgnore]
        public bool IsUpload => Kind == KIND_UPLOAD;

        [JsonIgnore]
        public bool IsInvite => Kind == KIND_INVITE;
    }
}
