// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Online.API.Requests.Responses
{
    /// <summary>
    /// The strings map review flags use on the wire. The server may add values later, so a reader must treat
    /// any other string as unknown rather than fail.
    /// </summary>
    public static class MapReviewWire
    {
        public const string KIND_EARLY = @"early";
        public const string KIND_LATE = @"late";
        public const string KIND_SUBDIVISIONS = @"subdivisions";
        public const string KIND_OTHER = @"other";

        public const string SEVERITY_MUST_FIX = @"must_fix";
        public const string SEVERITY_SUGGESTION = @"suggestion";

        public const string SCOPE_WORD = @"word";
        public const string SCOPE_LINES = @"lines";
        public const string SCOPE_DIFFICULTY = @"difficulty";
        public const string SCOPE_SET = @"set";

        /// <summary>
        /// One field on the editor's setup or timing screen: no anchor in the lines, and no difficulty named, as for
        /// <see cref="SCOPE_SET"/>. The flag carries the screen, the field's key and its label instead.
        /// </summary>
        public const string SCOPE_SETTING = @"setting";

        public const string SCREEN_SETUP = @"setup";
        public const string SCREEN_TIMING = @"timing";

        public const string PART_WHOLE = @"whole";
        public const string PART_START = @"start";
        public const string PART_END = @"end";
        public const string PART_BOUNDARY = @"boundary";

        public const string STATUS_OPEN = @"open";
        public const string STATUS_FIXED = @"fixed";
        public const string STATUS_WONT_FIX = @"wont_fix";

        /// <summary>
        /// Marks each cut in a <c>target_split</c>, as in <c>wa|nna</c>.
        /// </summary>
        public const char SPLIT_CUT = '|';

        /// <summary>
        /// Whether a flag of <paramref name="scope"/> names no difficulty: a whole-set flag and a setting flag, both
        /// shown on every difficulty of the set.
        /// </summary>
        public static bool NamesNoDifficulty(string? scope) => scope == SCOPE_SET || scope == SCOPE_SETTING;
    }
}
