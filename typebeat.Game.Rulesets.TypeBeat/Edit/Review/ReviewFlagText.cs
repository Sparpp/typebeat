// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.Edit;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The words a flag is shown with, and the time format its details are written and typed in.
    /// </summary>
    public static class ReviewFlagText
    {
        /// <summary>
        /// What a flag says, short, for its tooltip and as its popover's heading (owner decisions 2026-12-13). The
        /// reviewer's own words when they wrote any (an other flag's note, or a comment on a timing flag); otherwise
        /// a short sentence made from what they picked, like <c>"wanna" should be split as "wan|na"</c>,
        /// <c>"company" should end at 00:37:485</c> or <c>"company" ends too early</c>. The owner's answer and whether
        /// it was added after the review's first submission follow it. The kind, the severity and the place, which
        /// the flag's colour, fill and position already show, are in <see cref="Details"/>.
        /// </summary>
        public static string Describe(APIMapReviewFlag flag)
        {
            var text = new StringBuilder(summary(flag));

            switch (ReviewFlags.StatusOf(flag))
            {
                case ReviewFlagStatus.Fixed:
                    closeSentence(text);
                    text.Append(" Fixed.");
                    break;

                case ReviewFlagStatus.WontFix:
                    closeSentence(text);
                    text.Append(" Won't fix");

                    if (!string.IsNullOrWhiteSpace(flag.ResolutionNote))
                        text.Append(": ").Append(oneLine(flag.ResolutionNote));

                    text.Append('.');
                    break;
            }

            if (flag.Batch > 1)
            {
                closeSentence(text);
                text.Append(" Added later.");
            }

            return text.ToString();
        }

        /// <summary>
        /// The line under <see cref="Describe"/> in a flag's popover: what kind of flag it is, how much it matters
        /// and where (as snapshotted, lines counted from 1), for example <c>Too late, must fix: line 11 "company" end</c>.
        /// </summary>
        public static string Details(APIMapReviewFlag flag)
        {
            var severity = ReviewFlags.SeverityOf(flag);
            var text = new StringBuilder(KindName(ReviewFlags.KindOf(flag)));

            if (severity != ReviewFlagSeverity.Unknown)
                text.Append(", ").Append(SeverityName(severity));

            text.Append(": ");
            appendPlace(text, flag, ReviewFlags.ScopeOf(flag), ReviewFlags.PartOf(flag));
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
        /// the range a flag may carry, or not a number at all, does not read. Nor does one with anything after it, which that
        /// box would skip: here the words are a comment (<see cref="FindTime"/>).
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

            // The editor's parser accepts " (...)" and " - ..." after the time, each set off by a space.
            if (!trimmed.Any(char.IsWhiteSpace) && EditorTimestampParser.TryParse(trimmed, out var parsed, out _) && inRange(parsed.Value.TotalMilliseconds))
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

        /// <summary>
        /// <paramref name="comment"/> with the time written in it replaced by <paramref name="milliseconds"/>, or null when it does
        /// not have exactly one.
        /// </summary>
        public static string? WithTime(string comment, double milliseconds)
            => time_in_comment.Count(comment) == 1 ? time_in_comment.Replace(comment, FormatTime(milliseconds)) : null;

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
                    text.Append(" \"").Append(LyricEscapes.Escape(flag.WordText ?? string.Empty)).Append('"');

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

        /// <summary>The short sentence of <see cref="Describe"/>, before any status.</summary>
        private static string summary(APIMapReviewFlag flag)
        {
            if (!string.IsNullOrWhiteSpace(flag.Text))
                return oneLine(flag.Text);

            var kind = ReviewFlags.KindOf(flag);
            var scope = ReviewFlags.ScopeOf(flag);
            var part = ReviewFlags.PartOf(flag);

            string word = string.IsNullOrEmpty(flag.WordText) ? "the word" : $"\"{LyricEscapes.Escape(flag.WordText)}\"";
            string cut = $"{word}'s {Ordinal((flag.BoundaryIndex ?? 0) + 1)} cut";
            bool onWord = scope == ReviewFlagScope.Word;
            bool onCut = onWord && part == ReviewFlagPart.Boundary;
            bool plural = scope == ReviewFlagScope.Lines && (flag.LineCount ?? 1) > 1;

            // What the sentence is about when it is not a word: the line or lines, the difficulty, the set, or a
            // Setup / Timing field. Capitalised, since it starts the sentence; a lyric word keeps its own case.
            string subject = onWord ? word : capitalise(Place(flag));

            switch (kind)
            {
                case ReviewFlagKind.Early:
                case ReviewFlagKind.Late:
                {
                    string when = kind == ReviewFlagKind.Early ? "too early" : "too late";

                    if (flag.TargetMs is double target)
                    {
                        string at = FormatTime(target);

                        if (onCut)
                            return $"{cut} should be at {at}";

                        if (onWord && part == ReviewFlagPart.End)
                            return $"{word} should end at {at}";

                        // A whole word's time, and a line's, is where it should start.
                        if (onWord || scope == ReviewFlagScope.Lines)
                            return $"{subject} should start at {at}";

                        return $"{subject} should be at {at}";
                    }

                    if (onCut)
                        return $"{cut} is {when}";

                    if (onWord)
                    {
                        switch (part)
                        {
                            case ReviewFlagPart.Start: return $"{word} starts {when}";
                            case ReviewFlagPart.End: return $"{word} ends {when}";
                            default: return $"{word} is {when}";
                        }
                    }

                    if (scope == ReviewFlagScope.Lines)
                        return $"{subject} {(plural ? "start" : "starts")} {when}";

                    return $"{subject} is {when}";
                }

                case ReviewFlagKind.Subdivisions:
                    if (flag.TargetSplit is string split)
                        return $"{word} should be split as \"{LyricEscapes.Escape(split)}\"";

                    if (flag.TargetCount is int count)
                        return $"{word} should have {count} {(count == 1 ? "piece" : "pieces")}";

                    if (onCut && flag.TargetMs is double cutAt)
                        return $"{cut} should be at {FormatTime(cutAt)}";

                    if (onCut)
                        return $"{cut} is in the wrong place";

                    return $"{subject} {(plural ? "have" : "has")} the wrong subdivisions";

                case ReviewFlagKind.Other:
                    return $"Check {(onWord ? word : Place(flag))}";

                default:
                    return capitalise(Place(flag));
            }
        }

        /// <summary><c>1st</c>, <c>2nd</c>, <c>3rd</c>.</summary>
        public static string Ordinal(int n)
        {
            string suffix = (n % 100) is 11 or 12 or 13
                ? "th"
                : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };

            return $"{n}{suffix}";
        }

        private static string capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

        /// <summary>Ends the sentence in <paramref name="text"/> so whatever follows it does not read as part of it.</summary>
        private static void closeSentence(StringBuilder text)
        {
            string current = text.ToString().TrimEnd('"', '\'', ')');

            if (!current.EndsWith('.') && !current.EndsWith('!') && !current.EndsWith('?'))
                text.Append('.');
        }

        private static string oneLine(string text) => text.Trim().ReplaceLineEndings(" ");
    }
}
