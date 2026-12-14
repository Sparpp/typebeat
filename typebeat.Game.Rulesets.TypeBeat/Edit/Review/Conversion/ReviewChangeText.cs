// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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
        /// <summary>How many line numbers a note lists before it says how many more there are.</summary>
        public const int LISTED_LINES = 5;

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

        /// <summary>
        /// <paramref name="items"/> written out in as few texts as a flag can carry (<see cref="ReviewFlagDetail.MAX_TEXT_LENGTH"/>),
        /// never cut inside an item: the first text opens with <paramref name="header"/>, a later one with
        /// <paramref name="continued"/> when there is one, each followed by <paramref name="headerBreak"/>, and the items
        /// follow in order with <paramref name="separator"/> between them. An item too long for a text of its own is the
        /// only thing in its text, where <see cref="Flag"/> cuts it.
        /// </summary>
        /// <returns>Each text with how many of the items it holds.</returns>
        public static List<(string Text, int Items)> Pack(string? header, IReadOnlyList<string> items, string headerBreak, string separator, string? continued = null)
        {
            var texts = new List<(string, int)>();
            var current = new StringBuilder();
            int count = 0;

            void open(string? lead)
            {
                current.Clear();
                count = 0;

                if (lead != null)
                    current.Append(lead);
            }

            open(header);

            foreach (string item in items)
            {
                string glue = count > 0 ? separator : current.Length > 0 ? headerBreak : string.Empty;

                // Rather than cut an item, it starts a text of its own, even when that leaves the header on its own.
                if (current.Length > 0 && current.Length + glue.Length + item.Length > ReviewFlagDetail.MAX_TEXT_LENGTH)
                {
                    texts.Add((current.ToString(), count));
                    open(continued);
                    glue = current.Length > 0 ? headerBreak : string.Empty;
                }

                current.Append(glue).Append(item);
                count++;
            }

            if (count > 0 || texts.Count == 0)
                texts.Add((current.ToString(), count));

            return texts;
        }

        /// <summary>
        /// <paramref name="items"/> in one text a flag can carry: <paramref name="header"/>, then as many whole items as fit
        /// with "and N more" counting the rest, as in <c>14 changes: a; b; and 12 more</c>.
        /// </summary>
        public static string Summarise(string header, IReadOnlyList<string> items, string headerBreak, string separator)
        {
            for (int listed = items.Count; listed > 0; listed--)
            {
                string more = listed < items.Count ? string.Create(CultureInfo.InvariantCulture, $"{separator}and {items.Count - listed} more") : string.Empty;
                string text = header + headerBreak + string.Join(separator, items.Take(listed)) + more;

                if (text.Length <= ReviewFlagDetail.MAX_TEXT_LENGTH)
                    return text;
            }

            return header;
        }

        /// <summary><c>1 change</c>, <c>14 changes</c>.</summary>
        public static string Count(int changes) => changes == 1 ? "1 change" : string.Create(CultureInfo.InvariantCulture, $"{changes} changes");

        public static string Quote(string text) => $"\"{text}\"";

        public static string Time(double milliseconds) => ReviewFlagText.FormatTime(milliseconds);

        /// <summary>A move by <paramref name="deltaMs"/>, as <c>120 ms later</c> or <c>45 ms earlier</c>.</summary>
        public static string Shift(double deltaMs) =>
            string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(deltaMs):0} ms {(deltaMs > 0 ? "later" : "earlier")}");

        /// <summary>Uploaded line indexes (0-based, ascending) as the editor numbers them: <c>line 4</c>, <c>lines 4, 9 and 3 more</c>.</summary>
        public static string Lines(IReadOnlyCollection<int> lines)
        {
            var numbers = lines.Take(lines.Count > LISTED_LINES ? LISTED_LINES : lines.Count)
                               .Select(l => (l + 1).ToString(CultureInfo.InvariantCulture)).ToList();

            if (lines.Count > LISTED_LINES)
                numbers.Add($"{lines.Count - LISTED_LINES} more");

            return (lines.Count == 1 ? "line " : "lines ") + And(numbers);
        }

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
        /// <paramref name="change"/> when the server would take its flag, else the same change said in a place that can carry it:
        /// a word flag (a word too long to flag, a time out of range) as a note on its line, anything else as a note with no
        /// detail. Null when nothing can be sent.
        /// </summary>
        public static ReviewChange? Checked(ReviewChange change, IReadOnlyList<LyricLine> upload)
        {
            if (ReviewFlagDetail.Refusal(change.Flag) == null)
                return change;

            string said = ReviewFlagText.Describe(change.Flag);

            if (ReviewFlags.ScopeOf(change.Flag) == ReviewFlagScope.Word && change.FirstLine >= 0 && change.FirstLine < upload.Count)
            {
                var onLine = Flag(ReviewAnchors.CaptureLines(upload, change.FirstLine, 1), ReviewFlagKind.Other, text: said);

                if (ReviewFlagDetail.Refusal(onLine) == null)
                    return with(change, onLine, ReviewChangeLevel.Line);
            }

            var note = new APIMapReviewFlag { Scope = change.Flag.Scope };

            if (ReviewFlags.ScopeOf(change.Flag) == ReviewFlagScope.Lines)
            {
                note.LineIndex = change.Flag.LineIndex;
                note.LineCount = change.Flag.LineCount;
                note.LineText = change.Flag.LineText;
                note.AnchorMs = change.Flag.AnchorMs;
            }
            else if (ReviewFlags.ScopeOf(change.Flag) != ReviewFlagScope.Difficulty && ReviewFlags.ScopeOf(change.Flag) != ReviewFlagScope.Set)
                return null;

            Flag(note, ReviewFlagKind.Other, text: said);

            return ReviewFlagDetail.Refusal(note) == null ? with(change, note, change.Level) : null;
        }

        private static ReviewChange with(ReviewChange change, APIMapReviewFlag flag, ReviewChangeLevel level) => new ReviewChange
        {
            Flag = flag,
            Level = level,
            Difficulty = change.Difficulty,
            FirstLine = change.FirstLine,
            LastLine = change.LastLine,
            Time = change.Time,
            Changes = change.Changes,
            Absorbed = change.Absorbed,
            Items = change.Items,
            InFull = change.InFull,
        };
    }
}
