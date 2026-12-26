// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Configuration
{
    /// <summary>
    /// Which releases of the game this install is updated to. Both streams are the same game, on the same maps, scores and settings.
    /// </summary>
    public enum ReleaseStream
    {
        /// <summary>The releases everybody gets.</summary>
        Linear,

        /// <summary>Linear's releases, and test releases before their features reach Linear.</summary>
        Tactile,
    }
}
