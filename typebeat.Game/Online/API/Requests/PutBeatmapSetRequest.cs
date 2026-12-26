// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using osu.Framework.IO.Network;
using osu.Framework.Localisation;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit.Submission;

namespace typebeat.Game.Online.API.Requests
{
    public class PutBeatmapSetRequest : APIRequest<PutBeatmapSetResponse>
    {
        public const string BASE_VERSION_HEADER = @"X-Base-Version";

        protected override string Uri
        {
            get
            {
                if (API!.Endpoints.BeatmapSubmissionServiceUrl == null)
                    throw new NotSupportedException("Beatmap submission not supported in this configuration!");

                return $@"{API!.Endpoints.BeatmapSubmissionServiceUrl}/beatmapsets";
            }
        }

        protected override string Target => throw new NotSupportedException();

        [JsonProperty("beatmapset_id")]
        public uint? BeatmapSetID { get; init; }

        [JsonProperty("beatmaps_to_create")]
        public uint BeatmapsToCreate { get; init; }

        [JsonProperty("beatmaps_to_keep")]
        public uint[] BeatmapsToKeep { get; init; } = [];

        [JsonProperty("target")]
        public BeatmapSubmissionTarget SubmissionTarget { get; init; }

        /// <summary>
        /// Whether the mapset is flagged as containing explicit content.
        /// </summary>
        /// <remarks>
        /// Optional on the wire: a server that predates the flag ignores the unknown member, and a
        /// client that predates it sends nothing, which the server reads as false.
        /// </remarks>
        [JsonProperty("explicit")]
        public bool ExplicitContent { get; init; }

        /// <summary>
        /// The <see cref="APISong.Key"/> of the song the mapper picked, or null (and then left out) without a pick.
        /// </summary>
        [JsonProperty("song", NullValueHandling = NullValueHandling.Ignore)]
        public string? Song { get; init; }

        /// <summary>
        /// The online version the submitted copy came from, 0 when that is not known. Sent as a header; on a map others work on
        /// the server answers 412 if it is not the latest.
        /// </summary>
        [JsonIgnore]
        public int BaseVersionNo { get; set; }

        private PutBeatmapSetRequest()
        {
        }

        public static PutBeatmapSetRequest CreateNew(uint beatmapCount, BeatmapSubmissionSettings settings) => new PutBeatmapSetRequest
        {
            BeatmapsToCreate = beatmapCount,
            SubmissionTarget = settings.Target.Value,
            ExplicitContent = settings.ExplicitContent.Value,
            Song = settings.Song.Value?.Key,
        };

        public static PutBeatmapSetRequest UpdateExisting(uint beatmapSetId, IEnumerable<uint> beatmapsToKeep, uint beatmapsToCreate, BeatmapSubmissionSettings settings) => new PutBeatmapSetRequest
        {
            BeatmapSetID = beatmapSetId,
            BeatmapsToKeep = beatmapsToKeep.ToArray(),
            BeatmapsToCreate = beatmapsToCreate,
            SubmissionTarget = settings.Target.Value,
            ExplicitContent = settings.ExplicitContent.Value,
            Song = settings.Song.Value?.Key,
        };

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Put;
            req.ContentType = @"application/json";
            req.AddHeader(BASE_VERSION_HEADER, $@"{BaseVersionNo}");
            req.AddRaw(JsonConvert.SerializeObject(this));
            return req;
        }
    }

    [JsonConverter(typeof(StringEnumConverter))]
    public enum BeatmapSubmissionTarget
    {
        [LocalisableDescription(typeof(BeatmapSubmissionStrings), nameof(BeatmapSubmissionStrings.BeatmapSubmissionTargetWIP))]
        WIP,

        [LocalisableDescription(typeof(BeatmapSubmissionStrings), nameof(BeatmapSubmissionStrings.BeatmapSubmissionTargetPending))]
        Pending,

        [LocalisableDescription(typeof(BeatmapSubmissionStrings), nameof(BeatmapSubmissionStrings.BeatmapSubmissionTargetUnranked))]
        Unranked,
    }
}
