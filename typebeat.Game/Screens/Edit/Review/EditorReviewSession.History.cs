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
    /// ends, so it is one step too, and so is a paste of several flags (<see cref="AddDrafts"/>) and, on each difficulty, the
    /// flags a mistake gets everywhere else it is made (<see cref="FlagRepeats"/>). A sent flag is never on it:
    /// a server edit or withdrawal can't be taken back here, and the unsent copy a moved sent flag leaves behind is not on it
    /// either.
    /// </summary>
    /// <remarks>
    /// <para>Each difficulty has its own history, as the map's own Undo does: a step is kept with the difficulty its flags are
    /// on (for a flag naming no difficulty, the one open when it was made), so Undo only steps flags the player can see, and
    /// switching back to a difficulty finds its history as it was left. The exception is a flag placed on the difficulty the
    /// open one is compared with, whose step is the open one's too. The histories belong to
    /// the session, so they outlast a difficulty switch and stopping and starting placing. All of them are cleared once the
    /// review is sent, when the unsent flags are discarded (a newer upload, another player) and when a conversion rewrites
    /// them.</para>
    /// <para>A step works on its flags by their keys, never on the whole list, and on each only while that flag is exactly as
    /// the step left it, so flags changed outside this history (or in another difficulty's, for a flag shown on several) are
    /// left alone. A step that no longer applies to any of its flags is dropped and the next one is taken instead, so a press
    /// never does nothing while there is something left to undo; one that applies to some of them keeps only those.</para>
    /// <para>Every step is written to the draft file like any other change.</para>
    /// </remarks>
    public partial class EditorReviewSession
    {
        /// <summary>Whether there is a change to the unsent flags to undo on the difficulty open in the editor.</summary>
        public IBindable<bool> CanUndoDrafts => canUndoDrafts;

        /// <summary>Whether there is an undone change to the unsent flags to redo on the difficulty open in the editor.</summary>
        public IBindable<bool> CanRedoDrafts => canRedoDrafts;

        private readonly Bindable<bool> canUndoDrafts = new Bindable<bool>();
        private readonly Bindable<bool> canRedoDrafts = new Bindable<bool>();

        /// <summary>
        /// Each difficulty's history, by its online id.
        /// </summary>
        private readonly Dictionary<long, DraftHistory> draftHistories = new Dictionary<long, DraftHistory>();

        /// <summary>
        /// Takes back the latest change to the unsent flags made on the difficulty open in the editor, while placing.
        /// </summary>
        /// <returns>Whether anything changed.</returns>
        public bool UndoDraftChange() => stepDrafts(back: true);

        /// <summary>
        /// Makes the latest undone change to the unsent flags on the difficulty open in the editor again, while placing.
        /// </summary>
        /// <returns>Whether anything changed.</returns>
        public bool RedoDraftChange() => stepDrafts(back: false);

        private DraftHistory? currentDraftHistory => draftHistories.GetValueOrDefault(CurrentBeatmapOnlineId);

        /// <param name="key">The flag's local id.</param>
        /// <param name="index">Where the flag is (or was) in the unsent flags, so putting it back keeps their order.</param>
        /// <param name="before">The flag before the change, or null when it was placed.</param>
        /// <param name="after">The flag after the change, or null when it was removed.</param>
        private void recordDraftChange(long key, int index, APIMapReviewFlag? before, APIMapReviewFlag? after)
        {
            // Saved as it was is no change, and a step that undoes nothing would only make the next press seem to fail.
            if (before != null && after != null && sameFlag(before, after))
                return;

            recordDraftStep(new[] { new DraftChange(key, index, before?.Clone(), after?.Clone()) });
        }

        /// <summary>Keeps <paramref name="changes"/>, made in this order, as one step on the difficulty open in the editor.</summary>
        private void recordDraftStep(DraftChange[] changes) => recordDraftStep(changes, CurrentBeatmapOnlineId);

        private void recordDraftStep(DraftChange[] changes, long difficulty)
        {
            if (changes.Length == 0)
                return;

            if (!draftHistories.TryGetValue(difficulty, out var history))
                draftHistories[difficulty] = history = new DraftHistory();

            history.Undo.Add(changes);
            history.Redo.Clear();
            updateDraftHistory();
        }

        private void clearDraftHistory()
        {
            draftHistories.Clear();
            updateDraftHistory();
        }

        /// <summary>
        /// Brings <see cref="CanUndoDrafts"/> and <see cref="CanRedoDrafts"/> in line with the difficulty open now.
        /// </summary>
        private void updateDraftHistory()
        {
            var history = currentDraftHistory;

            canUndoDrafts.Value = history?.Undo.Count > 0;
            canRedoDrafts.Value = history?.Redo.Count > 0;
        }

        private bool stepDrafts(bool back)
        {
            if (disposed || mode.Value != ReviewSessionMode.Placing || currentDraftHistory is not DraftHistory history)
                return false;

            var from = back ? history.Undo : history.Redo;
            var to = back ? history.Redo : history.Undo;

            while (from.Count > 0)
            {
                var step = from[^1];
                from.RemoveAt(from.Count - 1);

                var applied = applyDraftStep(step, back);

                if (applied.Length == 0)
                    continue;

                to.Add(applied);
                updateDraftHistory();
                saveDrafts();
                changed();
                return true;
            }

            updateDraftHistory();
            return false;
        }

        /// <summary>
        /// Puts the flags of <paramref name="step"/> back as they were before it (<paramref name="back"/>, the latest change
        /// first) or after it, each that is still as the step left it.
        /// </summary>
        /// <returns>The changes that applied, in the step's order: empty when none did.</returns>
        private DraftChange[] applyDraftStep(DraftChange[] step, bool back)
        {
            var applied = new List<DraftChange>(step.Length);

            for (int i = 0; i < step.Length; i++)
            {
                var change = step[back ? step.Length - 1 - i : i];

                if (applyDraftChange(change, back))
                    applied.Add(change);
            }

            if (back)
                applied.Reverse();

            return applied.ToArray();
        }

        /// <summary>
        /// Puts the flag of <paramref name="step"/> back as it was before it (<paramref name="back"/>) or after it.
        /// </summary>
        /// <returns>False, with nothing changed, when the flag is not as the step left it: one that should be there is gone (sent,
        /// or taken away when a move failed) or was changed since, or one that should not be is there.</returns>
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

            if (index < 0 || !sameFlag(drafts[index], from))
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

        private static bool sameFlag(APIMapReviewFlag a, APIMapReviewFlag b) => JsonConvert.SerializeObject(a) == JsonConvert.SerializeObject(b);

        /// <summary>A difficulty's steps, each the changes it made in order.</summary>
        private class DraftHistory
        {
            public readonly List<DraftChange[]> Undo = new List<DraftChange[]>();
            public readonly List<DraftChange[]> Redo = new List<DraftChange[]>();
        }

        /// <summary>
        /// One change: the flag with <see cref="Key"/> at <see cref="Index"/> went from <see cref="Before"/> to
        /// <see cref="After"/> (null for not there). Both are copies the history alone holds.
        /// </summary>
        private readonly record struct DraftChange(long Key, int Index, APIMapReviewFlag? Before, APIMapReviewFlag? After);
    }
}
