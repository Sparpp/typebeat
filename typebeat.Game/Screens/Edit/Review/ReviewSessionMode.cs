// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// What the editor's review session is doing.
    /// </summary>
    public enum ReviewSessionMode
    {
        /// <summary>
        /// No review is shown.
        /// </summary>
        None,

        /// <summary>
        /// One review is picked and its flags are shown. The map stays editable.
        /// </summary>
        Viewing,

        /// <summary>
        /// The player is placing flags on someone else's map. The editor is locked.
        /// </summary>
        Placing,
    }
}
