// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// What the player can do about the reason flags cannot be placed yet.
    /// </summary>
    public enum ReviewPlacingRemedy
    {
        /// <summary>
        /// Nothing the editor can offer.
        /// </summary>
        None,

        /// <summary>
        /// The local copy differs from the latest upload: download the update.
        /// </summary>
        UpdateMap,

        /// <summary>
        /// The editor has unsaved changes: drop them and reload the map.
        /// </summary>
        DiscardChanges,
    }
}
