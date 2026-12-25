// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>
    /// The changes between two versions the player picked to see and hear before and after, in the order of the list.
    /// <paramref name="OtherAudio"/> says that either version had another song file than the open map, whose song is played.
    /// What a review flag suggests is not a version, and has neither number.
    /// </summary>
    public sealed record VersionPreview(int? OlderVersion, int? NewerVersion, IReadOnlyList<VersionPreviewItem> Items, bool OtherAudio);

    /// <summary>A change, with every line of its difficulty in the older and the newer version.</summary>
    public sealed record VersionPreviewItem(VersionChange Change, string Difficulty, IReadOnlyList<VersionPreviewLine> Before, IReadOnlyList<VersionPreviewLine> After);
}
