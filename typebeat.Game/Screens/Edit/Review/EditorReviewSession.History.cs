// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using osu.Framework.Bindables;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// The undo history of the unsent flags, which the editor's Undo and Redo step through while the player places flags
    /// (the map can't change then, so there is nothing of its own to undo). Each placement, change and removal made through
    /// <see cref="AddDraft"/>, <see cref="UpdateDraft"/> and <see cref="RemoveDraft"/> is one step; a drag commits once, as it
    /// ends, so it is one step too. A sent flag is never on it: a server edit or withdrawal can't be taken back here, and the
    /// unsent copy a moved sent flag leaves behind is not on it either.
    /// </summary>
    /// <remarks>
    /// <para>The history belongs to the session, so it outlasts a difficulty switch and stopping and starting placing. It is
    /// cleared once the review is sent, when the unsent flags are discarded (a newer upload, another player) and when a
    /// conversion rewrites them.</para>
    /// <para>A step works on one flag by its key, never on the whole list, so flags changed outside the history are left
    /// alone. A step that no longer applies (its flag was sent, or taken away when a move failed) is dropped and the next one
    /// is taken instead, so a press never does nothing while there is something left to undo.</para>
    /// <para>Every step is written to the draft file like any other change.</para>
    /// </remarks>
    public partial class EditorReviewSession
    {
        /// <summary>Whether there is a change to the unsent flags to undo.</summary>
        public IBindable<bool> CanUndoDrafts => canUndoDrafts;

        /// <summary>Whether there is an undone change to the unsent flags to redo.</summary>
        public IBindable<bool> CanRedoDrafts => canRedoDrafts;

        private readonly Bindable<bool> canUndoDrafts = new Bindable<bool>();
        private readonly Bindable<bool> canRedoDrafts = new Bindable<bool>();

        private readonly List<DraftChange> undoSteps = new List<DraftChange>();
        private readonly List<DraftChange> redoSteps = new List<DraftChange>();

        /// <summary>
        /// Takes back the latest change to the unsent flags, while placing.
        /// </summary>
        /// <returns>Whether anything changed.</returns>
        public bool UndoDraftChange() => stepDrafts(undoSteps, redoSteps, back: true);

        /// <summary>
        /// Makes the latest undone change to the unsent flags again, while placing.
        /// </summary>
        /// <returns>Whether anything changed.</returns>
        public bool RedoDraftChange() => stepDrafts(redoSteps, undoSteps, back: false);

        /// <param name="key">The flag's local id.</param>
        /// <param name="index">Where the flag is (or was) in the unsent flags, so putting it back keeps their order.</param>
        /// <param name="before">The flag before the change, or null when it was placed.</param>
        /// <param name="after">The flag after the change, or null when it was removed.</param>
        private void recordDraftChange(long key, int index, APIMapReviewFlag? before, APIMapReviewFlag? after)
        {
            // Saved as it was is no change, and a step that undoes nothing would only make the next press seem to fail.
            if (before != null && after != null && JsonConvert.SerializeObject(before) == JsonConvert.SerializeObject(after))
                return;

            undoSteps.Add(new DraftChange(key, index, before?.Clone(), after?.Clone()));
            redoSteps.Clear();
            updateDraftHistory();
        }

        private void clearDraftHistory()
        {
            undoSteps.Clear();
            redoSteps.Clear();
            updateDraftHistory();
        }

        private void updateDraftHistory()
        {
            canUndoDrafts.Value = undoSteps.Count > 0;
            canRedoDrafts.Value = redoSteps.Count > 0;
        }

        private bool stepDrafts(List<DraftChange> from, List<DraftChange> to, bool back)
        {
            if (disposed || mode.Value != ReviewSessionMode.Placing)
                return false;

            while (from.Count > 0)
            {
                var step = from[^1];
                from.RemoveAt(from.Count - 1);

                if (!applyDraftChange(step, back))
                    continue;

                to.Add(step);
                updateDraftHistory();
                saveDrafts();
                changed();
                return true;
            }

            updateDraftHistory();
            return false;
        }

        /// <summary>
        /// Puts the flag of <paramref name="step"/> back as it was before it (<paramref name="back"/>) or after it.
        /// </summary>
        /// <returns>False, with nothing changed, when the flag is not where the step left it: one that should be there is gone
        /// (sent, or taken away when a move failed), or one that should not be is there.</returns>
        private bool applyDraftChange(DraftChange step, bool back)
        {
            var from = back ? step.After : step.Before;
            var to = back ? step.Before : step.After;
            int index = drafts.FindIndex(d => d.LocalId == step.Key);

            if (from == null)
            {
                if (index >= 0)
                    return false;

                drafts.Insert(Math.Min(step.Index, drafts.Count), to!.Clone());
                return true;
            }

            if (index < 0)
                return false;

            if (to == null)
            {
                drafts.RemoveAt(index);
                return true;
            }

            // As UpdateDraft: a flag changed after it was sent was not sent as it now stands.
            if (submitting != null && submitting.Keys.Contains(step.Key))
                submitting.Edited.Add(step.Key);

            drafts[index] = to.Clone();
            return true;
        }

        /// <summary>
        /// One step: the flag with <see cref="Key"/> at <see cref="Index"/> went from <see cref="Before"/> to
        /// <see cref="After"/> (null for not there). Both are copies the history alone holds.
        /// </summary>
        private readonly record struct DraftChange(long Key, int Index, APIMapReviewFlag? Before, APIMapReviewFlag? After);
    }
}
