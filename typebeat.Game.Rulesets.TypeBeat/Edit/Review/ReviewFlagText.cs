// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The words a flag is shown with, and the time format its details are written and typed in.
    /// </summary>
    public static class ReviewFlagText
    {
        /// <summary>
        /// One line for tooltips and popovers: what is wrong and how much it matters, where (as snapshotted, lines
        /// counted from 1), the detail, then the owner's answer and whether it was added after the first submission.
        /// For example <c>Too late, must fix: line 11 "company" end. Should be at 00:37:485 (was 00:37:611).</c>
        /// </summary>
        public static string Describe(APIMapReviewFlag flag)
        {
            var kind = ReviewFlags.KindOf(flag);
            var severity = ReviewFlags.SeverityOf(flag);
            var scope = ReviewFlags.ScopeOf(flag);
            var part = ReviewFlags.PartOf(flag);

            var text = new StringBuilder();

            text.Append(KindName(kind));

            if (severity != ReviewFlagSeverity.Unknown)
                text.Append(", ").Append(SeverityName(severity));

            text.Append(": ");
            appendPlace(text, flag, scope, part);
            text.Append('.');

            appendDetail(text, flag, scope, part);

            switch (ReviewFlags.StatusOf(flag))
            {
                case ReviewFlagStatus.Fixed:
                    text.Append(" Fixed.");
                    break;

                case ReviewFlagStatus.WontFix:
                    text.Append(" Won't fix");

                    if (!string.IsNullOrWhiteSpace(flag.ResolutionNote))
                        text.Append(": ").Append(oneLine(flag.ResolutionNote));

                    text.Append('.');
                    break;
            }

            if (flag.Batch > 1)
                text.Append(" Added later.");

            return text.ToString();
        }

        /// <summary>
        /// Where a flag points, as snapshotted and in the words <see cref="Describe"/> uses, for example
        /// <c>line 11 "company" end</c>, <c>lines 3 to 5</c> or <c>Setup: Resources: Background</c>.
        /// </summary>
        public static string Place(APIMapReviewFlag flag)
        {
            var text = new StringBuilder();
            appendPlace(text, flag, ReviewFlags.ScopeOf(flag), ReviewFlags.PartOf(flag));
            return text.ToString();
        }

        public static string KindName(ReviewFlagKind kind)
        {
            switch (kind)
            {
                case ReviewFlagKind.Early: return "Too early";
                case ReviewFlagKind.Late: return "Too late";
                case ReviewFlagKind.Subdivisions: return "Wrong subdivisions";
                case ReviewFlagKind.Other: return "Other";
                default: return "Flag";
            }
        }

        /// <summary>
        /// The name of the editor screen a setting flag is on, as its place starts: <c>Setup</c> or <c>Timing</c>.
        /// </summary>
        public static string ScreenName(string? screen)
        {
            switch (screen)
            {
                case MapReviewWire.SCREEN_SETUP: return "Setup";
                case MapReviewWire.SCREEN_TIMING: return "Timing";
                default: return "Settings";
            }
        }

        public static string SeverityName(ReviewFlagSeverity severity)
        {
            switch (severity)
            {
                case ReviewFlagSeverity.MustFix: return "must fix";
                case ReviewFlagSeverity.Suggestion: return "suggestion";
                default: return string.Empty;
            }
        }

        /// <summary>
        /// A time in the editor's format (mm:ss:mss). A time no flag may carry (hand-edited data) is written as the bare
        /// number instead, since the editor's format cannot hold it.
        /// </summary>
        public static string FormatTime(double milliseconds) =>
            inRange(milliseconds) ? milliseconds.ToEditorFormattedString() : milliseconds.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Reads a typed time the way the editor's own timestamp box does (bare numbers are milliseconds). A time outside
        /// the range a flag may carry, or not a number at all, does not read.
        /// </summary>
        public static bool TryParseTime(string typed, out double milliseconds)
        {
            string trimmed = typed.Trim();

            // A bare number is read here rather than by the editor's parser, which hands it to TimeSpan unchecked and
            // throws on NaN or on one too large for a TimeSpan.
            if (double.TryParse(trimmed, out double bare))
            {
                milliseconds = inRange(bare) ? bare : 0;
                return inRange(bare);
            }

            if (EditorTimestampParser.TryParse(trimmed, out var parsed, out _) && inRange(parsed.Value.TotalMilliseconds))
            {
                milliseconds = parsed.Value.TotalMilliseconds;
                return true;
            }

            milliseconds = 0;
            return false;
        }

        /// <summary>
        /// The first time written in a comment, like <c>should be at 00:15:830</c>: minutes, seconds and milliseconds
        /// separated by colons (the editor's format), or with a dot before the milliseconds. False when it has none
        /// that a flag may carry.
        /// </summary>
        public static bool FindTime(string comment, out double milliseconds)
        {
            foreach (Match match in time_in_comment.Matches(comment))
            {
                string ms = match.Groups[3].Value.PadRight(3, '0');

                if (TryParseTime($"{match.Groups[1].Value}:{match.Groups[2].Value}:{ms}", out milliseconds))
                    return true;
            }

            milliseconds = 0;
            return false;
        }

        // Not inside a longer run of digits and separators, so 1200:30:5000 is not read as a time; a full stop after it is fine.
        private static readonly Regex time_in_comment = new Regex(@"(?<!\d|\d[:.])(\d{1,3}):([0-5]\d)[:.](\d{1,3})(?!\d|[:.]\d)", RegexOptions.CultureInvariant);

        private static bool inRange(double milliseconds) =>
            double.IsFinite(milliseconds) && milliseconds >= ReviewFlagDetail.MIN_TIME_MS && milliseconds <= ReviewFlagDetail.MAX_TIME_MS;

        private static void appendPlace(StringBuilder text, APIMapReviewFlag flag, ReviewFlagScope scope, ReviewFlagPart part)
        {
            switch (scope)
            {
                case ReviewFlagScope.Word:
                    text.Append("line ").Append((flag.LineIndex ?? 0) + 1);
                    text.Append(" \"").Append(flag.WordText).Append('"');

                    switch (part)
                    {
                        case ReviewFlagPart.Start:
                            text.Append(" start");
                            break;

                        case ReviewFlagPart.End:
                            text.Append(" end");
                            break;

                        case ReviewFlagPart.Boundary:
                            text.Append(" subdivision ").Append((flag.BoundaryIndex ?? 0) + 1);
                            break;
                    }

                    break;

                case ReviewFlagScope.Lines:
                    int first = (flag.LineIndex ?? 0) + 1;
                    int count = flag.LineCount ?? 1;

                    if (count > 1)
                        text.Append("lines ").Append(first).Append(" to ").Append(first + count - 1);
                    else
                        text.Append("line ").Append(first);

                    break;

                case ReviewFlagScope.Difficulty:
                    text.Append("the whole difficulty");
                    break;

                case ReviewFlagScope.Set:
                    text.Append("every difficulty");
                    break;

                case ReviewFlagScope.Setting:
                    text.Append(ScreenName(flag.SettingScreen)).Append(": ").Append(flag.SettingLabel ?? flag.SettingKey);
                    break;

                default:
                    text.Append("the map");
                    break;
            }
        }

        private static void appendDetail(StringBuilder text, APIMapReviewFlag flag, ReviewFlagScope scope, ReviewFlagPart part)
        {
            // A timing flag with a comment says it in the reviewer's words, which already hold any time it has.
            if (flag.TargetMs is double target && string.IsNullOrWhiteSpace(flag.Text))
            {
                // A whole word's target, and a line's, is where it should start.
                bool startsAt = (scope == ReviewFlagScope.Word && part == ReviewFlagPart.Whole) || scope == ReviewFlagScope.Lines;

                text.Append(startsAt ? " Should start at " : " Should be at ").Append(FormatTime(target));

                if (flag.AnchorMs is double was)
                    text.Append(" (was ").Append(FormatTime(was)).Append(')');

                text.Append('.');
            }

            if (flag.TargetCount is int count)
                text.Append(" Should have ").Append(count).Append(count == 1 ? " piece." : " pieces.");

            if (flag.TargetSplit is string split)
                text.Append(" Should split as ").Append(split).Append('.');

            if (!string.IsNullOrWhiteSpace(flag.Text))
                text.Append(' ').Append(sentence(oneLine(flag.Text)));
        }

        private static string oneLine(string text) => text.Trim().ReplaceLineEndings(" ");

        /// <summary>A written note closed as a sentence, so whatever follows it does not read as part of it.</summary>
        private static string sentence(string note)
        {
            string closing = note.TrimEnd('"', '\'', ')');
            return closing.EndsWith('.') || closing.EndsWith('!') || closing.EndsWith('?') ? note : note + ".";
        }
    }
}
