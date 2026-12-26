// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// What <see cref="IReviewChangeConverter"/> compares.
    /// </summary>
    /// <param name="Difficulties">Every live difficulty of the listing, in listing order. A difficulty the reviewer has no
    /// copy of still belongs here, with no local text: a setting is only flagged for the whole set when it changed on every
    /// live difficulty.</param>
    /// <param name="Room">How many flags the review can still take (the session's draft room); the converter never gives
    /// more.</param>
    /// <param name="Said">The flags the reviewer already has this round, sent or kept unsent: a change one of them already
    /// says (<see cref="SaysTheSame"/>) is not written again, and takes no room.</param>
    public sealed record ReviewChangeInput(IReadOnlyList<ReviewChangeDifficulty> Difficulties, int Room, IReadOnlyList<APIMapReviewFlag>? Said = null)
    {
        /// <summary>Two target times this close are the same.</summary>
        private const double same_time_ms = 0.5;

        /// <summary>
        /// Whether two flags say the same: on the same difficulty, with the same scope and anchored on the same element (the
        /// same lines, word, part and cut, or the same setting), of the same kind, and asking for the same target or saying
        /// the same text. Their severity, status and anchor snapshot do not count, nor the checksum, which a sent flag no
        /// longer carries.
        /// </summary>
        public static bool SaysTheSame(APIMapReviewFlag a, APIMapReviewFlag b)
        {
            if (a.BeatmapId != b.BeatmapId || a.Scope != b.Scope || a.Kind != b.Kind)
                return false;

            if (a.LineIndex != b.LineIndex || a.LineCount != b.LineCount || a.UnitIndex != b.UnitIndex || a.Part != b.Part || a.BoundaryIndex != b.BoundaryIndex)
                return false;

            if (a.SettingScreen != b.SettingScreen || a.SettingKey != b.SettingKey)
                return false;

            if (a.TargetMs is double targetA ? b.TargetMs is not double targetB || Math.Abs(targetA - targetB) > same_time_ms : b.TargetMs != null)
                return false;

            // Flags sent before words were quoted in what is written for them say the same as those written now.
            return a.TargetCount == b.TargetCount
                   && string.Equals(a.TargetSplit, b.TargetSplit, StringComparison.Ordinal)
                   && string.Equals(a.Text?.Replace("\"", string.Empty), b.Text?.Replace("\"", string.Empty), StringComparison.Ordinal);
        }
    }
}
