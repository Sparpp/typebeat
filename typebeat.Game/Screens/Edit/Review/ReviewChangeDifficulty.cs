// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// One live difficulty of the review listing, as <see cref="IReviewChangeConverter"/> compares it.
    /// </summary>
    /// <param name="OnlineId">The difficulty's online id, stamped on its flags.</param>
    /// <param name="Md5">The listing's checksum of the uploaded chart, stamped on its flags.</param>
    /// <param name="UploadedText">The uploaded chart, as <c>.osu</c> text.</param>
    /// <param name="LocalText">The reviewer's own copy of the chart, as <c>.osu</c> text, or null when the reviewer has no
    /// copy of this difficulty (it is then left out: what they meant by deleting it is unknown).</param>
    public sealed record ReviewChangeDifficulty(long OnlineId, string Md5, string UploadedText, string? LocalText);
}
