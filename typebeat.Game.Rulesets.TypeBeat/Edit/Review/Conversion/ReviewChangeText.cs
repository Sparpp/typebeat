// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// How converted flags are worded and made fit to send: text cut to what the server keeps, and a refused flag moved to a
    /// place that can carry what it says.
    /// </summary>
    internal static class ReviewChangeText
    {
        private const string ellipsis = "...";

        /// <summary>
        /// <paramref name="text"/> as a flag can carry it: without U+0000 and at most <see cref="ReviewFlagDetail.MAX_TEXT_LENGTH"/>
        /// UTF-16 units, cut with an ellipsis (never through a surrogate pair), since the server refuses longer text rather
        /// than trimming it.
        /// </summary>
        public static string Cut(string text)
        {
            if (text.Contains('\0'))
                text = text.Replace("\0", string.Empty, StringComparison.Ordinal);

            if (text.Length <= ReviewFlagDetail.MAX_TEXT_LENGTH)
                return text;

            int keep = ReviewFlagDetail.MAX_TEXT_LENGTH - ellipsis.Length;

            if (char.IsHighSurrogate(text[keep - 1]))
                keep--;

            return string.Concat(text.AsSpan(0, keep), ellipsis);
        }

        /// <summary>Lyrics in quotes, with escaped marks as the line box shows them.</summary>
        public static string Quote(string text) => $"\"{LyricEscapes.Escape(text)}\"";

        /// <summary>Texts as the lines they are on: <c>"a" / "b"</c>.</summary>
        public static string QuoteLines(IEnumerable<string> texts) => string.Join(" / ", texts.Select(Quote));

        /// <summary>To the nearest millisecond, so a map that has the time as written has nothing left to change.</summary>
        public static string Time(double milliseconds) => ReviewFlagText.FormatTime(Math.Round(milliseconds));

        /// <summary><c>from 01:20:770 to 01:21:020</c>.</summary>
        public static string Span(double from, double to) => $"from {Time(from)} to {Time(to)}";

        /// <summary>What one flag on the end of <paramref name="left"/> says of the edge it shares with <paramref name="right"/>.</summary>
        public static string SharedEdge(string left, string right, double targetMs) => $"{Quote(left)} should end and {Quote(right)} should start at {Time(targetMs)}";

        /// <summary>A move by <paramref name="deltaMs"/>, as <c>120 ms later</c> or <c>45 ms earlier</c>.</summary>
        public static string Shift(double deltaMs) =>
            string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(deltaMs):0} ms {(deltaMs > 0 ? "later" : "earlier")}");

        /// <summary><c>a</c>, <c>a and b</c>, <c>a, b and c</c>.</summary>
        public static string And(IReadOnlyList<string> items)
        {
            if (items.Count <= 1)
                return items.Count == 0 ? string.Empty : items[0];

            return string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
        }

        /// <summary>Sets the kind, the must-fix severity and the detail on a fresh anchor.</summary>
        public static APIMapReviewFlag Flag(APIMapReviewFlag anchor, ReviewFlagKind kind, double? targetMs = null, string? text = null,
                                            int? targetCount = null, string? targetSplit = null)
        {
            anchor.Kind = ReviewFlags.ToWire(kind);
            anchor.Severity = MapReviewWire.SEVERITY_MUST_FIX;
            anchor.TargetMs = targetMs;
            anchor.Text = text == null ? null : Cut(text);
            anchor.TargetCount = targetCount;
            anchor.TargetSplit = targetSplit;
            return anchor;
        }

        /// <summary>
        /// <paramref name="flag"/> when the server would take it, else what it says as a note on the word, or on the lines (for
        /// a word too long to flag, or a time out of range). Null when nothing can be sent.
        /// </summary>
        public static APIMapReviewFlag? Sendable(APIMapReviewFlag flag, IReadOnlyList<LyricLine> upload)
        {
            if (ReviewFlagDetail.Refusal(flag) == null)
                return flag;

            var places = new List<APIMapReviewFlag>();

            if (flag.LineIndex is int line)
            {
                if (flag.UnitIndex is int word)
                    places.Add(ReviewAnchors.CaptureWord(upload, line, word, ReviewFlagPart.Whole));

                places.Add(ReviewAnchors.CaptureLines(upload, line, flag.LineCount ?? 1));
            }

            string said = ReviewFlagText.Describe(flag);

            return places.Select(place => Flag(place, ReviewFlagKind.Other, text: said)).FirstOrDefault(note => ReviewFlagDetail.Refusal(note) == null);
        }
    }
}
