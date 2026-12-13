// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Where the review session's listing of the set's reviews stands.
    /// </summary>
    public enum ReviewFetchState
    {
        /// <summary>
        /// Nothing has been asked for yet.
        /// </summary>
        Idle,

        Loading,

        Loaded,

        /// <summary>
        /// The listing could not be read; the session's failure message says why.
        /// </summary>
        Failed,

        /// <summary>
        /// The player is signed out, or the set has never been uploaded, so there is nothing to ask for.
        /// </summary>
        Unavailable,
    }
}
