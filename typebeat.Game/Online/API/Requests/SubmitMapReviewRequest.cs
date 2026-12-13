// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using Newtonsoft.Json;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Sends flags as the caller's review of a set's latest version, starting the review or adding to it:
    /// <c>POST /api/v2/beatmapsets/{setId}/reviews</c> with <c>{"version_no": n, "flags": [...]}</c>,
    /// answering with the caller's whole review.
    /// </summary>
    /// <remarks>
    /// Each flag carries only the fields from <c>beatmap_id</c> through <c>text</c> plus <c>beatmap_md5</c> and the
    /// three setting fields;
    /// the local id, server id, status and batch belong to the client or the server and are never sent.
    /// A field with no value is left out rather than sent as null, since the contract calls the fields a scope
    /// does not use absent.
    /// The body is built when the request is made, so later edits to the drafts do not change what is sent.
    /// </remarks>
    public class SubmitMapReviewRequest : APIRequest<APIMapReview>
    {
        private static readonly JsonSerializerSettings omit_nulls = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };

        public long SetId { get; }

        public int VersionNo { get; }

        /// <summary>
        /// The JSON body exactly as it will be sent.
        /// </summary>
        public string Body { get; }

        public SubmitMapReviewRequest(long setId, int versionNo, IEnumerable<APIMapReviewFlag> flags)
        {
            ArgumentNullException.ThrowIfNull(flags);

            SetId = setId;
            VersionNo = versionNo;
            Body = JsonConvert.SerializeObject(new
            {
                version_no = versionNo,
                flags = flags.Select(submitted).ToList(),
            }, omit_nulls);
        }

        private static object submitted(APIMapReviewFlag flag) => new
        {
            beatmap_id = flag.BeatmapId,
            kind = flag.Kind,
            severity = flag.Severity,
            scope = flag.Scope,
            line_index = flag.LineIndex,
            line_count = flag.LineCount,
            unit_index = flag.UnitIndex,
            part = flag.Part,
            boundary_index = flag.BoundaryIndex,
            line_text = flag.LineText,
            word_text = flag.WordText,
            anchor_ms = flag.AnchorMs,
            word_start_ms = flag.WordStartMs,
            word_end_ms = flag.WordEndMs,
            target_ms = flag.TargetMs,
            target_count = flag.TargetCount,
            target_split = flag.TargetSplit,
            text = flag.Text,
            beatmap_md5 = flag.BeatmapMd5,
            setting_screen = flag.SettingScreen,
            setting_key = flag.SettingKey,
            setting_label = flag.SettingLabel,
        };

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Post;
            req.ContentType = @"application/json";
            req.AddRaw(Body);
            return req;
        }

        protected override string Target => $@"beatmapsets/{SetId}/reviews";
    }
}
