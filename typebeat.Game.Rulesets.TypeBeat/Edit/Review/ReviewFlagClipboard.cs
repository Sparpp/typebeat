// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using osu.Framework.Logging;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// A copied review flag, as a payload of the editor's string clipboard (<c>EditorClipboard.Content</c>) beside the lyric
    /// editor's own (<see cref="LyricTimingClipboard"/>), told apart by its <c>type</c>. It is the one slot they all share,
    /// so whatever was copied last is what the clipboard holds: copying lines after a flag means there is no flag to
    /// paste, and the lyric paste reads a flag payload as foreign content.
    ///
    /// <para>
    /// Only what a reviewer says about a flag travels: its kind, severity and detail. Where the flag was placed does not,
    /// since a paste puts it on a new spot (<see cref="ReviewFlagPopover.PasteFlag"/>).
    /// </para>
    /// <para>
    /// The strip's Copy flags copies every flag on the selected words instead (<see cref="FlagsPayload"/>): each keeps
    /// which of the copied words it was on, counted from the first, and which part of that word, so Paste flags puts them
    /// down on the words from the paste's first selected word on as the word timing paste lays copied words out
    /// (<see cref="PlacedFlag.PlaceOn"/>). A paste into the popover takes the first of them.
    /// </para>
    /// </summary>
    public static class ReviewFlagClipboard
    {
        private const string flag_type = "typebeat-review-flag";
        private const string flags_type = "typebeat-review-flags";

        public class FlagPayload
        {
            [JsonProperty("type")]
            public string Type = flag_type;

            [JsonProperty("kind")]
            public string Kind = string.Empty;

            [JsonProperty("severity")]
            public string Severity = string.Empty;

            [JsonProperty("target_ms", NullValueHandling = NullValueHandling.Ignore)]
            public double? TargetMs;

            [JsonProperty("target_count", NullValueHandling = NullValueHandling.Ignore)]
            public int? TargetCount;

            [JsonProperty("target_split", NullValueHandling = NullValueHandling.Ignore)]
            public string? TargetSplit;

            [JsonProperty("text", NullValueHandling = NullValueHandling.Ignore)]
            public string? Text;

            /// <summary>Where the flagged spot was, which a time it should be at is measured from; null when unknown (a copy made before it was kept).</summary>
            [JsonProperty("anchor_ms", NullValueHandling = NullValueHandling.Ignore)]
            public double? AnchorMs;

            /// <summary>The copied flag's kind, severity and detail, as a flag with no place.</summary>
            public APIMapReviewFlag ToFlag() => new APIMapReviewFlag
            {
                Kind = Kind,
                Severity = Severity,
                TargetMs = TargetMs,
                TargetCount = TargetCount,
                TargetSplit = TargetSplit,
                Text = Text,
            };

            /// <summary>The time it should be at, for the flag put down on a spot at <paramref name="anchorMs"/> (<see cref="TargetAt"/>).</summary>
            public double? TargetMsAt(double? anchorMs) => TargetAt(TargetMs, Text, AnchorMs, anchorMs);
        }

        /// <summary>
        /// A copied time it should be at, for the flag put down on a spot at <paramref name="toAnchorMs"/>: it keeps its
        /// distance from the flagged spot, so it points at the same place in the new word as it did in the old one, unless
        /// it was written in a comment, which is carried as written, as is a time whose spots are not both known. Carried
        /// as written, a time copied from one word and pasted onto another still pointed into the first, and the pasted
        /// flag's "should be at" line was drawn there instead of by the flag.
        /// </summary>
        public static double? TargetAt(double? targetMs, string? text, double? fromAnchorMs, double? toAnchorMs)
        {
            if (targetMs is not double target)
                return null;

            return text == null && fromAnchorMs is double from && toAnchorMs is double to ? target - from + to : target;
        }

        /// <summary>Several copied flags, each with its place among the copied words.</summary>
        public class FlagsPayload
        {
            [JsonProperty("type")]
            public string Type = flags_type;

            [JsonProperty("flags")]
            public List<PlacedFlag> Flags = new List<PlacedFlag>();
        }

        /// <summary>
        /// One of several copied flags: what it says, as <see cref="FlagPayload"/> carries it, and where it was among the
        /// copied words.
        /// </summary>
        public class PlacedFlag
        {
            /// <summary>Which copied word it was on: 0 for the first, counting the selected words only.</summary>
            [JsonProperty("word")]
            public int Word;

            /// <summary>The part of the word, as the wire writes it.</summary>
            [JsonProperty("part")]
            public string Part = MapReviewWire.PART_WHOLE;

            [JsonProperty("boundary_index", NullValueHandling = NullValueHandling.Ignore)]
            public int? BoundaryIndex;

            /// <summary>Where the flagged spot was, which a time it should be at is measured from; null when unknown.</summary>
            [JsonProperty("anchor_ms", NullValueHandling = NullValueHandling.Ignore)]
            public double? AnchorMs;

            [JsonProperty("kind")]
            public string Kind = string.Empty;

            [JsonProperty("severity")]
            public string Severity = string.Empty;

            [JsonProperty("target_ms", NullValueHandling = NullValueHandling.Ignore)]
            public double? TargetMs;

            [JsonProperty("target_count", NullValueHandling = NullValueHandling.Ignore)]
            public int? TargetCount;

            [JsonProperty("target_split", NullValueHandling = NullValueHandling.Ignore)]
            public string? TargetSplit;

            [JsonProperty("text", NullValueHandling = NullValueHandling.Ignore)]
            public string? Text;

            /// <summary>
            /// The copy of <paramref name="flag"/>, a word flag on <paramref name="part"/> of the copied word
            /// <paramref name="word"/>, the flagged spot at <paramref name="anchorMs"/>.
            /// </summary>
            public static PlacedFlag Of(APIMapReviewFlag flag, int word, ReviewFlagPart part, int boundaryIndex, double? anchorMs) => new PlacedFlag
            {
                Word = word,
                Part = ReviewFlags.ToWire(part) ?? MapReviewWire.PART_WHOLE,
                BoundaryIndex = part == ReviewFlagPart.Boundary ? boundaryIndex : null,
                AnchorMs = anchorMs,
                Kind = flag.Kind,
                Severity = flag.Severity,
                TargetMs = flag.TargetMs,
                TargetCount = flag.TargetCount,
                TargetSplit = flag.TargetSplit,
                Text = flag.Text,
            };

            /// <summary>The flag's kind, severity and detail, as a flag with no place.</summary>
            public APIMapReviewFlag ToFlag() => new APIMapReviewFlag
            {
                Kind = Kind,
                Severity = Severity,
                TargetMs = TargetMs,
                TargetCount = TargetCount,
                TargetSplit = TargetSplit,
                Text = Text,
            };

            /// <summary>
            /// The flag put down on the same part of the word at <paramref name="unitIndex"/> on line
            /// <paramref name="lineIndex"/>, by the popover's paste rules: its kind and severity, and its detail where the
            /// word takes it (a split only onto a word it is a split of). A time it should be at keeps its distance from
            /// the flagged spot, unless it was written in a comment, which is carried as written. Null when it does not go
            /// there: a kind or severity this build does not know, a word or subdivision the line does not have, or a flag
            /// the server would refuse even without its detail.
            /// </summary>
            public APIMapReviewFlag? PlaceOn(IReadOnlyList<LyricLine> lines, int lineIndex, int unitIndex)
            {
                var copied = ToFlag();
                var part = ReviewFlags.ParsePart(Part);

                if (ReviewFlags.KindOf(copied) == ReviewFlagKind.Unknown || ReviewFlags.SeverityOf(copied) == ReviewFlagSeverity.Unknown || part == ReviewFlagPart.Unknown)
                    return null;

                if (lineIndex < 0 || lineIndex >= lines.Count || unitIndex < 0 || unitIndex >= lines[lineIndex].Units.Count)
                    return null;

                var unit = lines[lineIndex].Units[unitIndex];
                int boundaryIndex = part == ReviewFlagPart.Boundary ? BoundaryIndex ?? -1 : -1;

                if (part == ReviewFlagPart.Boundary && (boundaryIndex < 0 || boundaryIndex >= unit.SyllableBoundaries.Count))
                    return null;

                var flag = ReviewAnchors.CaptureWord(lines, lineIndex, unitIndex, part, boundaryIndex);

                flag.Kind = copied.Kind;
                flag.Severity = copied.Severity;

                // Where it was put down is what was picked, so a kind changed later goes back onto it.
                flag.PickedPart = flag.Part;
                flag.PickedBoundaryIndex = flag.BoundaryIndex;
                flag.PickedAnchorMs = flag.AnchorMs;

                flag.TargetCount = copied.TargetCount;
                flag.Text = copied.Text;

                if (copied.TargetSplit is string split && ReviewFlagDetail.IsSplitOf(split, unit.Text))
                    flag.TargetSplit = split;

                if (copied.TargetMs != null)
                    flag.TargetMs = TargetAt(copied.TargetMs, copied.Text, AnchorMs, flag.AnchorMs);

                if (ReviewFlagDetail.Refusal(flag) == null)
                    return flag;

                flag.TargetMs = null;
                flag.TargetCount = null;
                flag.TargetSplit = null;
                flag.Text = null;

                return ReviewFlagDetail.Refusal(flag) == null ? flag : null;
            }
        }

        /// <summary>The clipboard content for <paramref name="flags"/>.</summary>
        public static string Serialize(FlagsPayload flags)
        {
            ArgumentNullException.ThrowIfNull(flags);

            return JsonConvert.SerializeObject(flags);
        }

        /// <summary>The clipboard content for <paramref name="flag"/>: its kind, severity and detail.</summary>
        public static string Serialize(APIMapReviewFlag flag)
        {
            ArgumentNullException.ThrowIfNull(flag);

            return JsonConvert.SerializeObject(new FlagPayload
            {
                Kind = flag.Kind,
                Severity = flag.Severity,
                TargetMs = flag.TargetMs,
                TargetCount = flag.TargetCount,
                TargetSplit = flag.TargetSplit,
                Text = flag.Text,
                AnchorMs = flag.AnchorMs,
            });
        }

        /// <summary>
        /// The copied flag in clipboard content (the first of several copied flags), or null for anything else. Never
        /// throws; the clipboard can hold arbitrary text.
        /// </summary>
        public static FlagPayload? TryParse(string? content)
        {
            switch (typeOf(content))
            {
                case flag_type:
                    return deserialize<FlagPayload>(content!);

                case flags_type:
                    if (deserialize<FlagsPayload>(content!)?.Flags is not { Count: > 0 } flags)
                        return null;

                    var first = flags[0].ToFlag();

                    return new FlagPayload
                    {
                        Kind = first.Kind,
                        Severity = first.Severity,
                        TargetMs = first.TargetMs,
                        TargetCount = first.TargetCount,
                        TargetSplit = first.TargetSplit,
                        Text = first.Text,
                        AnchorMs = flags[0].AnchorMs,
                    };

                default:
                    return null;
            }
        }

        /// <summary>
        /// The copied flags in clipboard content, or null for anything else. One copied flag (<see cref="FlagPayload"/>)
        /// reads as a run of one, on the whole of its word. Never throws; the clipboard can hold arbitrary text.
        /// </summary>
        public static FlagsPayload? TryParseFlags(string? content)
        {
            switch (typeOf(content))
            {
                case flag_type:
                    if (deserialize<FlagPayload>(content!) is not FlagPayload single)
                        return null;

                    var flags = new FlagsPayload();
                    flags.Flags.Add(PlacedFlag.Of(single.ToFlag(), 0, ReviewFlagPart.Whole, -1, single.AnchorMs));
                    return flags;

                case flags_type:
                    return deserialize<FlagsPayload>(content!) is { Flags.Count: > 0 } payload ? payload : null;

                default:
                    return null;
            }
        }

        /// <summary>The <c>type</c> of a JSON object in <paramref name="content"/>, or null for anything else.</summary>
        private static string? typeOf(string? content)
        {
            if (string.IsNullOrEmpty(content) || content[0] != '{')
                return null;

            return deserialize(content, () => JsonConvert.DeserializeAnonymousType(content, new { type = string.Empty })?.type);
        }

        private static T? deserialize<T>(string content) where T : class => deserialize(content, () => JsonConvert.DeserializeObject<T>(content));

        private static T? deserialize<T>(string content, Func<T?> read) where T : class
        {
            try
            {
                return read();
            }
            catch (JsonException)
            {
                // Foreign or malformed text, read on every clipboard change: not an error.
                return null;
            }
            catch (Exception e)
            {
                Logger.Error(e, "Failed to read a review flag from the clipboard");
                return null;
            }
        }
    }
}
