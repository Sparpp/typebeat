// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Where else a mapset has the mistake a flag was placed on (<see cref="IReviewChangeConverter.FindRepeats"/>).
    /// </summary>
    /// <param name="Mistake">The word and what is wrong with it, wherever it stands: the same text for the same mistake.</param>
    /// <param name="Flags">The flag each place would get, never none: unsent, complete, and stamped with its difficulty. The
    /// flagged difficulty's come first, then the others' in the order they were given, each in the order of the song.</param>
    public sealed record ReviewRepeats(string Mistake, IReadOnlyList<APIMapReviewFlag> Flags);
}
