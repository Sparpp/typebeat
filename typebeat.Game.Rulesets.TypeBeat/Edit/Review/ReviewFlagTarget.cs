// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// What a <see cref="ReviewFlagPopover"/> is about: a shown flag, by its key, or something just picked to be
    /// flagged. It never refers to the marker or pin that was clicked, so the popover outlives any redraw of them.
    /// </summary>
    public sealed class ReviewFlagTarget
    {
        /// <summary>The shown flag's key (see <see cref="APIMapReviewFlag.Key"/>), or 0 for a new flag.</summary>
        public long Key { get; }

        /// <summary>
        /// For a new flag, where it goes, as built by <see cref="ReviewAnchors"/>: its scope, anchor and snapshot and
        /// nothing else. Null for a shown flag.
        /// </summary>
        public APIMapReviewFlag? Anchor { get; }

        /// <summary>For a new flag placed by dragging an edge, the time it was dragged to.</summary>
        public double? DraggedTime { get; }

        /// <summary>For a new flag, the kind to start on (<see cref="ReviewFlagKind.Unknown"/> leaves it to the player).</summary>
        public ReviewFlagKind SuggestedKind { get; }

        /// <summary>For a new flag, what its detail box starts on for <see cref="SuggestedKind"/>, in place of the dragged time.</summary>
        public string? Note { get; private init; }

        /// <summary>For a new flag, the difficulty it goes on when that is not the open one.</summary>
        public BeatmapInfo? Difficulty { get; private init; }

        public bool IsNew => Anchor != null;

        private ReviewFlagTarget(long key, APIMapReviewFlag? anchor, double? draggedTime, ReviewFlagKind suggestedKind)
        {
            Key = key;
            Anchor = anchor;
            DraggedTime = draggedTime;
            SuggestedKind = suggestedKind;
        }

        /// <summary>A flag that is shown: a sent one or an unsent one.</summary>
        public static ReviewFlagTarget ForFlag(long key)
        {
            if (key == 0)
                throw new ArgumentException("A shown flag has a key.", nameof(key));

            return new ReviewFlagTarget(key, null, null, ReviewFlagKind.Unknown);
        }

        /// <summary>
        /// Something to flag, picked by the player.
        /// </summary>
        /// <param name="anchor">Where the flag goes, from <see cref="ReviewAnchors"/>.</param>
        /// <param name="draggedTime">The time an edge was dragged to, prefilled as the flag's "should be at".</param>
        /// <param name="suggestedKind">The kind to start on, such as <see cref="ReviewFlagDetail.SuggestKind"/> gives for a drag.</param>
        /// <param name="note">See <see cref="Note"/>.</param>
        /// <param name="difficulty">See <see cref="Difficulty"/>.</param>
        public static ReviewFlagTarget ForNew(APIMapReviewFlag anchor, double? draggedTime = null, ReviewFlagKind suggestedKind = ReviewFlagKind.Unknown,
                                              string? note = null, BeatmapInfo? difficulty = null)
        {
            ArgumentNullException.ThrowIfNull(anchor);
            return new ReviewFlagTarget(0, anchor, draggedTime, suggestedKind) { Note = note, Difficulty = difficulty };
        }
    }
}
