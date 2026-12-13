// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// What a flag's one optional detail can be, and whether a flag is one the server accepts. <see cref="Refusal"/>
    /// mirrors the server's own check, so the game never sends a body it would refuse.
    /// </summary>
    public static class ReviewFlagDetail
    {
        public const int MAX_INDEX = 100000;
        public const int MAX_TARGET_COUNT = 64;
        public const int MAX_TEXT_LENGTH = 500;

        /// <summary>How many characters a split may add to the word (its cut marks).</summary>
        public const int MAX_SPLIT_EXTRA = 63;

        public const double MIN_TIME_MS = -60000;
        public const double MAX_TIME_MS = 36000000;

        /// <summary>The longest Won't fix reason the server keeps.</summary>
        public const int MAX_NOTE_LENGTH = 300;

        /// <summary>The longest setting key or label a flag may carry; each needs at least one character.</summary>
        public const int MAX_SETTING_LENGTH = 200;

        /// <summary>
        /// The server's words for text carrying U+0000, which it cannot store: word and line snapshots, a split, a
        /// flag's text and a Won't fix reason.
        /// </summary>
        public const string INVALID_CHARACTER = "That text contains a character that can't be saved.";

        /// <summary>
        /// The detail input to offer for a flag of <paramref name="kind"/> on <paramref name="scope"/>.
        /// </summary>
        /// <param name="kind">The flag's kind.</param>
        /// <param name="scope">What the flag is attached to.</param>
        /// <param name="part">Word scope: which part of the word.</param>
        /// <param name="hasDraggedTime">Whether the flag was placed by dragging an edge to a new time.</param>
        public static ReviewDetailInput InputFor(ReviewFlagKind kind, ReviewFlagScope scope, ReviewFlagPart part, bool hasDraggedTime)
        {
            switch (kind)
            {
                case ReviewFlagKind.Early:
                case ReviewFlagKind.Late:
                    return scope == ReviewFlagScope.Word || scope == ReviewFlagScope.Lines ? ReviewDetailInput.Time : ReviewDetailInput.None;

                case ReviewFlagKind.Subdivisions:
                    if (scope != ReviewFlagScope.Word)
                        return ReviewDetailInput.None;

                    return part == ReviewFlagPart.Boundary && hasDraggedTime ? ReviewDetailInput.Time : ReviewDetailInput.Split;

                case ReviewFlagKind.Other:
                    return ReviewDetailInput.Text;

                default:
                    return ReviewDetailInput.None;
            }
        }

        /// <summary>
        /// The kind a drag suggests: a target earlier than where the thing is now means it comes too late, a later
        /// target means it comes too early. <see cref="ReviewFlagKind.Unknown"/> when the two are equal.
        /// </summary>
        public static ReviewFlagKind SuggestKind(double currentMs, double targetMs)
        {
            if (targetMs < currentMs) return ReviewFlagKind.Late;
            if (targetMs > currentMs) return ReviewFlagKind.Early;

            return ReviewFlagKind.Unknown;
        }

        /// <summary>
        /// Why the server would refuse <paramref name="flag"/> as part of a submission, written for the player, or
        /// null when it would accept it. Covers the flag's kind, severity, scope, anchor or setting, snapshot and detail; the
        /// difficulty and its checksum are stamped by the session and checked by the server against the map.
        /// </summary>
        public static string? Refusal(APIMapReviewFlag flag)
        {
            var kind = ReviewFlags.KindOf(flag);
            var scope = ReviewFlags.ScopeOf(flag);
            var part = ReviewFlags.PartOf(flag);

            if (kind == ReviewFlagKind.Unknown)
                return "Pick what is wrong.";

            if (ReviewFlags.SeverityOf(flag) == ReviewFlagSeverity.Unknown)
                return "Pick how important this is.";

            if (scope == ReviewFlagScope.Unknown)
                return "This flag isn't attached to anything.";

            if (shapeRefusal(flag, scope, part) is string shape)
                return shape;

            if (scope == ReviewFlagScope.Setting && settingRefusal(flag, kind) is string setting)
                return setting;

            if (scope == ReviewFlagScope.Word)
            {
                bool partAllowed = kind switch
                {
                    ReviewFlagKind.Other => part == ReviewFlagPart.Whole,
                    ReviewFlagKind.Subdivisions => part == ReviewFlagPart.Whole || part == ReviewFlagPart.Boundary,
                    _ => true,
                };

                if (!partAllowed)
                    return "This kind of flag can't go on that part of a word.";
            }

            if (hasNul(flag.WordText) || hasNul(flag.LineText) || hasNul(flag.TargetSplit) || hasNul(flag.Text))
                return INVALID_CHARACTER;

            if (detailRefusal(flag, kind, scope, part) is string detail)
                return detail;

            return rangeRefusal(flag);
        }

        private static string? shapeRefusal(APIMapReviewFlag flag, ReviewFlagScope scope, ReviewFlagPart part)
        {
            const string malformed = "This flag's place in the map is incomplete.";

            // A setting flag carries its screen, key and label in place of an anchor; every other flag carries none of them.
            bool setting = scope == ReviewFlagScope.Setting;

            if (setting != (flag.SettingScreen != null) || setting != (flag.SettingKey != null) || setting != (flag.SettingLabel != null))
                return malformed;

            switch (scope)
            {
                case ReviewFlagScope.Word:
                    if (flag.LineIndex == null || flag.UnitIndex == null || flag.LineText == null || flag.WordText == null
                        || flag.AnchorMs == null || flag.WordStartMs == null || flag.WordEndMs == null)
                        return malformed;

                    if (part == ReviewFlagPart.Unknown)
                        return malformed;

                    if ((flag.BoundaryIndex != null) != (part == ReviewFlagPart.Boundary) || flag.LineCount != null)
                        return malformed;

                    return null;

                case ReviewFlagScope.Lines:
                    if (flag.LineIndex == null || flag.LineCount == null || flag.LineText == null || flag.AnchorMs == null)
                        return malformed;

                    if (flag.UnitIndex != null || flag.Part != null || flag.BoundaryIndex != null || flag.WordText != null
                        || flag.WordStartMs != null || flag.WordEndMs != null)
                        return malformed;

                    return null;

                default:
                    if (flag.LineIndex != null || flag.LineCount != null || flag.UnitIndex != null || flag.Part != null || flag.BoundaryIndex != null
                        || flag.LineText != null || flag.WordText != null || flag.AnchorMs != null || flag.WordStartMs != null || flag.WordEndMs != null)
                        return malformed;

                    return null;
            }
        }

        /// <summary>
        /// The rules only a setting flag has, once its shape is known to be whole: it is a note, on a screen the
        /// server knows, naming a field by key and label of a length the server keeps. Mirrored in the server's
        /// MapReviews.Refusal.
        /// </summary>
        private static string? settingRefusal(APIMapReviewFlag flag, ReviewFlagKind kind)
        {
            if (kind != ReviewFlagKind.Other)
                return "A setting can only be flagged with a note.";

            if (flag.SettingScreen != MapReviewWire.SCREEN_SETUP && flag.SettingScreen != MapReviewWire.SCREEN_TIMING)
                return "This flag is on a screen that can't be flagged.";

            if (!settingLengthFits(flag.SettingKey) || !settingLengthFits(flag.SettingLabel))
                return $"A setting's key and name must be 1 to {MAX_SETTING_LENGTH} characters.";

            return hasNul(flag.SettingScreen) || hasNul(flag.SettingKey) || hasNul(flag.SettingLabel) ? INVALID_CHARACTER : null;
        }

        private static bool settingLengthFits(string? text) => text != null && text.Length >= 1 && text.Length <= MAX_SETTING_LENGTH;

        private static string? detailRefusal(APIMapReviewFlag flag, ReviewFlagKind kind, ReviewFlagScope scope, ReviewFlagPart part)
        {
            bool word = scope == ReviewFlagScope.Word;
            bool timed = ((kind == ReviewFlagKind.Early || kind == ReviewFlagKind.Late) && (word || scope == ReviewFlagScope.Lines))
                         || (kind == ReviewFlagKind.Subdivisions && word && part == ReviewFlagPart.Boundary);

            // A flag that can carry a time may also carry a written comment, with or without the time (read out of the
            // comment by ReviewFlagText.FindTime). Mirrored in the server's MapReviews.Refusal.
            bool comment = flag.Text != null && timed && flag.TargetCount == null && flag.TargetSplit == null;

            int details = (flag.TargetMs != null ? 1 : 0) + (flag.TargetCount != null ? 1 : 0) + (flag.TargetSplit != null ? 1 : 0)
                          + (flag.Text != null && !comment ? 1 : 0);

            if (details > 1)
                return "A flag can only say one thing it should be.";

            if (flag.TargetMs != null && !timed)
                return "This kind of flag can't carry a time.";

            if (flag.TargetCount is int count)
            {
                if (kind != ReviewFlagKind.Subdivisions || !word)
                    return "Only a subdivision flag on a word can say how many pieces it should have.";

                if (count < 1 || count > MAX_TARGET_COUNT)
                    return $"A word can have 1 to {MAX_TARGET_COUNT} pieces.";
            }

            if (flag.TargetSplit is string split)
            {
                if (kind != ReviewFlagKind.Subdivisions || !word)
                    return "Only a subdivision flag on a word can say where the cuts go.";

                // The shape check has already made sure a word flag has its word text.
                string wordText = flag.WordText!;

                if (split.Length > wordText.Length + MAX_SPLIT_EXTRA || !IsSplitOf(split, wordText))
                    return "The split must be the word's own letters with | at each cut.";
            }

            if (flag.Text is string text)
            {
                if (kind != ReviewFlagKind.Other && !comment)
                    return "Only an other or timing flag can carry text.";

                if (text.Length < 1 || text.Length > MAX_TEXT_LENGTH)
                    return $"Write 1 to {MAX_TEXT_LENGTH} characters.";
            }

            return null;
        }

        private static string? rangeRefusal(APIMapReviewFlag flag)
        {
            if (!indexInRange(flag.LineIndex) || !indexInRange(flag.UnitIndex) || !indexInRange(flag.BoundaryIndex))
                return "This flag's place in the map is out of range.";

            if (flag.LineCount is int lineCount && (lineCount < 1 || lineCount > MAX_INDEX))
                return "This flag's place in the map is out of range.";

            if (!timeInRange(flag.AnchorMs) || !timeInRange(flag.WordStartMs) || !timeInRange(flag.WordEndMs) || !timeInRange(flag.TargetMs))
                return "That time is outside the song.";

            if (flag.WordText is string wordText && (wordText.Length < 1 || wordText.Length > ReviewAnchors.MAX_WORD_TEXT_LENGTH))
                return $"Words over {ReviewAnchors.MAX_WORD_TEXT_LENGTH} characters can't be flagged.";

            if (flag.LineText is string lineText && lineText.Length > ReviewAnchors.LINE_TEXT_LENGTH)
                return "This flag's line text is too long.";

            return null;
        }

        /// <summary>
        /// Why the server would refuse <paramref name="note"/> as the reason for marking a flag Won't fix, written for
        /// the player, or null when it would accept it.
        /// </summary>
        public static string? ResolutionNoteRefusal(string? note)
        {
            if (string.IsNullOrWhiteSpace(note))
                return "Say why it won't be fixed.";

            if (note.Length > MAX_NOTE_LENGTH)
                return $"Say why in at most {MAX_NOTE_LENGTH} characters.";

            return hasNul(note) ? INVALID_CHARACTER : null;
        }

        /// <summary>
        /// Whether <paramref name="split"/> is <paramref name="wordText"/> with cut marks added and nothing else
        /// changed.
        /// </summary>
        public static bool IsSplitOf(string split, string wordText)
        {
            int w = 0;

            foreach (char c in split)
            {
                if (c == MapReviewWire.SPLIT_CUT)
                    continue;

                if (w >= wordText.Length || wordText[w] != c)
                    return false;

                w++;
            }

            return w == wordText.Length;
        }

        private static bool hasNul(string? text) => text != null && text.Contains('\0');

        private static bool indexInRange(int? index) => index is not int i || (i >= 0 && i <= MAX_INDEX);

        private static bool timeInRange(double? time) => time is not double t || (double.IsFinite(t) && t >= MIN_TIME_MS && t <= MAX_TIME_MS);
    }
}
