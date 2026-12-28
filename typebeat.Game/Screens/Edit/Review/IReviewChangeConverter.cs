// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Turns a reviewer's local edits of a map into review flags for the map's owner: it compares each live difficulty's
    /// uploaded chart with the reviewer's own copy of it and writes one flag per change, telling the owner what to change
    /// to match (see <see cref="Rulesets.Ruleset.CreateReviewChangeConverter"/>).
    /// </summary>
    /// <remarks>
    /// Pure: it reads only its input, touches no session, editor or drawable, and may run on any thread. The flags it gives
    /// are unsent drafts of the must-fix severity, anchored on the UPLOADED chart (the one the owner has), and each passes
    /// the flag check the server runs.
    /// </remarks>
    public interface IReviewChangeConverter
    {
        /// <summary>
        /// Compares every difficulty of <paramref name="input"/> and gives the flags, at most <see cref="ReviewChangeInput.Room"/>
        /// of them.
        /// </summary>
        /// <exception cref="System.OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled.</exception>
        ReviewChangeResult Convert(ReviewChangeInput input, CancellationToken cancellationToken = default);

        /// <summary>
        /// What happened to each of <paramref name="difficulties"/> between two versions, for version history: the uploaded text
        /// is the older chart, the local text the newer one. Every change is given, and none of them is made to be sent.
        /// </summary>
        /// <exception cref="System.OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled.</exception>
        IReadOnlyList<VersionChange> Compare(IReadOnlyList<ReviewChangeDifficulty> difficulties, CancellationToken cancellationToken = default);

        /// <summary>
        /// The time of a change of <see cref="Compare"/> in <paramref name="openMap"/>: where the map now has what changed, else the
        /// time it was given. Null for a change that is nowhere in the song.
        /// </summary>
        double? TimeOf(APIMapReviewFlag flag, IBeatmap openMap);

        /// <summary>
        /// Where else the uploads of <paramref name="difficulties"/> have the mistake <paramref name="flag"/> says, or null when
        /// nowhere, or when it is not a mistake that can be looked for.
        /// </summary>
        /// <param name="flag">A flag on one of <paramref name="difficulties"/>.</param>
        /// <param name="difficulties">The difficulties to look through; their local text is not read.</param>
        /// <param name="said">Flags whose places are left out, unless they are about something else there.</param>
        /// <param name="cancellationToken">Stops the search.</param>
        /// <exception cref="System.OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled.</exception>
        ReviewRepeats? FindRepeats(APIMapReviewFlag flag, IReadOnlyList<ReviewChangeDifficulty> difficulties, IReadOnlyList<APIMapReviewFlag> said, CancellationToken cancellationToken = default);

        /// <summary>The lines of a chart in the order they are typed, to preview it beside another version of it.</summary>
        IReadOnlyList<VersionPreviewLine> LinesOf(string chart);
    }
}
