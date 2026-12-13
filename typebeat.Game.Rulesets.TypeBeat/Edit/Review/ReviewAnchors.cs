// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// Builds a new flag's anchor: its scope, where it points and a snapshot of the text and times there, so
    /// <see cref="ReviewAnchorResolver"/> can find the same thing again after the owner edits the map. Each method
    /// returns a flag with those fields set and nothing else (no kind, severity, detail or difficulty).
    /// </summary>
    public static class ReviewAnchors
    {
        /// <summary>How much of a line's text a flag keeps, and so how much of it is compared when resolving.</summary>
        public const int LINE_TEXT_LENGTH = 400;

        /// <summary>The longest word a flag can be placed on.</summary>
        public const int MAX_WORD_TEXT_LENGTH = 200;

        /// <summary>
        /// The part of <paramref name="line"/>'s text a flag snapshots: the first <see cref="LINE_TEXT_LENGTH"/>
        /// characters, one fewer when the cut would split a surrogate pair.
        /// </summary>
        public static string LineTextOf(LyricLine line) => truncate(line.RawText);

        /// <summary>
        /// Whether <paramref name="line"/>'s text matches a snapshot taken by <see cref="LineTextOf"/>, without
        /// allocating.
        /// </summary>
        public static bool LineTextMatches(LyricLine line, string snapshot)
        {
            string raw = line.RawText;
            int length = truncatedLength(raw);

            return length == snapshot.Length && string.CompareOrdinal(raw, 0, snapshot, 0, length) == 0;
        }

        /// <summary>
        /// Anchors a flag on one word of <paramref name="lines"/>.
        /// </summary>
        /// <param name="lines">The difficulty's lines in order.</param>
        /// <param name="lineIndex">The word's line.</param>
        /// <param name="unitIndex">The word's index into the line's units (never a word slot index).</param>
        /// <param name="part">Which part of the word. <see cref="ReviewFlagPart.Unknown"/> is refused.</param>
        /// <param name="boundaryIndex">For <see cref="ReviewFlagPart.Boundary"/>, the index into the word's subdivision
        /// boundaries; ignored for every other part.</param>
        public static APIMapReviewFlag CaptureWord(IReadOnlyList<LyricLine> lines, int lineIndex, int unitIndex, ReviewFlagPart part, int boundaryIndex = -1)
        {
            if (part == ReviewFlagPart.Unknown)
                throw new ArgumentException("A word flag needs a part.", nameof(part));

            ArgumentOutOfRangeException.ThrowIfNegative(lineIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(lineIndex, lines.Count);

            var line = lines[lineIndex];

            ArgumentOutOfRangeException.ThrowIfNegative(unitIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(unitIndex, line.Units.Count);

            var unit = line.Units[unitIndex];

            double anchor;

            switch (part)
            {
                case ReviewFlagPart.End:
                    anchor = unit.EndTime;
                    break;

                case ReviewFlagPart.Boundary:
                    ArgumentOutOfRangeException.ThrowIfNegative(boundaryIndex);
                    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(boundaryIndex, unit.SyllableBoundaries.Count);
                    anchor = unit.SyllableBoundaries[boundaryIndex];
                    break;

                default:
                    anchor = unit.StartTime;
                    break;
            }

            return new APIMapReviewFlag
            {
                Scope = MapReviewWire.SCOPE_WORD,
                LineIndex = lineIndex,
                UnitIndex = unitIndex,
                Part = ReviewFlags.ToWire(part),
                BoundaryIndex = part == ReviewFlagPart.Boundary ? boundaryIndex : null,
                LineText = LineTextOf(line),
                WordText = unit.Text,
                AnchorMs = anchor,
                WordStartMs = unit.StartTime,
                WordEndMs = unit.EndTime,
            };
        }

        /// <summary>
        /// Anchors a flag on <paramref name="count"/> lines starting at <paramref name="firstLine"/>. The snapshot is
        /// the first line's text and start.
        /// </summary>
        public static APIMapReviewFlag CaptureLines(IReadOnlyList<LyricLine> lines, int firstLine, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(firstLine);
            ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(firstLine + count, lines.Count, nameof(count));

            var line = lines[firstLine];

            return new APIMapReviewFlag
            {
                Scope = MapReviewWire.SCOPE_LINES,
                LineIndex = firstLine,
                LineCount = count,
                LineText = LineTextOf(line),
                AnchorMs = line.StartTime,
            };
        }

        /// <summary>A flag on the whole difficulty.</summary>
        public static APIMapReviewFlag CaptureDifficulty() => new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_DIFFICULTY };

        /// <summary>A flag on the whole set, every difficulty of it.</summary>
        public static APIMapReviewFlag CaptureSet() => new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_SET };

        /// <summary>
        /// A flag on one field of the editor's setup or timing screen.
        /// </summary>
        /// <param name="screen"><see cref="MapReviewWire.SCREEN_SETUP"/> or <see cref="MapReviewWire.SCREEN_TIMING"/>.</param>
        /// <param name="key">A stable key for the field on that screen, at most <see cref="ReviewFlagDetail.MAX_SETTING_LENGTH"/> characters.</param>
        /// <param name="label">What the field is called, at most <see cref="ReviewFlagDetail.MAX_SETTING_LENGTH"/> characters.</param>
        public static APIMapReviewFlag CaptureSetting(string screen, string key, string label) => new APIMapReviewFlag
        {
            Scope = MapReviewWire.SCOPE_SETTING,
            SettingScreen = screen,
            SettingKey = key,
            SettingLabel = label,
        };

        private static string truncate(string text)
        {
            int length = truncatedLength(text);
            return length == text.Length ? text : text.Substring(0, length);
        }

        private static int truncatedLength(string text)
        {
            if (text.Length <= LINE_TEXT_LENGTH)
                return text.Length;

            // Never keep half of a surrogate pair: the snapshot must stay valid text on the wire.
            return char.IsHighSurrogate(text[LINE_TEXT_LENGTH - 1]) ? LINE_TEXT_LENGTH - 1 : LINE_TEXT_LENGTH;
        }
    }
}
