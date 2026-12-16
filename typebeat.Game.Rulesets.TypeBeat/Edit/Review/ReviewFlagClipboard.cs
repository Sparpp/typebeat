// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Newtonsoft.Json;
using osu.Framework.Logging;
using typebeat.Game.Online.API.Requests.Responses;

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
    /// </summary>
    public static class ReviewFlagClipboard
    {
        private const string flag_type = "typebeat-review-flag";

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
            });
        }

        /// <summary>
        /// The copied flag in clipboard content, or null for anything else. Never throws; the clipboard can hold
        /// arbitrary text.
        /// </summary>
        public static FlagPayload? TryParse(string? content)
        {
            if (string.IsNullOrEmpty(content) || content[0] != '{')
                return null;

            try
            {
                if (JsonConvert.DeserializeAnonymousType(content, new { type = string.Empty })?.type != flag_type)
                    return null;

                return JsonConvert.DeserializeObject<FlagPayload>(content);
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
