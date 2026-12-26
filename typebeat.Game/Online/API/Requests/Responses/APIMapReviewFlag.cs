// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Newtonsoft.Json;

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// One flag on a map review: what is wrong, where, and optionally what it should be.
    /// The same class carries flags read from the server, unsent drafts and the items of a submission.
    /// </summary>
    /// <remarks>
    /// The enumerations (<see cref="Kind"/>, <see cref="Severity"/>, <see cref="Scope"/>, <see cref="Part"/>,
    /// <see cref="Status"/>) stay strings on the wire and here, so a value this build does not know never fails
    /// a response; the values it does know are in <see cref="MapReviewWire"/>.
    /// A submission never sends <see cref="LocalId"/>, <see cref="Id"/>, <see cref="Status"/>, <see cref="Batch"/> or
    /// <see cref="Converted"/>: the submit request builds its body explicitly.
    /// </remarks>
    public class APIMapReviewFlag
    {
        /// <summary>
        /// The server id, or 0 for a draft that has not been sent.
        /// </summary>
        [JsonProperty("id")]
        public long Id { get; set; }

        /// <summary>
        /// The difficulty's online id; null if and only if the scope is <c>set</c> or <c>setting</c>.
        /// </summary>
        [JsonProperty("beatmap_id")]
        public long? BeatmapId { get; set; }

        [JsonProperty("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonProperty("severity")]
        public string Severity { get; set; } = string.Empty;

        [JsonProperty("scope")]
        public string Scope { get; set; } = string.Empty;

        /// <summary>
        /// Word and lines scope: the 0-based index of the (first) line among the difficulty's lines.
        /// </summary>
        [JsonProperty("line_index")]
        public int? LineIndex { get; set; }

        /// <summary>
        /// Lines scope: how many lines the run covers, at least 1.
        /// </summary>
        [JsonProperty("line_count")]
        public int? LineCount { get; set; }

        /// <summary>
        /// Word scope: the 0-based index into the line's units.
        /// </summary>
        [JsonProperty("unit_index")]
        public int? UnitIndex { get; set; }

        /// <summary>
        /// Word scope only: which part of the word is flagged.
        /// </summary>
        [JsonProperty("part")]
        public string? Part { get; set; }

        /// <summary>
        /// Part <c>boundary</c>: the 0-based index into the word's subdivision boundaries.
        /// </summary>
        [JsonProperty("boundary_index")]
        public int? BoundaryIndex { get; set; }

        /// <summary>
        /// Snapshot: the start of the (first) line's raw text, at most 400 characters.
        /// </summary>
        [JsonProperty("line_text")]
        public string? LineText { get; set; }

        /// <summary>
        /// Snapshot: the flagged word's text.
        /// </summary>
        [JsonProperty("word_text")]
        public string? WordText { get; set; }

        /// <summary>
        /// Snapshot: the time of the flagged thing, in milliseconds.
        /// </summary>
        [JsonProperty("anchor_ms")]
        public double? AnchorMs { get; set; }

        [JsonProperty("word_start_ms")]
        public double? WordStartMs { get; set; }

        [JsonProperty("word_end_ms")]
        public double? WordEndMs { get; set; }

        /// <summary>
        /// Detail: the time it should be at. For part <c>whole</c> it is where the word should start.
        /// </summary>
        [JsonProperty("target_ms")]
        public double? TargetMs { get; set; }

        /// <summary>
        /// Detail: how many pieces the word should have.
        /// </summary>
        [JsonProperty("target_count")]
        public int? TargetCount { get; set; }

        /// <summary>
        /// Detail: the word with <c>|</c> at each cut.
        /// </summary>
        [JsonProperty("target_split")]
        public string? TargetSplit { get; set; }

        /// <summary>
        /// Detail: the correct lyric text, or the written-out note.
        /// </summary>
        [JsonProperty("text")]
        public string? Text { get; set; }

        /// <summary>
        /// Setting scope: the editor screen the field is on, <see cref="MapReviewWire.SCREEN_SETUP"/> or
        /// <see cref="MapReviewWire.SCREEN_TIMING"/>.
        /// </summary>
        [JsonProperty("setting_screen")]
        public string? SettingScreen { get; set; }

        /// <summary>
        /// Setting scope: a stable key for the field on that screen, such as <c>setup/Resources/Background</c>. The
        /// server stores it as given.
        /// </summary>
        [JsonProperty("setting_key")]
        public string? SettingKey { get; set; }

        /// <summary>
        /// Setting scope: what the field is called, for display, such as <c>Resources: Background</c>.
        /// </summary>
        [JsonProperty("setting_label")]
        public string? SettingLabel { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// The owner's reason for marking the flag won't fix.
        /// </summary>
        [JsonProperty("resolution_note")]
        public string? ResolutionNote { get; set; }

        [JsonProperty("resolved_at")]
        public DateTimeOffset? ResolvedAt { get; set; }

        /// <summary>
        /// 1 for the review's first submission, then 2, 3 for flags added later.
        /// </summary>
        [JsonProperty("batch")]
        public int Batch { get; set; }

        [JsonProperty("created_at")]
        public DateTimeOffset CreatedAt { get; set; }

        /// <summary>
        /// Whether the difficulty was changed since, by somebody it was given to: their upload leaves the flag open.
        /// </summary>
        [JsonProperty("outdated")]
        public bool Outdated { get; set; }

        /// <summary>
        /// Drafts and submissions only: the md5 of the difficulty the flag was placed on.
        /// </summary>
        [JsonProperty("beatmap_md5")]
        public string? BeatmapMd5 { get; set; }

        /// <summary>
        /// Drafts only: a negative id, unique in the session. Kept in the draft file, never sent.
        /// </summary>
        [JsonProperty("local_id")]
        public long LocalId { get; set; }

        /// <summary>
        /// Drafts only: the part of the word first picked. A kind that takes the whole word moves <see cref="Part"/>,
        /// <see cref="BoundaryIndex"/> and <see cref="AnchorMs"/> off what was picked, so these keep it for when the kind
        /// changes back. Kept in the draft file, never sent.
        /// </summary>
        [JsonProperty("picked_part")]
        public string? PickedPart { get; set; }

        /// <summary>
        /// Drafts only: the boundary first picked, alongside <see cref="PickedPart"/>.
        /// </summary>
        [JsonProperty("picked_boundary_index")]
        public int? PickedBoundaryIndex { get; set; }

        /// <summary>
        /// Drafts only: the time of what was first picked, alongside <see cref="PickedPart"/>.
        /// </summary>
        [JsonProperty("picked_anchor_ms")]
        public double? PickedAnchorMs { get; set; }

        /// <summary>
        /// Drafts only: written by "Convert local changes to review" and not edited since. Converting again replaces such
        /// drafts; editing one takes it over, and it is kept. Kept in the draft file, never sent.
        /// </summary>
        [JsonProperty("converted")]
        public bool Converted { get; set; }

        /// <summary>
        /// Version history only: when what changed is sung in the newer version, if it still reads the same there. Never written.
        /// </summary>
        [JsonIgnore]
        public double? NewerMs { get; set; }

        [JsonIgnore]
        public bool IsDraft => Id == 0;

        /// <summary>
        /// A stable identity for pooling and popovers: the server id once sent, the local id before.
        /// </summary>
        [JsonIgnore]
        public long Key => IsDraft ? LocalId : Id;

        /// <summary>
        /// A copy that shares nothing with this flag: every member is a value or an immutable string.
        /// </summary>
        public APIMapReviewFlag Clone() => (APIMapReviewFlag)MemberwiseClone();
    }
}
