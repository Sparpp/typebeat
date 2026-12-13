// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Maps the wire strings of a review flag to the ruleset's enums and back. Reading is tolerant: any string this
    /// build does not know (including null and empty) reads as <c>Unknown</c>, so a value the server adds later
    /// never fails anything. Writing an <c>Unknown</c> gives the field's absent value.
    /// </summary>
    public static class ReviewFlags
    {
        public static ReviewFlagKind ParseKind(string? value)
        {
            if (eq(value, MapReviewWire.KIND_EARLY)) return ReviewFlagKind.Early;
            if (eq(value, MapReviewWire.KIND_LATE)) return ReviewFlagKind.Late;
            if (eq(value, MapReviewWire.KIND_SUBDIVISIONS)) return ReviewFlagKind.Subdivisions;
            if (eq(value, MapReviewWire.KIND_OTHER)) return ReviewFlagKind.Other;

            return ReviewFlagKind.Unknown;
        }

        public static ReviewFlagSeverity ParseSeverity(string? value)
        {
            if (eq(value, MapReviewWire.SEVERITY_MUST_FIX)) return ReviewFlagSeverity.MustFix;
            if (eq(value, MapReviewWire.SEVERITY_SUGGESTION)) return ReviewFlagSeverity.Suggestion;

            return ReviewFlagSeverity.Unknown;
        }

        public static ReviewFlagScope ParseScope(string? value)
        {
            if (eq(value, MapReviewWire.SCOPE_WORD)) return ReviewFlagScope.Word;
            if (eq(value, MapReviewWire.SCOPE_LINES)) return ReviewFlagScope.Lines;
            if (eq(value, MapReviewWire.SCOPE_DIFFICULTY)) return ReviewFlagScope.Difficulty;
            if (eq(value, MapReviewWire.SCOPE_SET)) return ReviewFlagScope.Set;
            if (eq(value, MapReviewWire.SCOPE_SETTING)) return ReviewFlagScope.Setting;

            return ReviewFlagScope.Unknown;
        }

        public static ReviewFlagPart ParsePart(string? value)
        {
            if (eq(value, MapReviewWire.PART_WHOLE)) return ReviewFlagPart.Whole;
            if (eq(value, MapReviewWire.PART_START)) return ReviewFlagPart.Start;
            if (eq(value, MapReviewWire.PART_END)) return ReviewFlagPart.End;
            if (eq(value, MapReviewWire.PART_BOUNDARY)) return ReviewFlagPart.Boundary;

            return ReviewFlagPart.Unknown;
        }

        public static ReviewFlagStatus ParseStatus(string? value)
        {
            if (eq(value, MapReviewWire.STATUS_OPEN)) return ReviewFlagStatus.Open;
            if (eq(value, MapReviewWire.STATUS_FIXED)) return ReviewFlagStatus.Fixed;
            if (eq(value, MapReviewWire.STATUS_WONT_FIX)) return ReviewFlagStatus.WontFix;

            return ReviewFlagStatus.Unknown;
        }

        public static ReviewFlagKind KindOf(APIMapReviewFlag flag) => ParseKind(flag.Kind);

        public static ReviewFlagSeverity SeverityOf(APIMapReviewFlag flag) => ParseSeverity(flag.Severity);

        public static ReviewFlagScope ScopeOf(APIMapReviewFlag flag) => ParseScope(flag.Scope);

        public static ReviewFlagPart PartOf(APIMapReviewFlag flag) => ParsePart(flag.Part);

        public static ReviewFlagStatus StatusOf(APIMapReviewFlag flag) => ParseStatus(flag.Status);

        /// <returns>The wire string, or empty for <see cref="ReviewFlagKind.Unknown"/>.</returns>
        public static string ToWire(ReviewFlagKind kind)
        {
            switch (kind)
            {
                case ReviewFlagKind.Early: return MapReviewWire.KIND_EARLY;
                case ReviewFlagKind.Late: return MapReviewWire.KIND_LATE;
                case ReviewFlagKind.Subdivisions: return MapReviewWire.KIND_SUBDIVISIONS;
                case ReviewFlagKind.Other: return MapReviewWire.KIND_OTHER;
                default: return string.Empty;
            }
        }

        /// <returns>The wire string, or empty for <see cref="ReviewFlagSeverity.Unknown"/>.</returns>
        public static string ToWire(ReviewFlagSeverity severity)
        {
            switch (severity)
            {
                case ReviewFlagSeverity.MustFix: return MapReviewWire.SEVERITY_MUST_FIX;
                case ReviewFlagSeverity.Suggestion: return MapReviewWire.SEVERITY_SUGGESTION;
                default: return string.Empty;
            }
        }

        /// <returns>The wire string, or empty for <see cref="ReviewFlagScope.Unknown"/>.</returns>
        public static string ToWire(ReviewFlagScope scope)
        {
            switch (scope)
            {
                case ReviewFlagScope.Word: return MapReviewWire.SCOPE_WORD;
                case ReviewFlagScope.Lines: return MapReviewWire.SCOPE_LINES;
                case ReviewFlagScope.Difficulty: return MapReviewWire.SCOPE_DIFFICULTY;
                case ReviewFlagScope.Set: return MapReviewWire.SCOPE_SET;
                case ReviewFlagScope.Setting: return MapReviewWire.SCOPE_SETTING;
                default: return string.Empty;
            }
        }

        /// <returns>The wire string, or null (the part is absent) for <see cref="ReviewFlagPart.Unknown"/>.</returns>
        public static string? ToWire(ReviewFlagPart part)
        {
            switch (part)
            {
                case ReviewFlagPart.Whole: return MapReviewWire.PART_WHOLE;
                case ReviewFlagPart.Start: return MapReviewWire.PART_START;
                case ReviewFlagPart.End: return MapReviewWire.PART_END;
                case ReviewFlagPart.Boundary: return MapReviewWire.PART_BOUNDARY;
                default: return null;
            }
        }

        /// <returns>The wire string, or empty for <see cref="ReviewFlagStatus.Unknown"/>.</returns>
        public static string ToWire(ReviewFlagStatus status)
        {
            switch (status)
            {
                case ReviewFlagStatus.Open: return MapReviewWire.STATUS_OPEN;
                case ReviewFlagStatus.Fixed: return MapReviewWire.STATUS_FIXED;
                case ReviewFlagStatus.WontFix: return MapReviewWire.STATUS_WONT_FIX;
                default: return string.Empty;
            }
        }

        private static bool eq(string? value, string wire) => string.Equals(value, wire, StringComparison.Ordinal);
    }
}
