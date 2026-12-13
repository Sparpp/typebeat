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

        bool HasUnsavedChanges { get; }

        /// <summary>
        /// Drops unsaved changes and reloads the difficulty, asking first when there are any.
        /// <paramref name="onConfirmed"/> runs only when the reload goes ahead, before it starts.
        /// </summary>
        void DiscardAndReload(Action onConfirmed);

        /// <summary>
        /// Leaves the editor through the usual save prompt, then runs <paramref name="onExited"/>.
        /// </summary>
        void PromptToSaveThenExit(Action onExited);
    }
}
