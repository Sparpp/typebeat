// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// What the review session needs from the editor open on the set. <see cref="Editor"/> is the only
    /// real one; tests use a stand-in so the session can be exercised without a whole editor.
    /// </summary>
    internal interface IEditorReviewHost
    {
        /// <summary>
        /// The difficulty open in the editor. Its <see cref="BeatmapInfo.MD5Hash"/> is refreshed by every save.
        /// </summary>
        BeatmapInfo ReviewBeatmap { get; }

        /// <summary>
        /// The set the open difficulty belongs to, listing every local difficulty.
        /// </summary>
        BeatmapSetInfo ReviewBeatmapSet { get; }

        /// <summary>
        /// The difficulty of the set that is shown next to the open one (View > Compare), its flags too, or null.
        /// </summary>
        BeatmapInfo? ReviewComparedBeatmap { get; }

        bool HasUnsavedChanges { get; }

        /// <summary>
        /// Puts text still being typed into the map, as a save the player asks for does.
        /// </summary>
        void CommitPendingText();

        /// <summary>
        /// Drops unsaved changes and reloads the difficulty, asking first when there are any.
        /// <paramref name="onConfirmed"/> runs only when the reload goes ahead, before it starts.
        /// </summary>
        void DiscardAndReload(Action onConfirmed);

        /// <summary>
        /// Leaves the editor through the usual save prompt, then runs <paramref name="onExited"/>.
        /// </summary>
        void PromptToSaveThenExit(Action onExited);

        /// <summary>
        /// Leaves the editor without asking about unsaved changes, which are dropped, then runs <paramref name="onExited"/>.
        /// For when the player has already confirmed that their changes go.
        /// </summary>
        void ExitWithoutSaving(Action onExited);

        /// <summary>
        /// The map as it stands in the editor, unsaved edits included, encoded the way the undo history keeps it; null when
        /// the ruleset has no such encoding.
        /// </summary>
        string? EncodeCurrentState();

        /// <summary>
        /// Puts an encoded state (<see cref="EncodeCurrentState"/>) onto the map as one undoable change, leaving the editor
        /// with unsaved changes.
        /// </summary>
        void ApplyUnsavedState(string encoded);

        /// <summary>
        /// Opens <paramref name="target"/> in a new editor, on Compose, without asking about unsaved changes: they are dropped
        /// (the caller holds them first). There is no prompt, so the switch cannot be cancelled. While a dialog is up it waits
        /// for the answer, and does not happen when that was to leave the editor.
        /// </summary>
        void SwitchWithoutSaving(BeatmapInfo target);

        /// <summary>
        /// Brings up the screen the flags are on, with the playhead at <paramref name="time"/> when there is one.
        /// </summary>
        void ShowFlags(double? time);

        /// <summary>
        /// Opens <paramref name="target"/>, another difficulty of the set, on the screen the flags are on, with the playhead at
        /// <paramref name="time"/> when there is one. Unsaved changes are asked about first, as for any other difficulty switch.
        /// </summary>
        void SwitchToFlags(BeatmapInfo target, double? time);

        /// <summary>
        /// The converter of local changes into review flags of the ruleset the map is edited in
        /// (<see cref="Rulesets.Ruleset.CreateReviewChangeConverter"/>), or null when it has none.
        /// </summary>
        IReviewChangeConverter? CreateReviewChangeConverter();
    }
}
